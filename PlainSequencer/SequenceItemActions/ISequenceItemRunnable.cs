using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.ISequenceItemAction;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>A step or a fan out of one, along with everything after it</summary>
    public interface ISequenceItemRunnable
    {
        /// <param name="addToFailHoleAsync">What to do about each step that fails. Steps in the fail hole itself have a different one</param>
        Task<object> ActionAsync(AddToFailHoleAsync addToFailHoleAsync, CancellationToken cancelToken);

        /// <summary>True if this, or anything after it, failed</summary>
        bool IsFail { get; }
    }
}
