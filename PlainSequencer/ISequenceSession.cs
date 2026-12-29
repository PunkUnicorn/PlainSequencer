using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer
{
    public interface ISequenceSession
    {
        string RunId { get; }

        /// <summary>The script's working_directory with its template filled in, as a full path, or blank</summary>
        string WorkingDirectory { get; }

        ISequenceItemActionHierarchy Top { get; }
        int UniqueNo { get; }

        /// <summary>What <see cref="UniqueNo"/> will give next, without using it up</summary>
        int NextUniqueNo { get; }
        SequenceScript Script { get; }

        //Task AddToFailHoleAsync(SequenceItemAbstract sequenceItemAbstract, IDictionary<string, object> scribanModel, CancellationToken cancellationToken);
    }
}
