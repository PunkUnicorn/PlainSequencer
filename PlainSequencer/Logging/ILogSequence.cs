using PlainSequencer.SequenceItemActions;
using System;
using System.Threading.Tasks;

namespace PlainSequencer.Logging
{
    public interface ILogSequence
    {
        /// <summary>What has happened so far</summary>
        RunRecord Record { get; }

        /// <summary>Reads the record while steps could be changing it, by making them wait</summary>
        T Read<T>(Func<RunRecord, T> read);
        /// <summary>Finishes once the record has a later version than this, or straight away if it does already</summary>
        Task WaitForChangeAsync(int version);

        /// <summary>The whole run is over, including its fail hole</summary>
        /// <param name="error">What stopped it, rather than failing a step, or null</param>
        /// <param name="isStopped">Someone stopped it partway</param>
        void EndRun(bool isSuccess, string error, bool isStopped = false);

        void StartItem(ISequenceItemAction item);
        /// <summary>The run is stopping, and this step was partway through. It still needs to be finished</summary>
        void StopItem(ISequenceItemAction item);
        /// <summary>The fail hole is about to run for this step. It only runs for one at a time, so its steps are for this one until the next call</summary>
        void StartFailHole(ISequenceItemAction failedStep);
        /// <summary>Shows where the run has got to in the progress output. It isn't part of the diagram</summary>
        void Breadcrumb(string breadcrumb);
        void Progress(ISequenceItemAction sequenceItemCheck, string v, SequenceProgressLogLevel level);
        void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level);
        void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level);
        /// <summary>A step is about to run another recipe. A retry replaces the last one, and so does another go of one that is repeated, apart from the last few goes</summary>
        /// <returns>A go that isn't kept any more, or null</returns>
        SideRunRecord StartSideRun(ISequenceItemAction item, SideRunRecord sideRun);
        void EndSideRun(ISequenceItemAction item);
        /// <summary>Whether anything is going to show pictures. If not, there's no need to find them</summary>
        bool IsPictureKept { get; }
        /// <summary>A picture that a step made, such as a screenshot</summary>
        void Picture(ISequenceItemAction item, string name, ImageData image);
        /// <summary>A picture that a step should have, but that can't be shown</summary>
        void PictureProblem(ISequenceItemAction item, string name, string problem);
        /// <summary>A step with repeat_until is about to have another go. Only the last few goes are kept</summary>
        /// <param name="go">Starts at 1</param>
        void StartGo(ISequenceItemAction item, int go);
        void StartAttempt(ISequenceItemAction item);
        /// <param name="failMessage">Null if it succeeded</param>
        void FinishedAttempt(ISequenceItemAction item, DateTime started, string failMessage);
        /// <summary>An attempt failed, and there is another after this wait</summary>
        void WaitToRetry(ISequenceItemAction item, TimeSpan wait);
        /// <summary>A step is waiting for a person to answer its question, or has stopped</summary>
        void WaitForAnswer(ISequenceItemAction item, bool isWaiting);
        void Fail(ISequenceItemAction item, string message);
        void Fail(ISequenceItemAction item, Exception message);
        void FinishedItem(ISequenceItemAction sequenceItemAbstract);
        void SequenceComplete(bool isSuccess, object model);
        /// <param name="isExpandable">True to put notes and data in SequenceDiagram.org's expandable groups, which start collapsed</param>
        string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic, bool isExpandable = false);
    }
}