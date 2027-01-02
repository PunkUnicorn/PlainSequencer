using PlainSequencer.Logging;
using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Asking
{
    public enum AnsweredBy
    {
        Console,
        Page,
        /// <summary>It ran out of time</summary>
        Nobody,
        /// <summary>The whole run was stopped</summary>
        Stopped
    }

    /// <param name="Text">Null if nobody answered</param>
    public record Answer(string Text, AnsweredBy By);

    /// <summary>
    /// One question that is waiting for a person. It can be shown in several places, and only takes the first answer, whichever that comes from
    /// </summary>
    public class Question
    {
        private readonly TaskCompletionSource<Answer> answered = new TaskCompletionSource<Answer>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource closed = new CancellationTokenSource();

        /// <summary>Can't be guessed, so only something that has been shown the question can answer it</summary>
        public string Id { get; } = RandomNumberGenerator.GetHexString(16, lowercase: true);

        /// <summary>Which step is asking, and for which item</summary>
        public string Who { get; init; }
        public string Text { get; init; }

        /// <summary>More to show with it, or blank. None once it's answered, as it can be long</summary>
        public string Details { get; set; }

        /// <summary>None if the answer can be any text</summary>
        public IReadOnlyList<string> Choices { get; init; } = Array.Empty<string>();
        /// <summary>None once it's answered, as they can be big</summary>
        public IReadOnlyList<FoundPicture> Pictures { get; set; } = Array.Empty<FoundPicture>();

        /// <summary>Null if there isn't one</summary>
        public string DefaultAnswer { get; init; }

        /// <summary>Null to wait for as long as it takes</summary>
        public int? MaxWaitSeconds { get; init; }

        /// <summary>The version of <see cref="Questions"/> when this last changed</summary>
        internal int Version { get; set; }

        /// <summary>Ends once there is an answer, or nobody gave one in time</summary>
        public Task<Answer> Answered => answered.Task;

        /// <summary>Cancelled once it's answered, for anything that is waiting for something else</summary>
        public CancellationToken Closed => closed.Token;

        /// <summary>Ends once it's in front of someone, as it can have to wait for the console</summary>
        public Task Shown => shown.Task;

        public void SetShown() => shown.TrySetResult();

        /// <returns>False if something else has already answered it, and then this one is ignored</returns>
        internal bool TryAnswer(Answer answer)
        {
            if (!answered.TrySetResult(answer))
                return false;

            Pictures = Array.Empty<FoundPicture>();
            Details = null;
            closed.Cancel();
            return true;
        }

        /// <summary>A choice can be typed in any case, unless that could be two of them</summary>
        /// <returns>Null if it isn't one of them</returns>
        public string FindChoice(string text)
        {
            if (Choices.Contains(text))
                return text;

            return Choices.Where(choice => string.Equals(choice, text, StringComparison.OrdinalIgnoreCase)).ToArray() is [var only] ? only : null;
        }

        /// <summary>What happens if nobody answers, or null if it waits for as long as it takes</summary>
        public string DescribeWait() => MaxWaitSeconds is null ? null
            : $"If nobody answers within {HtmlDetailsWriter.Count(MaxWaitSeconds.Value, "second")}, {(DefaultAnswer is null ? "the step fails" : $"it's {DefaultAnswer}")}";

        /// <summary>For the places that it wasn't answered in, and for the step's notes</summary>
        public string DescribeAnswer(Answer answer) => answer switch
        {
            { By: AnsweredBy.Console } => $"Answered in the console: {answer.Text}",
            { By: AnsweredBy.Page } => $"Answered in the web page: {answer.Text}",
            { By: AnsweredBy.Stopped } => "The run was stopped",
            _ => $"Nobody answered within {HtmlDetailsWriter.Count(MaxWaitSeconds ?? 0, "second")}{(DefaultAnswer is null ? "" : $", so it's {DefaultAnswer}")}"
        };
    }
}
