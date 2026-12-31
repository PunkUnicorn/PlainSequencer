using PlainSequencer.Graphs;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>Records the run, and shows its progress as it happens</summary>
    public class LogSequence : ILogSequence
    {
        private readonly IConsoleOutputter outputter;
        private readonly bool isResultKept;
        private readonly bool isPictureKept;
        private readonly Dictionary<ISequenceItemAction, StepRecord> steps = new Dictionary<ISequenceItemAction, StepRecord>();

        /// <param name="outputter">Where to show progress as it happens, or null to only record it</param>
        public LogSequence(IConsoleOutputter outputter = null, ICommandLineOptions options = null)
        {
            this.outputter = outputter;
            isPictureKept = !string.IsNullOrWhiteSpace(options?.HtmlFile) || (options?.GraphFiles?.Any(GraphDrawer.IsPage) ?? false);
            isResultKept = isPictureKept || (options?.GraphFiles?.Any() ?? false);
        }

        public RunRecord Record { get; } = new RunRecord();

        public void Breadcrumb(string breadcrumb) => outputter?.ProgressLine(breadcrumb);

        public void StartItem(ISequenceItemAction item)
        {
            var place = (ISequenceItemActionHierarchy)item;

            var step = new StepRecord
            {
                Name = place.Name,
                Kind = StepType.Of(item.SequenceItem).Name,
                Parent = place.Parent is ISequenceItemAction parent ? steps.GetValueOrDefault(parent) : null,
                PeerIndex = place.PeerIndex,
                PeerCount = place.PeerCount,
                IsInFailHole = steps.Any() && !IsSameStart(place, (ISequenceItemActionHierarchy)steps.Keys.First()),
                Started = DateTime.Now,
                Model = DataSnapshot.Of(item.Model)
            };

            steps.Add(item, step);
            Record.Steps.Add(step);
        }

        /// <summary>The fail hole has its own first step. Every item of a fan out shares theirs</summary>
        private static bool IsSameStart(ISequenceItemActionHierarchy a, ISequenceItemActionHierarchy b)
            => (a.GetParents().LastOrDefault() ?? a).SequenceItem == (b.GetParents().LastOrDefault() ?? b).SequenceItem;

        public void Progress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            steps[item].Notes.Add(new NoteRecord(level, message));

            outputter?.VerboseLine(message);
        }

        public void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level) => Progress(item, message, level);

        public void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level) => Progress(item, message, level);

        public void Picture(ISequenceItemAction item, string name, byte[] png)
        {
            if (isPictureKept)
                steps[item].Pictures.Add(new PictureRecord(name, png));
        }

        public void FinishedAttempt(ISequenceItemAction item, DateTime started, string failMessage)
            => steps[item].Attempts.Add(new AttemptRecord(started, DateTime.Now, failMessage));

        public void Fail(ISequenceItemAction item, string message)
        {
            steps[item].IsFail = true;
            steps[item].FailMessage = message;

            outputter?.VerboseLine(message);
        }

        public void Fail(ISequenceItemAction item, Exception e) => Fail(item, e.Message);

        public void FinishedItem(ISequenceItemAction item)
        {
            var step = steps[item];
            step.Finished = DateTime.Now;

            if (!isResultKept || item is not ISequenceItemResult result)
                return;

            step.Result = DataSnapshot.TryOf(result.ActionResult);
            foreach (var variable in result.NewVariables)
                step.NewVariables[variable.Key] = DataSnapshot.TryOf(variable.Value);
        }

        public void SequenceComplete(bool isSuccess, object model)
        {
            // The result comes from the furthest step reached, which isn't in the fail hole
            var furthest = steps
                .Where(step => !step.Value.IsInFailHole)
                .OrderByDescending(step => ((ISequenceItemActionHierarchy)step.Key).GetParents().Length)
                .Select(step => step.Value)
                .FirstOrDefault();

            if (furthest is not null)
                Record.Result = new ResultRecord { Data = DataSnapshot.Of(model), From = furthest, IsSuccess = isSuccess };
        }

        public string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic, bool isExpandable = false)
            => SequenceDiagramWriter.Write(Record, title, level, isExpandable);
    }
}
