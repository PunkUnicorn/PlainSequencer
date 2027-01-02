using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Options;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// --html-file and --hide. These run whole recipes.
    /// </summary>
    public class HttpSequencer_HtmlFile : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_HtmlFile() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string HtmlFile => Path.Combine(folder, "run.html");

        private RecipeRunner.Result Run(string yaml, string[] args = null, string[] hide = null, bool isHtml = true)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = args, HtmlFile = isHtml ? HtmlFile : null, Hide = hide });
        }

        /// <summary>The page's text, as someone would read it</summary>
        private string ReadPage()
        {
            var body = File.ReadAllText(HtmlFile).Split("<main>")[1].Split("</main>")[0];
            return WebUtility.HtmlDecode(Regex.Replace(body, "<[^>]*>", " "));
        }

        private const string FansOut = @"
run_id: fixed
name: my <run>
sequence:
  - name: make
    transform:
      new_model_template: '[ ""<b>one</b>"", ""two"" ]'
    new_variables:
      - key: kept
        value: something new
  - name: each
    is_fan_out: true
    transform:
      is_new_model_plain_text: true
      new_model_template: 'got {{model}}'
";

        [Fact]
        public void Success_ShowsEveryStep_AndItsData()
        {
            Run(FansOut).IsSuccess.Should().BeTrue();

            ReadPage().Should().ContainAll("my <run>", "Succeeded in", "3 steps", "Run fixed", "make", "New variable kept", "something new",
                "Once for each of 2 items", "1 of 2", "2 of 2", "each", "got <b>one</b>", "got two", "Result").And.NotContain("Failed");
        }

        [Fact]
        public void Data_IsEncoded_AndThePageNeedsNothingElse()
        {
            Run(FansOut);

            var page = File.ReadAllText(HtmlFile);
            page.Should().NotContain("<b>one</b>").And.NotContain("my <run>").And.NotContain("http://").And.NotContain("https://");
            page.Should().StartWith("<!DOCTYPE html>").And.NotContain("<!--");
        }

        [Fact]
        public void OtherOutput_IsTheSame()
        {
            var with = Run(FansOut);
            var without = Run(FansOut, isHtml: false);

            with.Output.Should().Be(without.Output);
            with.Progress.Should().Be(without.Progress);
            with.Error.Should().Be(without.Error);
        }

        [Fact]
        public void Fail_IsShown_WithEveryTry_AndTheFailHole()
        {
            var result = Run(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tidy up
      transform:
        new_model_template: '1'
sequence:
  - name: count
    max_retries: 2
    retry_type: fast-backoff
    check:
      pass_template: 'false'
      fail_info_template: 'try {{step.action_execute_count}}'
  - name: never
    transform:
      new_model_template: '1'
");
            result.IsSuccess.Should().BeFalse();

            // Only the page has the tries that were retried
            result.Notation.Should().NotContain("try 1").And.Contain("try 3");
            var page = ReadPage();
            page.Should().ContainAll("Failed", "1 of 1 step failed", "3 tries", "Why it failed", "try 1", "try 2", "try 3", "Fail hole", "tidy up", "is_output_after_failure");
            File.ReadAllText(HtmlFile).Should().NotContain("<b>never</b>");
        }

        [Fact]
        public void WholeRunStopping_IsStillWritten()
        {
            Action run = () => Run("fail_hole:\n  stderr_template: '{{nope.nope}}'\nsequence:\n  - name: fine\n    transform:\n      new_model_template: '1'\n  - name: fails\n    check:\n      pass_template: 'false'\n");

            run.Should().Throw<InvalidOperationException>();
            ReadPage().Should().ContainAll("Failed", "What stopped it", "nope.nope", "fine");
        }

        [Fact]
        public void FilenameThatCantBeWritten_StopsBeforeTheRecipeDoesAnything()
        {
            var saved = Path.Combine(folder, "saved.txt").Replace('\\', '/');
            Directory.CreateDirectory(HtmlFile);

            Action run = () => Run($"sequence:\n  - name: a\n    save:\n      filename: '{saved}'\n");

            run.Should().Throw<Exception>();
            File.Exists(saved).Should().BeFalse();
        }

        private const string UsesArgs = @"
sequence:
  - name: use
    transform:
      new_model_template: '{ ""url"": ""a?k={{args.api_key | html.url_encode}}"", ""raw"": {{args.api_key | string.literal}}, ""other"": ""{{args.other}}"" }'
    new_variables:
      - key: copy
        value: '{{args.api_key}}'
";

        [Theory]
        [InlineData("?key=a b<1>&2")] // As it's written
        [InlineData("?key=a%20b%3C1%3E&2")] // Straight in a url, once it's sent
        [InlineData("key=a+b%3C1%3E%262")] // A form
        [InlineData("<key>a b&lt;1&gt;&amp;2</key>")] // Xml
        public void Secrets_AreHidden_HoweverAnApiRepeatsThem(string reply)
        {
            Run($"sequence:\n  - name: reply\n    transform: {{ is_new_model_plain_text: true, new_model_template: '{reply}' }}\n", new[] { "api_key=a b<1>&2" });

            File.ReadAllText(HtmlFile).Should().Contain("(hidden)");
        }

        [Fact]
        public void SecretArgs_AreHidden_HoweverTheyAreWritten()
        {
            const string secret = "s3cr\"t/&x";
            var result = Run(UsesArgs, new[] { $"api_key={secret}", "other=plain" });

            result.Output.Should().Contain("s3cr", "only the page hides it");
            File.ReadAllText(HtmlFile).Should().NotContain("s3cr").And.NotContain("t/&").And.NotContain("t%2F");
            ReadPage().Should().Contain("a?k=(hidden)").And.Contain("plain");
        }

        [Fact]
        public void Hide_HidesOtherArgs()
        {
            Run(UsesArgs, new[] { "api_key=a1b2c3", "other=plain" }, hide: new[] { "other" });

            ReadPage().Should().NotContain("plain").And.NotContain("a1b2c3");
        }

        [Fact]
        public void Hide_NameThatIsntAnArg_IsAnError()
        {
            var recipe = Path.Combine(folder, "recipe.yml");
            File.WriteAllText(recipe, UsesArgs);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{recipe}\" --args other=1 --html-file \"{HtmlFile}\" --hide othr")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();
            var stdErr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            process.ExitCode.Should().Be(2);
            stdOut.Result.Should().BeEmpty();
            stdErr.Should().Contain("othr");
            File.Exists(HtmlFile).Should().BeFalse();
        }

        [Fact]
        public void VeryBigData_IsCutShort_AndSaysSo()
        {
            Run("sequence:\n  - name: big\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{{for i in 1..60000}}abcde{{end}}'\n");

            ReadPage().Should().Contain("This is the first 200,000 of 300,000 characters");
        }

        [Fact]
        public void LongFanOut_StartsClosed_ExceptForFails()
        {
            Run(@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{1..6}}'
    check:
      pass_template: '{{model != 4}}'
");

            var items = Regex.Matches(File.ReadAllText(HtmlFile), "<details class=\"item\"[^>]*>").Select(item => item.Value.EndsWith(" open>"));
            items.Should().Equal(false, false, false, true, false, false);
        }
    }
}
