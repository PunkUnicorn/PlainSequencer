using System;

namespace PlainSequencer.SequenceItemActions
{
    public interface ISequenceItemActionRun
    {
        int ActionExecuteCount { get; }

        DateTime Started { get; }

        DateTime Finished { get; }

        Exception Exception { get; }
    }
}
