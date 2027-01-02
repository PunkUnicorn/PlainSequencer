using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SideRuns;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Asking
{
    public enum AnswerOutcome
    {
        Taken,
        /// <summary>Something else answered it first</summary>
        TooLate,
        /// <summary>It's blank, or isn't one of the choices</summary>
        NotAnAnswer,
        NoSuchQuestion
    }

    /// <summary>
    /// Every question of the whole run, including its side runs. It asks each one everywhere that it can, which is the --live page and the console.
    /// Those only show questions and offer answers, and here is where it's decided which one is first
    /// </summary>
    public class Questions
    {
        private readonly object changeLock = new object();
        /// <summary>In the order they were asked. The answered ones are kept too, so that every page can be told about them</summary>
        private readonly List<Question> asked = new();
        private readonly ConsoleAsker console;
        private readonly IConsoleOutputter outputter;
        private readonly bool isPage;
        private int version;
        private TaskCompletionSource change = NewChange();

        public Questions(ICommandLineOptions options, ConsoleAsker console, IConsoleOutputter outputter)
        {
            this.console = console;
            this.outputter = outputter;
            isPage = !string.IsNullOrWhiteSpace(options.Live);
        }

        private static TaskCompletionSource NewChange() => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Why nobody can be asked, or null if someone can</summary>
        public string WhyNobody => isPage || console.WhyNot is null
            ? null
            : $"there's nowhere to ask it. The console can't be used because {console.WhyNot}, and there is no --live page. Use --live, or give the step a default_answer";

        /// <summary>The steps that would ask a question with nobody to answer it, or null. One with a skip_if is left until it runs, as it could be skipped</summary>
        public string FindProblem(SequenceRecipe recipe)
        {
            if (WhyNobody is not string why)
                return null;

            var steps = FindAsks(recipe).Where(step => string.IsNullOrWhiteSpace(step.ask.default_answer) && string.IsNullOrWhiteSpace(step.skip_if)).ToArray();
            return steps.Any() ? $"{string.Join(", ", steps.Select(step => $"'{step.name ?? "unnamed"}'").Distinct())} can't ask a question, because {why}" : null;
        }

        /// <summary>Whether the recipe has questions that can only be answered in the page</summary>
        public bool IsPageNeeded(SequenceRecipe recipe) => isPage && console.WhyNot is not null && FindAsks(recipe).Any();

        private static IEnumerable<SequenceItem> FindAsks(SequenceRecipe recipe)
            => SideRecipes.All(recipe)
                .SelectMany(each => (each.sequence ?? new()).Concat(each.fail_hole is { is_fail_to_sequence: true } hole ? hole.sequence ?? new() : new()))
                .Where(step => step?.ask is not null);

        /// <summary>Asks it everywhere, and waits for the first answer. The time to answer starts once it's in front of someone</summary>
        public async Task<Answer> AskAsync(Question question, CancellationToken cancelToken = default)
        {
            lock (changeLock)
            {
                asked.Add(question);
                Changed(question);
            }

            using var stopping = cancelToken.Register(() => TryAnswer(question, new Answer(null, AnsweredBy.Stopped)));

            if (isPage)
                question.SetShown();

            if (question.MaxWaitSeconds is int seconds)
                _ = GiveUpAsync(question, seconds);

            if (console.WhyNot is null)
                // Even if the page is first, so that the console has finished with the question before the next step has anything to show
                await AskInConsoleAsync(question);
            else
                outputter.ProgressLine($"{question.Who} - Waiting for an answer in the web page: {question.Text}");

            return await question.Answered;
        }

        private async Task AskInConsoleAsync(Question question)
        {
            try
            {
                await console.AskAsync(question, text => TryAnswer(question, new Answer(text, AnsweredBy.Console)));
            }
            catch (Exception e) when (isPage)
            {
                // Such as a terminal that has gone
                outputter.ProgressLine($"Couldn't ask in the console, so answer in the web page instead. {e.Message}");
            }
        }

        private async Task GiveUpAsync(Question question, int seconds)
        {
            // About as long as a delay can be
            const int mostSeconds = 4_000_000;

            await Task.WhenAny(question.Shown, question.Answered);
            await Task.WhenAny(question.Answered, Task.Delay(TimeSpan.FromSeconds(Math.Min(seconds, mostSeconds)), question.Closed));
            TryAnswer(question, new Answer(question.DefaultAnswer, AnsweredBy.Nobody));
        }

        private bool TryAnswer(Question question, Answer answer)
        {
            lock (changeLock)
            {
                if (!question.TryAnswer(answer))
                    return false;

                Changed(question);
                return true;
            }
        }

        /// <summary>For the page. A choice is by its place in the list, as its text can have a secret hidden in it there</summary>
        public AnswerOutcome AnswerInPage(string id, int? choice, string text)
        {
            Question question;
            lock (changeLock)
                question = asked.FirstOrDefault(each => each.Id == id);
            if (question is null)
                return AnswerOutcome.NoSuchQuestion;

            var answer = question.Choices.Any() ? question.Choices.ElementAtOrDefault(choice ?? -1) : text?.Trim();
            if (string.IsNullOrEmpty(answer))
                return AnswerOutcome.NotAnAnswer;

            return TryAnswer(question, new Answer(answer, AnsweredBy.Page)) ? AnswerOutcome.Taken : AnswerOutcome.TooLate;
        }

        /// <summary>The questions that have been asked or answered since a version, which starts at -1. Then it leaves out those already answered, as there's nothing to do about them</summary>
        public (int Version, IReadOnlyList<Question> Changed) ChangesSince(int earlier)
        {
            lock (changeLock)
                return (version, asked.Where(question => question.Version > earlier && (earlier >= 0 || !question.Answered.IsCompleted)).ToArray());
        }

        /// <summary>Finishes once there is a later version than this, or straight away if there is already</summary>
        public Task WaitForChangeAsync(int earlier)
        {
            lock (changeLock)
                return version > earlier ? Task.CompletedTask : change.Task;
        }

        /// <summary>Only call it with the lock</summary>
        private void Changed(Question question)
        {
            question.Version = ++version;
            change.SetResult();
            change = NewChange();
        }
    }
}
