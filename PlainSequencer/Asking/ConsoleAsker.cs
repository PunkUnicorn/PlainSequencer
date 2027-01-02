using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Asking
{
    /// <summary>
    /// Asks questions in the console, one at a time. It reads a key at a time, because waiting for a whole line can't be stopped when a question is answered somewhere else, and would then take the answer to the next one
    /// </summary>
    public class ConsoleAsker
    {
        private static readonly TimeSpan betweenLooks = TimeSpan.FromMilliseconds(30);

        private readonly ICommandLineOptions options;
        private readonly IConsoleOutputter outputter;
        private readonly TypingLine line;
        private readonly IKeyboard keyboard;
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1);

        public ConsoleAsker(ICommandLineOptions options, IConsoleOutputter outputter, TypingLine line, IKeyboard keyboard)
        {
            this.options = options;
            this.outputter = outputter;
            this.line = line;
            this.keyboard = keyboard;
        }

        /// <summary>Why the console can't be used, or null. It goes after "because"</summary>
        public string WhyNot
            => options.IsStdIn || options.IsStdInModel || (options.ArgsFiles?.Contains(ArgsReader.StdIn) ?? false) ? "its input is used for something else, by --stdin, --stdin-model or --args-file"
            : options.IsQuiet || !string.IsNullOrWhiteSpace(options.ProgressFile) ? "--quiet and --progress-file keep its output for the result"
            : keyboard.WhyNot;

        /// <summary>Ends once the question is answered, here or anywhere else</summary>
        /// <param name="tryAnswer">Returns false if something else was first</param>
        public async Task AskAsync(Question question, Func<string, bool> tryAnswer)
        {
            try
            {
                await turn.WaitAsync(question.Closed);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                // Such as an Enter that was meant for something before this was asked
                while (keyboard.IsKeyWaiting)
                    keyboard.ReadKey();

                outputter.ProgressLine(Describe(question));
                line.Start();
                question.SetShown();

                while (!question.Answered.IsCompleted)
                {
                    if (!keyboard.IsKeyWaiting)
                    {
                        await Task.WhenAny(Task.Delay(betweenLooks), question.Answered);
                        continue;
                    }

                    if (ReadAnswer(question) is string answer && tryAnswer(answer))
                        return;
                }

                line.Finish();
                outputter.ProgressLine(question.DescribeAnswer(await question.Answered));
            }
            finally
            {
                line.Finish();
                turn.Release();
            }
        }

        /// <summary>Reads one key</summary>
        /// <returns>The answer if that finished it, or null</returns>
        private string ReadAnswer(Question question)
        {
            var key = keyboard.ReadKey();
            if (key.Key == ConsoleKey.Backspace)
                line.Backspace();
            else if (key.Key != ConsoleKey.Enter)
            {
                // The others are keys such as arrows
                if (!char.IsControl(key.KeyChar))
                    line.Type(key.KeyChar);
            }
            else
            {
                var typed = line.Finish().Trim();
                if (typed.Length == 0 && question.DefaultAnswer is not null)
                    return question.DefaultAnswer;

                var answer = typed.Length == 0 ? null : question.Choices.Any() ? question.FindChoice(typed) ?? FindByNumber(question, typed) : typed;
                if (answer is not null)
                    return answer;

                outputter.ProgressLine(typed.Length == 0 ? "It needs an answer" : $"{typed} isn't one of the choices: {string.Join(", ", question.Choices)}");
                line.Start();
            }
            return null;
        }

        /// <summary>Not if any of the choices are numbers themselves, as then it wouldn't be clear which was meant</summary>
        private static bool IsNumbered(Question question) => question.Choices.Any() && !question.Choices.Any(choice => int.TryParse(choice, out _));

        private static string FindByNumber(Question question, string typed)
            => IsNumbered(question) && int.TryParse(typed, out var number) ? question.Choices.ElementAtOrDefault(number - 1) : null;

        private static string Describe(Question question)
        {
            var text = new StringBuilder($"\n{question.Who}\n{question.Text}\n{(string.IsNullOrWhiteSpace(question.Details) ? "" : $"\n{question.Details}\n\n")}");
            foreach (var picture in question.Pictures)
                text.Append($"Picture: {picture.Problem ?? picture.Path}\n");

            var isNumbered = IsNumbered(question);
            for (var index = 0; index < question.Choices.Count; index++)
                text.Append($"  {(isNumbered ? $"{index + 1}." : "-")} {question.Choices[index]}\n");

            var how = !question.Choices.Any() ? "Type your answer" : isNumbered ? "Type its number or name" : "Type one of them";
            text.Append($"{how}, then press Enter{(question.DefaultAnswer is null ? "" : $". Only Enter is {question.DefaultAnswer}")}");
            if (question.DescribeWait() is string wait)
                text.Append($". {wait}");

            return text.ToString();
        }
    }
}
