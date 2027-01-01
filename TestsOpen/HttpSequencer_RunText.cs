using FluentAssertions;
using Newtonsoft.Json;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The text that goes to and from run steps. On Windows cmd and PowerShell use their console's encoding, which Utf8Console changes to utf-8
    /// </summary>
    public class HttpSequencer_RunText : IDisposable
    {
        private const string NonEnglish = "\u03c0\u03b5\u03c1\u1f76 caf\u00e9";

        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_RunText() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private ScriptRunner.Result Run(string exec, string args, string firstStep = "")
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, $"command_directory: '{folder}'\nsequence:\n{firstStep}  - name: run\n    run:\n      exec: {exec}\n      args: |-\n        {args}\n");
            return ScriptRunner.Run(new CommandLineOptions { YamlFile = filename });
        }

        private static ScriptRunner.Result Passed(ScriptRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            return result;
        }

        private static string Text(ScriptRunner.Result result) => JsonConvert.DeserializeObject<string>(Passed(result).Output);

        [Fact]
        public void Filenames_KeepEveryAlphabet()
        {
            File.WriteAllText(Path.Combine(folder, $"{NonEnglish}.txt"), "");

            var result = OperatingSystem.IsWindows() ? Run("cmd", "/c dir /b *.txt") : Run("/bin/sh", "-c \"ls *.txt\"");

            Text(result).Should().Be($"{NonEnglish}.txt");
        }

        [Fact]
        public void TheModel_KeepsEveryAlphabet_ThereAndBack()
        {
            var first = $"  - name: first\n    transform: {{ is_new_model_plain_text: true, new_model_template: '{NonEnglish}' }}\n";

            var result = OperatingSystem.IsWindows()
                ? Run("powershell", "-NoProfile -Command \"[Console]::In.ReadToEnd()\"", first)
                : Run("cat", "-", first);

            Text(result).Should().Be(NonEnglish);
        }

        [Fact]
        public void StdErr_KeepsEveryAlphabet()
        {
            var result = OperatingSystem.IsWindows()
                ? Run("cmd", $"/c \"echo {NonEnglish}>&2& exit 3\"")
                : Run("/bin/sh", $"-c \"echo {NonEnglish} >&2; exit 3\"");

            result.IsSuccess.Should().BeFalse();
            // The command is in the diagram too, so look for stderr's text on a line of its own
            result.Error.Should().Contain($"non-zero exitcode: 3").And.Contain($"\\n{NonEnglish}");
        }

        /// <summary>cmd would change all of these, which is why it isn't used to change the encoding</summary>
        [Fact]
        public void Args_AreGivenAsTheyAre()
        {
            const string text = "%OS% a&b a^b <c> !d!";

            var result = OperatingSystem.IsWindows()
                ? Run("powershell", $"-NoProfile -Command \"'{text}'\"")
                : Run("/bin/sh", $"-c \"echo '{text}'\"");

            Text(result).Should().Be(text);
        }

        [Fact]
        public void TheHelper_IsntSeenByTheProgram()
        {
            Passed(OperatingSystem.IsWindows() ? Run("cmd", "/c set") : Run("env", "")).Output.Should().NotContain("PLAINSEQUENCER_HELPER");
        }

        /// <summary>It fails as it always has, rather than looking as if the helper was the program</summary>
        [Fact]
        public void ProgramThatIsntThere_IsNamed()
        {
            var result = Run("no-such-program", "x");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Error: ").And.NotContain("exitcode").And.NotContain("HELPER");
            result.Error.Split("Error: ").Last().Should().Contain("no-such-program");
        }
    }
}
