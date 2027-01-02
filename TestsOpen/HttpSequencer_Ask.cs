using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Asking;
using PlainSequencer.Options;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>Stands in for someone at the console. Each time the console is ready for an answer, it types the next of these, so it has to have one for each time</summary>
    internal class Typist : TextWriter, IKeyboard
    {
        private readonly Queue<string> answers;
        private readonly bool isNobody;
        private readonly Queue<char> keys = new Queue<char>();
        private readonly StringBuilder shown = new StringBuilder();

        /// <param name="answers">None for nobody being there. \r is Enter, and \b is backspace</param>
        public Typist(params string[] answers)
        {
            this.answers = new Queue<string>(answers);
            isNobody = answers.Length == 0;
        }

        public TypingLine Line => new TypingLine(this);
        public override Encoding Encoding => Encoding.UTF8;
        public string Shown => shown.ToString().Replace("\r", "");
        public string WhyNot => null;
        public bool IsKeyWaiting
        {
            get
            {
                lock (keys)
                    return keys.Any();
            }
        }

        /// <summary>Types something now, whether or not anything is ready for it</summary>
        public void Answer(string text)
        {
            lock (keys)
                text.ToList().ForEach(keys.Enqueue);
        }

        public ConsoleKeyInfo ReadKey()
        {
            char key;
            lock (keys)
                key = keys.Dequeue();
            return new ConsoleKeyInfo(key, key switch { '\r' => ConsoleKey.Enter, '\b' => ConsoleKey.Backspace, _ => ConsoleKey.NoName }, false, false, false);
        }

        public override void Write(char value) => shown.Append(value);

        public override void Write(string value)
        {
            shown.Append(value);
            if (value != "> " || isNobody)
                return;

            // Rather than waiting for ever
            if (!answers.TryDequeue(out var answer))
                throw new InvalidOperationException("The test has no more answers");
            Answer(answer);
        }
    }

    /// <summary>ask steps in the console, or with nobody to ask. HttpSequencer_AskInPage.cs has those in the --live page</summary>
    public class HttpSequencer_Ask : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Ask() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private RecipeRunner.Result Run(string yaml, Typist typist = null, Action<CommandLineOptions> change = null)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            var options = new CommandLineOptions { YamlFile = filename, Args = new[] { $"folder={folder}" } };
            change?.Invoke(options);
            return RecipeRunner.Run(options, keyboard: typist, typingLine: typist?.Line);
        }

        private static string Ask(string settings, string more = "") => $"sequence:\n  - name: look\n{more}    ask: {{ question: 'Is it right?', {settings} }}\n";

        private static string Text(RecipeRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            return result.Output.Trim().Trim('"');
        }

        [Theory]
        [InlineData("choices: [Yes, No, Not sure]", "No\r", "No")]
        [InlineData("choices: [Yes, No, Not sure]", "not SURE \r", "Not sure")]
        [InlineData("choices: [Yes, No, Not sure]", "3\r", "Not sure")]
        [InlineData("choices: [3, 2, 1]", "1\r", "1")]
        [InlineData("choices: [1.5, true]", "TRUE\r", "true")]
        [InlineData("choices: '{{[\"a\", 7, 7, 1.5]}}'", "1.5\r", "1.5")]
        [InlineData("choices: [yes, YES]", "YES\r", "YES")]
        [InlineData("choices: [Yes, No], default_answer: No", "\r", "No")]
        [InlineData("default_answer: fine", " \r", "fine")]
        [InlineData("default_answer: fine", "\b1x\b2\u0001\r", "12")]
        [InlineData("default_answer: fine", "é好🌍\b!\r", "é好!")]
        public void Answer_IsTheResult(string settings, string typed, string expected)
            => Text(Run(Ask(settings), new Typist(typed))).Should().Be(expected);

        [Fact]
        public void Question_IsShownWithItsChoices()
        {
            var result = Run(Ask("choices: [Yes, No], picture: '{{args.folder}}/shop.png', default_answer: No, max_wait_seconds: 3600"), new Typist("1\r"));

            result.Progress.Replace("\r", "").Should().Contain("\nlook\nIs it right?\nPicture: There's no image to show, because there's no file at ")
                .And.Contain("\n  1. Yes\n  2. No\nType its number or name, then press Enter. Only Enter is No. If nobody answers within 3600 seconds, it's No\n");
            result.Notation.Should().Contain("Asked: Is it right?").And.Contain("Choices: Yes, No").And.Contain("Answered in the console: Yes");
        }

        [Fact]
        public void Text_IsShownAboveTheChoices_AndKeptInTheNotes()
        {
            var result = Run(Ask("choices: [Yes, No], text: \"\\n  a   1\\nbb  {{1 + 1}}\\n\""), new Typist("1\r"));

            result.Progress.Replace("\r", "").Should().Contain("\nIs it right?\n\n  a   1\nbb  2\n\n  1. Yes\n");
            result.Notation.Should().Contain("With the text:");
        }

        [Theory]
        [InlineData("'{{[1, 2]}}'", "\n\n[\n  1,\n  2\n]\n\n")]
        [InlineData("'{{args.nope}}'", "Is it right?\nType your answer")]
        public void Text_ThatIsData_IsLaidOutAsJson_AndBlankIsLeftOut(string text, string expected)
            => Run(Ask($"text: {text}"), new Typist("a\r")).Progress.Replace("\r", "").Should().Contain(expected);

        [Fact]
        public void WhatIsntAnAnswer_IsAskedForAgain()
        {
            var result = Run(Ask("choices: [Yes, No]"), new Typist("\r", "maybe\r", "3\r", "0\r", "2\r"));

            Text(result).Should().Be("No");
            result.Progress.Should().Contain("It needs an answer").And.Contain("maybe isn't one of the choices: Yes, No").And.Contain("3 isn't one").And.Contain("0 isn't one");
        }

        [Fact]
        public void KeysFromBeforeTheQuestion_ArentItsAnswer()
        {
            var typist = new Typist("2\r");
            typist.Answer("1\r");

            Text(Run(Ask("choices: [Yes, No]"), typist)).Should().Be("No");
        }

        [Fact]
        public void Answer_CanBeUsedByLaterSteps_AndSaved_AndRepeated()
        {
            var result = Run(@"
sequence:
  - name: pick a number
    repeat_until: '{{this_model > 5}}'
    new_variables: [ { key: picked, value: '{{this_model}} after {{repeat_no}}' } ]
    ask:
      question: 'Go {{repeat_no}}, over 5?'
      save: { filename: '{{args.folder}}/answers.txt', content_template: '{{this_model}};', is_append: true }
  - name: sure
    ask: { question: 'Is {{model}} right?', choices: [Yes, No] }
  - name: is it
    check: { pass_template: '{{model == ""Yes""}}' }
  - name: say
    transform: { is_new_model_plain_text: true, new_model_template: '{{picked}}' }
", new Typist("3\r", "5\r", "8\r", "yes\r"));

            Text(result).Should().Be("8 after 3");
            result.Progress.Should().Contain("Go 3, over 5?").And.Contain("Is 8 right?");
            File.ReadAllText(Path.Combine(folder, "answers.txt")).Should().Be("3;5;8;");
        }

        [Fact]
        public void NumberThatIsTyped_IsText()
            => Text(Run("sequence:\n  - name: a\n    ask: { question: 'How many?' }\n  - name: b\n    transform: { new_model_template: '{{model | object.typeof}}' }\n", new Typist("12\r"))).Should().Be("string");

        [Fact]
        public void Items_AreAskedOneAtATime_AndSayWhichTheyAre_EvenInAnotherRecipe()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), "sequence:\n  - name: inside\n    ask: { question: 'What is {{model}}?' }\n");
            var typist = new Typist("a\r", "b\r", "c\r");

            var result = Run(@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{[""x"", ""y"", ""z""]}}'
    fan_out_max_at_once: 3
    recipe: { file: side.yaml }
