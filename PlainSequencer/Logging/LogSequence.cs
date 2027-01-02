using PlainSequencer.Graphs;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PlainSequencer.Logging
{
    /// <summary>Records the run, and shows its progress as it happens. Steps that run at the same time can share it</summary>
    public class LogSequence : ILogSequence
    {
        private readonly IConsoleOutputter outputter;
        private readonly bool isResultKept;
        private readonly bool isPictureKept;
        private readonly object recordLock = new object();
        private readonly Dictionary<ISequenceItemAction, StepRecord> steps = new Dictionary<ISequenceItemAction, StepRecord>();
        private StepRecord failHoleCause;
        private TaskCompletionSource change = NewChange();

        /// <param name="outputter">Where to show progress as it happens, or null to only record it</param>
        public LogSequence(IConsoleOutputter outputter = null, ICommandLineOptions options = null)
        {
            this.outputter = outputter;
            isPictureKept = !string.IsNullOrWhiteSpace(options?.Live) || !string.IsNullOrWhiteSpace(options?.HtmlFile) || (options?.GraphFiles?.Any(GraphDrawer.IsPage) ?? false);
            isResultKept = isPictureKept || (options?.GraphFiles?.Any() ?? false);
        }

        public RunRecord Record { get; } = new RunRecord();

        private static TaskCompletionSource NewChange() => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Lets anything watching know. Only call it with the lock</summary>
        /// <param name="step">What changed, or null if it's only the run</param>
        private void Changed(StepRecord step = null)
        {
            Record.Version++;
            if (step is not null)
                step.Version = Record.Version;

            change.SetResult();
            change = NewChange();
        }

        public T Read<T>(Func<RunRecord, T> read)
        {
            lock (recordLock)
                return read(Record);
        }

        public Task WaitForChangeAsync(int version)
        {
            lock (recordLock)
                return Record.Version > version ? Task.CompletedTask : change.Task;
        }

        public void EndRun(bool isSuccess, string error, bool isStopped = false)
        {
            lock (recordLock)
            {
                Record.IsSuccess = isSuccess;
                Record.Error = error;
                Record.IsStopped = isStopped;
                Record.Finished = DateTime.Now;
                Changed();
            }
        }

        public void Breadcrumb(string breadcrumb) => outputter?.ProgressLine(breadcrumb);

        public void StartItem(ISequenceItemAction item)
        {
            var place = (ISequenceItemActionHierarchy)item;

            // Can be slow for a lot of data, so don't hold up other steps
            var model = DataSnapshot.Of(item.Model);
            var stepTitles = (item as SequenceItemAbstract)?.Titles;

            lock (recordLock)
            {
                var parent = place.Parent is ISequenceItemAction parentItem ? steps.GetValueOrDefault(parentItem) : null;
                var isInFailHole = steps.Any() && !IsSameStart(place, (ISequenceItemActionHierarchy)steps.Keys.First());
                var step = new StepRecord
                {
                    Name = place.Name,
                    Icon = string.IsNullOrWhiteSpace(item.SequenceItem.display_icon) ? null : item.SequenceItem.display_icon.Trim(),
                    Title = stepTitles?.Title,
                    ModelTitle = stepTitles?.ModelTitle,
                    IsDisplayOff = item.SequenceItem.is_display_off,
                    IsSkipped = item is SequenceItemAbstract { IsSkipped: true },
                    Kind = StepType.Of(item.SequenceItem).Name,
                    IsFork = item.SequenceItem.fork is not null,
                    Parent = parent,
                    CausedBy = isInFailHole && parent is null ? failHoleCause : null,
                    PeerIndex = place.PeerIndex,
                    PeerCount = place.PeerCount,
                    IsInFailHole = isInFailHole,
                    Started = DateTime.Now,
                    Model = model
                };

                steps.Add(item, step);
                Record.AddStep(step);
                Changed(step);
            }
        }

        public void StartFailHole(ISequenceItemAction failedStep)
        {
            lock (recordLock)
                failHoleCause = steps.GetValueOrDefault(failedStep);
        }

        /// <summary>The fail hole has its own first step. Every item of a fan out shares theirs</summary>
        private static bool IsSameStart(ISequenceItemActionHierarchy a, ISequenceItemActionHierarchy b)
            => (a.GetParents().LastOrDefault() ?? a).SequenceItem == (b.GetParents().LastOrDefault() ?? b).SequenceItem;

        private void Change(ISequenceItemAction item, Action<StepRecord> change)
        {
            lock (recordLock)
            {
                change(steps[item]);
                Changed(steps[item]);
            }
        }

        public void Progress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            Change(item, step => step.Notes.Add(new NoteRecord(level, message, step.Go)));

            outputter?.VerboseLine(message);
        }

        public void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level) => Progress(item, message, level);

        public void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level) => Progress(item, message, level);

        public SideRunRecord StartSideRun(ISequenceItemAction item, SideRunRecord sideRun)
        {
            SideRunRecord dropped = null;
            Change(item, step =>
            {
                // Not when it's a retry of the same go
                if (sideRun.Go > step.SideRun?.Go)
                    step.EarlierGoes.Add(step.SideRun);

                if (step.EarlierGoes.Count > StepRecord.MostEarlierGoes)
                {
                    dropped = step.EarlierGoes[0];
                    step.EarlierGoes.RemoveAt(0);
                }

                step.SideRun = sideRun;
            });
            return dropped;
        }

        public void EndSideRun(ISequenceItemAction item)
            => Change(item, step => step.SideRun.IsFinished = true);

        public bool IsPictureKept => isPictureKept;

        public void Picture(ISequenceItemAction item, string name, ImageData image) => AddPicture(item, name, image, null);

        public void PictureProblem(ISequenceItemAction item, string name, string problem) => AddPicture(item, name, null, problem);

        private void AddPicture(ISequenceItemAction item, string name, ImageData image, string problem)
        {
            if (!isPictureKept)
                return;

            Change(item, step => step.Pictures.Add(new PictureRecord(name, image, problem, step.Go)));
        }

        public void StartGo(ISequenceItemAction item, int go)
        {
            Change(item, step =>
            {
                var firstKept = go - StepRecord.MostEarlierGoes;
                step.Go = go;
                step.Notes.RemoveAll(note => note.Go < firstKept);
                step.Pictures.RemoveAll(picture => picture.Go < firstKept);
                step.Notes.Add(new NoteRecord(SequenceProgressLogLevel.Diagnostic, $"Go {go}", go));
                step.Attempts.Clear();
            });

            outputter?.VerboseLine($"Go {go}");
        }

        public void StartAttempt(ISequenceItemAction item)
            => Change(item, step => step.RetryAt = null);

        public void WaitToRetry(ISequenceItemAction item, TimeSpan wait)
            => Change(item, step => step.RetryAt = DateTime.Now + wait);

        public void WaitForAnswer(ISequenceItemAction item, bool isWaiting)
            => Change(item, step => step.IsAsking = isWaiting);

        public void FinishedAttempt(ISequenceItemAction item, DateTime started, string failMessage)
            => Change(item, step => step.Attempts.Add(new AttemptRecord(started, DateTime.Now, failMessage)));

        public void Fail(ISequenceItemAction item, string message)
        {
            Change(item, step =>
            {
                step.IsFail = true;
                step.FailMessage = message;
            });

            outputter?.VerboseLine(message);
        }

        public void Fail(ISequenceItemAction item, Exception e) => Fail(item, e.Message);

        public void StopItem(ISequenceItemAction item)
            => Change(item, step => step.IsStopped = true);

        public void FinishedItem(ISequenceItemAction item)
        {
            var finished = DateTime.Now;
            var result = isResultKept ? item as ISequenceItemResult : null;
            // A step that only passes on what it was given, such as a save, would show the same image again
            var isImageKept = isPictureKept && !ReferenceEquals(result?.ActionResult, item.Model);
            var data = result is null ? null : DataSnapshot.TryOf(result.ActionResult, isImageKept, (item as SequenceItemAbstract)?.ResultBytes);
            var variables = result?.NewVariables.Select(variable => (variable.Key, Value: DataSnapshot.TryOf(variable.Value, isPictureKept))).ToArray();

            Change(item, step =>
            {
                step.Finished = finished;
                step.Result = data;
                foreach (var variable in variables ?? new (string, DataSnapshot)[0])
                    step.NewVariables[variable.Key] = variable.Value;
            });
        }

        public void SequenceComplete(bool isSuccess, object model)
        {
            var data = DataSnapshot.Of(model);
            lock (recordLock)
            {
                // The result comes from the furthest step reached, which isn't in the fail hole
                var furthest = Record.Steps
                    .Where(step => !step.IsInFailHole)
                    .OrderByDescending(CountParents)
                    .FirstOrDefault();

                if (furthest is not null)
                    Record.Result = new ResultRecord { Data = data, From = furthest, IsSuccess = isSuccess };

                Changed();
            }
        }

        private static int CountParents(StepRecord step)
        {
            var count = 0;
            for (var parent = step.Parent; parent is not null; parent = parent.Parent)
                count++;
            return count;
        }

        public string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic, bool isExpandable = false)
        {
            lock (recordLock)
                return SequenceDiagramWriter.Write(Record, title, level, isExpandable);
        }
    }
}
