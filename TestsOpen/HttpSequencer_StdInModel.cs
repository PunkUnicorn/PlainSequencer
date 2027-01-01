using FluentAssertions;
using PlainSequencer;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// --stdin-model, which gives the first step its model. These start the real program, because it is the one that sets up stdin
    /// </summary>
    public class HttpSequencer_StdInModel : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_StdInModel() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private (int ExitCode, string StdOut, string StdErr) RunProgram(string yaml, string stdIn, string options = "--stdin-model")
        {
            var script = Path.Combine(folder, "script.yml");
            File.WriteAllText(script, yaml);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{script}\" --quiet {options}")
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
            return (process.ExitCode, stdOut.Result.Replace("\r", "").Trim(), stdErr.Result);
        }

        private static string Step(string template, string setting = "take_only_n: 99")
            => $"sequence:\n  - name: first\n    {setting}\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{template}'\n";

        [Theory]
        [InlineData("{ \"name\": \"caf\\u00e9\" }", "{{model.name}}", "caf\u00e9")]
        [InlineData("plain \u03c0 text\r\n", "[{{model}}]", "[plain \u03c0 text]")]
        [InlineData("two\nlines\n", "{{model | string.split \"\\n\" | array.size}}", "2")]
        [InlineData("7", "{{model + 1}}", "8")]
        public void FirstStep_GetsStdInAsItsModel(string stdIn, string template, string expected)
        {
            var (exitCode, stdOut, stdErr) = RunProgram(Step(template), stdIn);

            stdErr.Should().BeEmpty();
            exitCode.Should().Be(0);
            stdOut.Should().Be($"\"{expected}\"");
        }

        [Theory]
        [InlineData("is_model_array: true")]
        [InlineData("fan_out_model: '{{model}}'")]
        public void FirstStep_CanFanOutStdIn(string setting)
        {
            var (exitCode, stdOut, _) = RunProgram(Step("{{peer_index}}={{model.id}}", setting), "[ { \"id\": \"a\" }, { \"id\": \"b\" } ]");

            exitCode.Should().Be(0);
            stdOut.Should().Be("[\n  \"1=a\",\n  \"2=b\"\n]");
        }

        [Theory]
        [InlineData("")]
        [InlineData("\r\n")]
        public void EmptyStdIn_IsNoModel(string stdIn)
        {
            RunProgram(Step("{{model == null}}"), stdIn).StdOut.Should().Be("\"true\"");

            var (exitCode, _, stdErr) = RunProgram(Step("a", "is_model_array: true"), stdIn);
            exitCode.Should().Be(1);
            stdErr.Should().Contain("there is no model");
        }

        [Fact]
        public void WithoutTheOption_StdInIsIgnored()
            => RunProgram(Step("{{model == null}}"), "[1]", "").StdOut.Should().Be("\"true\"");

        [Fact]
        public void WithTheStdInOption_IsAnError()
        {
            var (exitCode, stdOut, stdErr) = RunProgram(Step("a"), "[1]", "--stdin-model --stdin");

            exitCode.Should().Be(2);
            stdOut.Should().BeEmpty();
            stdErr.Should().Contain("either --stdin or --stdin-model");
        }
    }
}
