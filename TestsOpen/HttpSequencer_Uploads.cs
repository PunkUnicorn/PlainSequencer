using FluentAssertions;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The body_file and form of an http step. These read what is really sent, as each byte of a file has to arrive
    /// </summary>
    public class HttpSequencer_Uploads : IDisposable
    {
        // None of these are text, and the last four would be changed or lost by being read as it
        private static readonly byte[] photo = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x0D, 0x0A, 0x0A, 0x80, 0xFE };

        private readonly RawServer server = new RawServer();
        private readonly string folder = Directory.CreateTempSubdirectory("PlainSequencer-").FullName;

        public HttpSequencer_Uploads() => File.WriteAllBytes(Path.Combine(folder, "cat.JPG"), photo);

        public void Dispose()
        {
            server.Dispose();
            Directory.Delete(folder, recursive: true);
        }

        [Theory]
        [InlineData("", "image/jpeg")]
        [InlineData("content_type: '{{args.not_given}}'", "image/jpeg")]
        [InlineData("content_type: image/x-cat", "image/x-cat")]
        public void BodyFile_IsSentJustAsItIs(string contentType, string expectedType)
        {
            var result = Run("method: post", "body_file: '{{args.pet}}.JPG'", contentType);

            result.Error.Should().BeEmpty();
            var request = server.Requests.Should().ContainSingle().Subject;
            request.BodyBytes.Should().Equal(photo);
            request.Headers["Content-Type"].Should().Be(expectedType);
            request.Headers["Content-Length"].Should().Be("10");
            request.Headers["Accept"].Should().Be("*/*", "the reply to a picture is hardly ever a picture");
            result.Notation.Should().Contain($"sending 10 bytes from 'cat.JPG' as {expectedType}");
        }

        [Theory]
        [InlineData("notes.txt", "text/plain")]
        [InlineData("notes.odd", "application/octet-stream")]
        [InlineData("notes", "application/octet-stream")]
        public void BodyFile_HasATypeFromItsName(string filename, string expectedType)
        {
            File.WriteAllText(Path.Combine(folder, filename), "hello");

            Run("method: put", $"body_file: {filename}").Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Headers["Content-Type"].Should().Be(expectedType);
        }

        [Fact]
        public void EmptyFile_IsStillSent()
        {
            File.WriteAllText(Path.Combine(folder, "empty.txt"), "");

            Run("method: post", "body_file: empty.txt").Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Headers["Content-Length"].Should().Be("0");
        }

        [Fact]
        public void Form_IsSentAsABrowserSendsOne()
        {
            var result = Run("method: post", "form:",
                "  - { key: title, value: 'Zoë \"the cat\" {{args.pet}}' }",
                "  - { key: blank, value: '' }",
                "  - { key: details, value: '{}', content_type: application/json }",
                "  - { key: 'photo', file: '{{args.pet}}.JPG' }",
                "  - { key: 'photo', file: cat.JPG, filename: 'Zoë \"1\".png', content_type: image/png }");

            result.Error.Should().BeEmpty();
            var request = server.Requests.Should().ContainSingle().Subject;
            request.Headers["Accept"].Should().Be("*/*");
            request.Headers["Content-Type"].Should().StartWith("multipart/form-data; boundary=PlainSequencer-");
            var boundary = request.Headers["Content-Type"].Split("boundary=")[1];

            byte[] Text(string text) => Encoding.UTF8.GetBytes(text.Replace("~", $"--{boundary}").Replace("\r\n", "\n").Replace("\n", "\r\n"));
            request.BodyBytes.Should().Equal(
                Text("~\nContent-Disposition: form-data; name=\"title\"\n\nZoë \"the cat\" cat\n" +
                    "~\nContent-Disposition: form-data; name=\"blank\"\n\n\n" +
                    "~\nContent-Disposition: form-data; name=\"details\"\nContent-Type: application/json\n\n{}\n" +
                    "~\nContent-Disposition: form-data; name=\"photo\"; filename=\"cat.JPG\"\nContent-Type: image/jpeg\n\n")
                .Concat(photo)
                .Concat(Text("\n~\nContent-Disposition: form-data; name=\"photo\"; filename=\"Zoë %221%22.png\"\nContent-Type: image/png\n\n"))
                .Concat(photo)
                .Concat(Text("\n~--\n")));
            result.Notation.Should().Contain("sending 10 bytes from 'cat.JPG' as image/png, in the form's 'photo'");
        }

        [Theory]
        [InlineData("body_file: cat.JPG")]
        [InlineData("form: [ { key: photo, file: cat.JPG } ]")]
        public void File_IsSentAgain_WithEachRetry(string setting)
        {
            server.FailFirst = 1;

            Run("max_retries: 1", "method: post", setting).Error.Should().BeEmpty();

            server.Requests.Should().HaveCount(2);
            server.Requests.Should().OnlyContain(request => request.BodyBytes.Length >= photo.Length);
            server.Requests.Select(request => request.BodyBytes.Length).Distinct().Should().ContainSingle();
        }

        [Theory]
        [InlineData("body_file: cat.JPG")]
        [InlineData("form: [ { key: photo, file: cat.JPG } ]")]
        public void AcceptHeader_IsStillUsed(string setting)
        {
            Run("method: post", setting, "header: [ { key: accept, value: application/json } ]").Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Headers["Accept"].Should().Be("application/json");
        }

        [Theory]
        [InlineData("body_file:", "form: []")]
        [InlineData("body_file: ''", "form:")]
        public void BlankUploads_AreTheSameAsNone(params string[] settings)
        {
            Run(settings.Append("method: post").Append("body: hello").ToArray()).Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Body.Should().Be("hello");
        }

        [Theory]
        [InlineData("body_file: dog.jpg", "dog.jpg")]
        [InlineData("form: [ { key: photo, file: dog.jpg } ]", "dog.jpg")]
        [InlineData("body_file: '{{args.not_given}}'", "The body_file gave a blank filename")]
        [InlineData("form: [ { key: photo, file: '{{args.not_given}}' } ]", "The form's 'photo' gave a blank filename")]
        [InlineData("form: [ { key: '{{args.not_given}}', value: a } ]", "form has an entry with a blank key")]
        [InlineData("form: [ { key: a, value: a, content_type: \"text/plain\\nx-sneaky: 1\" } ]", "The form's 'a' has a new line in its content_type")]
        public void UploadThatCantBeSent_FailsTheStep(string setting, string expected)
        {
            var result = Run("method: post", setting);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain(expected);
            server.Requests.Should().BeEmpty();
        }

        [Theory]
        [InlineData("body: a\n      body_file: b", "has an http with body and body_file. Only one of them can be sent")]
        [InlineData("body: a\n      body_file: b\n      form: [ { key: a, value: b } ]", "has an http with body, body_file and form")]
        [InlineData("content_type: multipart/form-data\n      form: [ { key: a, value: b } ]", "has an http with content_type and form")]
        [InlineData("form: [ { key: a, value: b, file: c } ]", "has 'a' in its form with value and file")]
        [InlineData("form: [ { key: a } ]", "has 'a' in its form with no value or file")]
        [InlineData("form: [ { key: a, file: '' } ]", "has 'a' in its form with no value or file")]
        [InlineData("form: [ { key: a, value: '' }, ]\n      method: post", null)]
        [InlineData("form: [ { value: b, filename: c } ]", "has entry 1 in its form with a filename but no file")]
        public void UploadSettingsThatClash_AreMistakes(string settings, string expected)
        {
            var result = Run(settings);

            if (expected is null)
            {
                result.Error.Should().BeEmpty();
                return;
            }
            result.Error.Should().Contain("Mistakes in the recipe").And.Contain($"'send' {expected}");
            server.Requests.Should().BeEmpty();
        }

        [Fact]
        public void EarlierStepsPicture_CanBeUploaded_FromTheWorkingDirectory()
        {
            var result = RunYaml($@"
working_directory: '{folder}'
sequence:
  - name: copy
    load: {{ binary: cat.JPG, save: {{ filename: 'copies/{{{{run_id}}}}.png', is_content_binary: true }} }}
  - name: send
    http: {{ url: '{server.Url}', method: post, body_file: 'copies/{{{{run_id}}}}.png' }}
");

            result.Error.Should().BeEmpty();
            server.Requests.Should().ContainSingle().Which.BodyBytes.Should().Equal(photo);
        }

        /// <summary>max_retries goes beside http, and the rest inside it</summary>
        private RecipeRunner.Result Run(params string[] settings)
        {
            var isStepSetting = settings.ToLookup(setting => setting.StartsWith("max_retries"));
            return RunYaml(string.Join("\n", new[] { $"working_directory: '{folder}'", "sequence:", "  - name: send" }
                .Concat(isStepSetting[true].Select(setting => $"    {setting}"))
                .Append("    http:")
                .Append($"      url: {server.Url}")
                .Concat(isStepSetting[false].Select(setting => $"      {setting}"))));
        }

        private RecipeRunner.Result RunYaml(string yaml)
        {
            var filename = Path.Combine(folder, "recipe.yml");
            File.WriteAllText(filename, yaml);
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = new[] { "pet=cat" } });
        }
    }
}
