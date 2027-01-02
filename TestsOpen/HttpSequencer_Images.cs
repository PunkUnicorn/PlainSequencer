using FluentAssertions;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// Images that steps get or make, which the web pages show, and other binary data, which every picture of a run leaves out. These run whole recipes
    /// </summary>
    public class HttpSequencer_Images : IDisposable
    {
        private const string Url = "https://api.test/file";
        private const string BinaryNote = "Binary data, which isn't shown here";
        private const string SvgText = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"9\" height=\"9\"><text>{{args.api_key}}</text></svg>";

        /// <summary>One red dot</summary>
        private static readonly byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");
        private static readonly byte[] zip = Latin1("PK\u0003\u0004\0\0\0\0\u00ff\u00fe\u00fd\0more");

        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Images() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string HtmlFile => Path.Combine(folder, "run.html");
        private string GraphPage => Path.Combine(folder, "graph.html");
        private string DotFile => Path.Combine(folder, "graph.dot");

        private static byte[] Latin1(string text) => Encoding.Latin1.GetBytes(text);

        /// <summary>Replies to everything with the same bytes. They say they are text, to show that isn't what decides</summary>
        private class FileApi : HttpMessageHandler, IHttpClientProvider
        {
            private readonly byte[] file;

            public FileApi(byte[] file)
            {
                this.file = file;
                Client = new HttpClient(this);
            }

            public HttpClient Client { get; }
            public CookieContainer CookieContainer { get; } = new CookieContainer();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var content = new ByteArrayContent(file);
                content.Headers.ContentType = new("text/plain");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        }

        private RecipeRunner.Result Run(string steps, byte[] reply = null, params string[] args)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, $"working_directory: '{folder.Replace('\\', '/')}'\nsequence:\n{steps}");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = args, HtmlFile = HtmlFile, GraphFiles = new[] { GraphPage, DotFile } }, new FileApi(reply ?? png));
            result.IsSuccess.Should().BeTrue(result.Error);
            return result;
        }

        /// <summary>Each image in a page, as its format and bytes</summary>
        private static (string Format, byte[] Bytes)[] Images(string page)
            => Regex.Matches(File.ReadAllText(page), "<img [^>]*src=\"data:image/([^;]+);base64,([^\"]*)\"").Select(match => (match.Groups[1].Value, Convert.FromBase64String(match.Groups[2].Value))).ToArray();

        private static string Text(string page) => WebUtility.HtmlDecode(Regex.Replace(File.ReadAllText(page), "<[^>]*>", " "));

        private const string Download = "  - name: download\n    http: { method: get, url: '" + Url + "' }\n";
        private const string Next = "  - name: next\n    transform: { new_model_template: '{{model | string.size}}' }\n";

        [Fact]
        public void Reply_IsShown_Once_InBothPages()
        {
            var result = Run(Download + Next);

            foreach (var page in new[] { HtmlFile, GraphPage })
            {
                Images(page).Should().ContainSingle().Which.Should().BeEquivalentTo(("png", png));
                // The next step was given it too
                Text(page).Should().ContainAll($"An image (png, {png.Length} bytes)", BinaryNote).And.NotContain("\uFFFD");
            }

            result.Notation.Should().Contain(BinaryNote).And.NotContain("\uFFFD");
            File.ReadAllText(DotFile).Should().Contain("Binary data").And.NotContain("\uFFFD");
            // Only the pictures have changed, so templates still get what they did
            result.Output.Trim().Should().Be(Encoding.UTF8.GetString(png).Length.ToString());
        }

        [Fact]
        public void Loaded_IsShown()
        {
            File.WriteAllBytes(Path.Combine(folder, "in.dat"), png);

            Run("  - name: load\n    load: { binary: in.dat }\n");

            Images(HtmlFile).Should().ContainSingle().Which.Should().BeEquivalentTo(("png", png));
            File.ReadAllText(HtmlFile).Should().Contain("<h3>New variable binary</h3>");
        }

        [Fact]
        public void OtherBinary_IsANote_EvenInsideAList()
        {
            var result = Run("  - name: two\n    transform: { new_model_template: '[1, 2]' }\n"
                + "  - name: download\n    is_fan_out: true\n    http: { method: get, url: '" + Url + "' }\n", zip);

            Images(HtmlFile).Should().BeEmpty();
            // Each one's result, then the list of them
            Regex.Matches(Text(HtmlFile), BinaryNote).Should().HaveCount(4);
            new[] { Text(HtmlFile), Text(GraphPage), File.ReadAllText(DotFile), result.Notation }.Should().AllSatisfy(picture => picture.Should().NotContain("\uFFFD"));
        }

        [Fact]
        public void TextWithZeros_IsStillText()
        {
            Run(Download, Latin1("one.txt\0two.txt\0"));

            Text(HtmlFile).Should().Contain("two.txt").And.NotContain("Binary data");
        }

        [Fact]
        public void Svg_IsShown_WithItsText_AndItsSecretsHidden()
        {
            // The save passes on what it was given, which isn't shown as an image again
            Run($"  - name: draw\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{SvgText}'\n  - name: keep\n    save: {{ filename: out.svg }}\n", null, "api_key=abc123");

            var (format, bytes) = Images(HtmlFile).Should().ContainSingle().Subject;
            format.Should().Be("svg+xml");
            Encoding.UTF8.GetString(bytes).Should().Be(SvgText.Replace("{{args.api_key}}", "(hidden)"));
            Text(HtmlFile).Should().Contain("An image (svg, ").And.Contain("<text>(hidden)</text>").And.NotContain("abc123");
        }

        [Fact]
        public void TooBig_IsANote()
        {
            Run(Download, png.Concat(new byte[5_000_000]).ToArray());

            Images(HtmlFile).Should().BeEmpty();
            Text(HtmlFile).Should().Contain($"An image (png, 5,000,0{png.Length} bytes), which is too big to show here");
        }

        public static IEnumerable<object[]> Starts => new[]
        {
            new[] { "png", "\u0089PNG\r\n\u001a\n\0\0\0\rIHDR" },
            new[] { "jpeg", "\u00ff\u00d8\u00ff\u00db\0C" },
            new[] { "gif", "GIF89a\u0001\0" },
            new[] { "webp", "RIFF\u0010\0\0\0WEBPVP8 " },
            new[] { "avif", "\0\0\0 ftypavif\0\0\0\0" },
            new[] { "bmp", "BM\u0046\0\0\0\0\0\0\0\u0036\0\0\0" },
            new[] { "svg+xml", "<svg>" },
            new[] { "svg+xml", "\u00ef\u00bb\u00bf\n<?xml version=\"1.0\"?>\n<!-- a <b> -->\n<!DOCTYPE svg PUBLIC \"a\" \"b\">\n<svg\nwidth='1'>" },
            new[] { null, "" },
            new[] { null, "\u00ff\u00d8" },
            new[] { null, "BMW drivers" },
            new[] { null, "RIFF\u0010\0\0\0WAVEfmt " },
            new[] { null, "<svgs>" },
            new[] { null, "<html><svg></svg></html>" },
            new[] { null, "<!-- <svg> --><p>" },
            new[] { null, "{ \"picture\": \"<svg>\" }" }
        };

        [Theory]
        [MemberData(nameof(Starts))]
        public void Format_ComesFromTheBytes(string format, string start) => (ImageData.Find(Latin1(start))?.Format).Should().Be(format);
    }
}
