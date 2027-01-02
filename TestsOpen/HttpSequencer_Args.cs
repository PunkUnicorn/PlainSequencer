using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Options;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// --args and --args-file, which can be stdin. Those about how they work together start the real program, because it is the one that reads them
    /// </summary>
    public class HttpSequencer_Args : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Args() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string WriteFile(string name, string text)
        {
            var filename = Path.Combine(folder, name);
            File.WriteAllText(filename, text);
            return filename;
        }

        private (int ExitCode, string StdOut, string StdErr) RunProgram(string template, string options, string stdIn = "")
        {
            var recipe = WriteFile("recipe.yml", $"sequence:\n  - name: first\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{template}'\n");
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{recipe}\" --quiet {options}")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();
            var stdErr = process.StandardError.ReadToEndAsync();
            try
            {
                process.StandardInput.Write(stdIn);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // It finished without reading stdin
            }
            process.WaitForExit();
            return (process.ExitCode, stdOut.Result.Trim(), stdErr.Result);
        }

        [Theory]
        // One on each line, where the rest of the line is the value
        [InlineData("a=1\nb=2", "a[1] b[2]")]
        [InlineData("\r\n# a=0\r\n a = 1 \r\n\r\nb=2\r\n", "a[1] b[2]")]
        [InlineData("a=x,y=1|z=2:w=3\nb=2", "a[x,y=1|z=2:w=3] b[2]")]
        [InlineData("a=' 1 '\nb=\"2\"\nc='\nd=\"x\" y", "a[ 1 ] b[2] c['] d[\"x\" y]")]
        [InlineData("a=\nb=x==", "a[] b[x==]")]
        [InlineData("a=\"x\" or \"y\"\nb=\"\"", "a[\"x\" or \"y\"] b[]")]
        // All on one line
        [InlineData("a=1,b=2,c=3\n", "a[1] b[2] c[3]")]
        [InlineData("a=1 | b=2 | c=3", "a[1] b[2] c[3]")]
        [InlineData("a=1:b=2:c=3", "a[1] b[2] c[3]")]
        [InlineData("# a comment\na=1,b=2,", "a[1] b[2]")]
        [InlineData("a=http://localhost:8080/x,b=10:30", "a[http://localhost:8080/x] b[10:30]")]
        [InlineData("a=Ann,Bob,b=2", "a[Ann,Bob] b[2]")]
        [InlineData("a=1|b=x,y=2|c=3", "a[1] b[x,y=2] c[3]")]
        [InlineData("a=\"x=1,y=2\", b='p|q=3',c=3", "a[x=1,y=2] b[p|q=3] c[3]")]
        [InlineData("a=it's,b=what's", "a[it's] b[what's]")]
        [InlineData("a=1,", "a[1,]")]
        [InlineData("a=,b=2", "a[] b[2]")]
        [InlineData("", "")]
        public void Values_AreSplitUp(string text, string expected)
            => string.Join(" ", ArgsReader.Parse(text, "test").Select(pair => $"{pair.Name}[{pair.Value}]")).Should().Be(expected);

        [Theory]
        [InlineData("a=1\n\nhunter2\n", "test line 3 isn't name=value")]
        [InlineData("=hunter2", "test line 1 isn't name=value")]
        [InlineData("a=1\nb=2\na=hunter2", "test has more than one value for: a")]
        public void Mistakes_AreErrors_WithoutShowingWhatCouldBeSecret(string text, string expected)
            => ((Action)(() => ArgsReader.Parse(text, "test"))).Should().Throw<FormatException>().Which.Message.Should().Be(expected);

        [Theory]
        [InlineData("stdin")]
        [InlineData("-")]
        public void LaterFilesReplaceEarlierOnes_ButTheCommandLineWins(string stdInName)
        {
            var file = WriteFile("args.txt", "a=file\nb=file\nc=caf\u00e9\n");

            var (exitCode, stdOut, stdErr) = RunProgram("{{args.a}} {{args.b}} {{args.c}} {{args.d}}", $"--args a=args --args-file \"{file}\" {stdInName}", "b=\u03c0,d=stdin\n");

            stdErr.Should().BeEmpty();
            exitCode.Should().Be(0);
            stdOut.Should().Be("\"args \u03c0 caf\u00e9 stdin\"");
        }

        [Fact]
        public void Secrets_AreHiddenInTheWebPage()
        {
            var file = WriteFile("args.txt", "api_key=hunter2\nuser=paul1234\n");
            var page = Path.Combine(folder, "run.html");

            RunProgram("{{args.api_key}} {{args.user}}", $"--args-file \"{file}\" --hide user --html-file \"{page}\"").ExitCode.Should().Be(0);

            File.ReadAllText(page).Should().Contain("(hidden)").And.NotContain("hunter2").And.NotContain("paul1234");
        }

        [Theory]
        [InlineData("--args a=New York", "'York' in --args isn't name=value")]
        [InlineData("--args-file missing-file.txt", "missing-file.txt")]
        [InlineData("--args-file stdin", "stdin line 1 isn't name=value")]
        [InlineData("--args-file stdin --stdin-model", "only one of")]
        [InlineData("--args a=1 a=2", "--args has more than one value for: a")]
        public void WrongOptions_AreErrors(string options, string expectedError)
        {
            var (exitCode, stdOut, stdErr) = RunProgram("a", options, "hunter2");

            exitCode.Should().Be(2);
            stdOut.Should().BeEmpty();
            stdErr.Should().Contain(expectedError).And.NotContain("hunter2").And.NotContain("Unhandled");
        }
    }
}
