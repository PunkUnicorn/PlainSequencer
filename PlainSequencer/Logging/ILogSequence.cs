using PlainSequencer.SequenceItemActions;
using System;

namespace PlainSequencer.Logging
{
    public interface ILogSequence
    {
        void StartItem(ISequenceItemAction item);
        /// <summary>Shows where the run has got to in the progress output. It isn't part of the diagram</summary>
        void Breadcrumb(string breadcrumb);
        void Progress(ISequenceItemAction sequenceItemCheck, string v, SequenceProgressLogLevel level);
        void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level);
        void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level);
        void Fail(ISequenceItemAction item, string message);
        void Fail(ISequenceItemAction item, Exception message);
        void FinishedItem(ISequenceItemAction sequenceItemAbstract);
        void SequenceComplete(bool isSuccess, object model);
        /// <param name="isExpandable">True to put notes and data in SequenceDiagram.org's expandable groups, which start collapsed</param>
        string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic, bool isExpandable = false);
    }
}