", typist);

            // Which is asked first can change, but each still gets the answer to its own
            result.Error.Should().BeEmpty();
            var asked = result.Progress.Replace("\r", "").Split('\n').Where(line => line.StartsWith("What is ")).Select(line => line["What is ".Length]).ToArray();
            var answers = Newtonsoft.Json.JsonConvert.DeserializeObject<string[]>(result.Output);
            asked.Should().BeEquivalentTo(new[] { 'x', 'y', 'z' });
            for (var index = 0; index < 3; index++)
                answers[asked[index] - 'x'].Should().Be("abc"[index].ToString());
            result.Progress.Should().ContainAll("[item 1] inside", "[item 2] inside", "[item 3] inside");
        }

        [Fact]
        public void OtherOutput_GoesBeforeWhatHasBeenTyped()
        {
            var typist = new Typist();
            var line = typist.Line;
            line.Start();
            line.Type('h');
            line.Type('i');
            line.WriteAround(() => typist.Write("progress\n"));
            line.Type('!');

            line.Finish().Should().Be("hi!");
            typist.Shown.Should().Be("> hi\nprogress\n> hi!\n");
        }

        [Fact]
        public void NobodyInTime_GivesTheDefaultAnswer()
        {
            var typist = new Typist("half an answ");

            var result = Run(Ask("default_answer: fine, max_wait_seconds: 1"), typist);

            Text(result).Should().Be("fine");
            result.Progress.Should().Contain("Nobody answered within 1 second, so it's fine");
            typist.Shown.Should().Be("> half an answ\n");
        }

        [Fact]
        public void NobodyInTime_WithoutADefaultAnswer_Fails_AndARetryAsksAgain()
        {
            var failed = Run(Ask("max_wait_seconds: 1"), new Typist());
            failed.IsSuccess.Should().BeFalse();
            failed.Error.Should().Contain("Nobody answered within 1 second").And.Contain("Question: Is it right?");

            Text(Run(Ask("max_wait_seconds: 1", "    max_retries: 1\n    retry_type: fast-backoff\n"), new Typist("", "late\r"))).Should().Be("late");
        }

        [Fact]
        public async Task TimeToAnswer_StartsOnceItsShown()
        {
            var options = new CommandLineOptions();
            var typist = new Typist();
            var output = new ConsoleOutputterTest();
            var questions = new Questions(options, new ConsoleAsker(options, output, typist.Line, typist), output);
            Question first = new Question { Who = "first", Text = "a" }, second = new Question { Who = "second", Text = "b", MaxWaitSeconds = 1, DefaultAnswer = "nobody" };

            var asking = Task.Run(() => questions.AskAsync(first));
            await first.Shown;
            var waiting = Task.Run(() => questions.AskAsync(second));
            await Task.Delay(1500);
            second.Answered.IsCompleted.Should().BeFalse();

            typist.Answer("done\r");
            (await asking).Should().Be(new Answer("done", AnsweredBy.Console));
            (await waiting).Should().Be(new Answer("nobody", AnsweredBy.Nobody));
        }

        [Fact]
        public void NobodyToAsk_IsAnErrorBeforeAnythingRuns()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), "sequence:\n  - name: inside\n    ask: { question: 'Well?' }\n");

            var result = Run(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: in the hole
      ask: { question: a }
sequence:
  - name: first
    save: { filename: '{{args.folder}}/saved.txt', content_template: x }
  - name: aside
    recipe: { file: side.yaml }
  - name: fine
    ask: { question: a, default_answer: b }
");

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Error.Trim().Should().Be("'in the hole', 'inside' can't ask a question, because there's nowhere to ask it. The console can't be used because this is a test without one, and there is no --live page. Use --live, or give the step a default_answer");
            File.Exists(Path.Combine(folder, "saved.txt")).Should().BeFalse();
        }

        [Theory]
        [InlineData("is_quiet")]
        [InlineData("progress_file")]
        [InlineData("stdin_model")]
        [InlineData("args_stdin")]
        public void Console_IsntUsedWhenItsForSomethingElse(string option)
            => Run(Ask("choices: [Yes, No]"), new Typist("1\r"), options =>
            {
                options.IsQuiet = option == "is_quiet";
                options.ProgressFile = option == "progress_file" ? Path.Combine(folder, "progress.txt") : null;
                options.IsStdInModel = option == "stdin_model";
                options.ArgsFiles = option == "args_stdin" ? new[] { ArgsReader.StdIn } : null;
            }).Error.Should().Contain("'look' can't ask a question").And.Contain("The console can't be used because");

        [Fact]
        public void NobodyToAsk_UsesTheDefaultAnswer_AndASkippedOneDoesntMatter()
        {
            var result = Run(Ask("default_answer: fine"));
            Text(result).Should().Be("fine");
            result.Notation.Should().Contain("Nobody could be asked, so it's fine");

            Text(Run("sequence:\n  - name: a\n    transform: { is_new_model_plain_text: true, new_model_template: kept }\n  - name: b\n    skip_if: '{{true}}'\n    ask: { question: a }\n")).Should().Be("kept");

            // It isn't retried, as that can't help
            Run(Ask("choices: [Yes]", "    skip_if: '{{args.is_build}}'\n    max_retries: 2\n")).Error.Should().Contain("'look' can't ask its question, because there's nowhere to ask it");
        }

        [Theory]
        [InlineData("ask: { choices: [a] }", "'a' has an ask with no question")]
        [InlineData("ask: { question: a, max_wait_seconds: 0 }", "'a' has a max_wait_seconds of 0")]
        [InlineData("ask: { question: a, choices: [] }", "'a' has choices with nothing in them")]
        [InlineData("ask: { question: a, choices: [b, c], default_answer: d }", "'a' has a default_answer of d, which isn't one of its choices: b, c")]
        [InlineData("ask: { question: '{{a' }", "'a' has a broken template in ask.question")]
        public void Mistakes_AreFoundBeforeItRuns(string step, string expected)
        {
            var result = Run($"sequence:\n  - name: a\n    {step}\n", new Typist("a\r"));

            result.Progress.Should().BeEmpty();
            result.Error.Should().Contain("Mistakes in the recipe").And.Contain(expected);
        }

        [Theory]
        [InlineData("question: '{{args.nope}}'", "because it's blank")]
        [InlineData("question: a, choices: '{{args.nope}}'", "nothing to choose from")]
        [InlineData("question: a, choices: '{{[1, 2]}}', default_answer: 3", "has a default_answer of 3, which isn't one of its choices: 1, 2")]
        [InlineData("question: a, choices: '{{[{a: 1}]}}'", "choices that aren't text or numbers")]
        public void TemplatesThatDontWork_FailTheStep(string settings, string expected)
            => Run($"sequence:\n  - name: a\n    ask: {{ {settings} }}\n", new Typist("a\r")).Error.Should().Contain(expected);

        [Fact]
        public void CheckingAndDrawing_DontNeedAnyoneToAsk()
        {
            Run(Ask("choices: [Yes, No]"), change: options => options.IsCheckRecipe = true).Output.Trim().Should().Be("No mistakes found. Only running the recipe can show whether it works");
            Run(Ask("choices: [Yes, No]"), change: options => options.IsDrawRecipe = true).Output.Should().Contain("look");
        }

        [Fact]
        public void RealProgram_WithoutAKeyboard_DoesntWaitForever()
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, Ask("choices: [Yes, No]"));
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{filename}\"")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();

            process.StandardError.ReadToEnd().Should().Contain("its input isn't a keyboard");
            process.WaitForExit();
            process.ExitCode.Should().Be(1);
            stdOut.Result.Should().BeEmpty();
        }

        private class LinuxFactAttribute : FactAttribute
        {
            public LinuxFactAttribute()
            {
                if (!OperatingSystem.IsLinux())
                    Skip = "Only Linux can make a terminal without a window, with its python";
            }
        }

        /// <summary>A terminal shows each key itself unless it's told not to, so this makes sure that none are there twice</summary>
        [LinuxFact]
        public void RealProgram_InATerminal_TakesTheAnswer()
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, "sequence:\n  - name: look\n    ask: { question: 'Well?' }\n");
            var terminal = Path.Combine(folder, "terminal.py");
            File.WriteAllText(terminal, @"
import os, pty, sys, time
pid, terminal = pty.fork()
if pid == 0:
    os.execvp('dotnet', ['dotnet'] + sys.argv[1:])
shown, is_typed = b'', False
while True:
    try:
        new = os.read(terminal, 4096)
    except OSError:
        break
    if not new:
        break
    shown += new
    if not is_typed and b'\n> ' in shown:
        is_typed = True
        for key in 'not good\x7f\x7f\x7f\x7fwell\r':
            os.write(terminal, key.encode())
            time.sleep(.05)
sys.stdout.buffer.write(shown)
sys.exit(os.waitstatus_to_exitcode(os.waitpid(pid, 0)[1]))
");
            using var process = Process.Start(new ProcessStartInfo("python3", $"\"{terminal}\" \"{typeof(Program).Assembly.Location}\" -y \"{filename}\"") { RedirectStandardOutput = true });
            var shown = process.StandardOutput.ReadToEnd().Replace("\r", "");
            process.WaitForExit();

            process.ExitCode.Should().Be(0, shown);
            shown.Should().Contain("\n> not good\b \b\b \b\b \b\b \bwell\n").And.EndWith("\"not well\"\n");
        }
    }
}
