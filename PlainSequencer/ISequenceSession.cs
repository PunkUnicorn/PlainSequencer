using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;

namespace PlainSequencer
{
    public interface ISequenceSession
    {
        string RunId { get; }

        /// <summary>The recipe's working_directory with its template filled in, as a full path, or blank. A side run without one has the main run's</summary>
        string WorkingDirectory { get; }

        /// <summary>Where commands run, as a full path. The recipe's command_directory with its template filled in, or else the <see cref="StartDirectory"/>. A side run without one has the main run's</summary>
        string CommandDirectory { get; }

        /// <summary>The folder PlainSequencer was started in</summary>
        string StartDirectory { get; }

        /// <summary>The recipe's first step, or null if that is a fan out</summary>
        ISequenceItemActionHierarchy Top { get; }

        /// <summary>A number that nothing else in this run has. Each step takes one, and so does each fan out</summary>
        int TakeUniqueNo();

        /// <summary>For a side run, where the step that runs it is. Otherwise null</summary>
        PlaceInRun SideRunOf { get; }

        /// <summary>Every file that a step saves goes through this</summary>
        SavedFiles SavedFiles { get; }

        SequenceRecipe Recipe { get; }
    }
}
