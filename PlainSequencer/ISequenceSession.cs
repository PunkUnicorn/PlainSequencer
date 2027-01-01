using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.Stuff;

namespace PlainSequencer
{
    public interface ISequenceSession
    {
        string RunId { get; }

        /// <summary>The script's working_directory with its template filled in, as a full path, or blank</summary>
        string WorkingDirectory { get; }

        /// <summary>Where commands run, as a full path. The script's command_directory with its template filled in, or else the <see cref="StartDirectory"/></summary>
        string CommandDirectory { get; }

        /// <summary>The folder PlainSequencer was started in</summary>
        string StartDirectory { get; }

        /// <summary>The script's first step, or null if that is a fan out</summary>
        ISequenceItemActionHierarchy Top { get; }

        /// <summary>A number that nothing else in this run has. Each step takes one</summary>
        int TakeUniqueNo();

        /// <summary>What <see cref="TakeUniqueNo"/> will probably give next, without using it up. Another step can take it first</summary>
        int NextUniqueNo { get; }

        /// <summary>Every file that a step saves goes through this</summary>
        SavedFiles SavedFiles { get; }

        SequenceScript Script { get; }
    }
}
