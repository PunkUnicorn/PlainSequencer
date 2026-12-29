using PlainSequencer.SequenceItemActions;
using System;

namespace PlainSequencer.Logging
{
    public interface ILogSequence
    {
        void StartItem(ISequenceItemAction item);
        void Progress(ISequenceItemAction sequenceItemCheck, string v, SequenceProgressLogLevel level);
        void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level);
        void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level);
        void Fail(ISequenceItemAction item, string message);
        void Fail(ISequenceItemAction item, Exception message);
        void FinishedItem(ISequenceItemAction sequenceItemAbstract);
        void SequenceComplete(bool isSuccess, object model);
        /// <param name="isExpandable">True to put notes and data in SequenceDiagram.org's expandable groups, with the data collapsed</param>
        string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic, bool isExpandable = false);
    }
}