using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;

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
        int UniqueNo { get; }

        /// <summary>What <see cref="UniqueNo"/> will give next, without using it up</summary>
        int NextUniqueNo { get; }
        SequenceScript Script { get; }
    }
}
