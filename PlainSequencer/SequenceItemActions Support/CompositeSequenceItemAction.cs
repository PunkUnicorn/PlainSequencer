using PlainSequencer.SequenceItemActions;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.ISequenceItemAction;

namespace PlainSequencer.SequenceItemSupport
{
    /// <summary>
    /// A fan out: the same step once for each item of a list. It isn't a step itself, so it isn't in the run's tree
    /// </summary>
    public class CompositeSequenceItemAction : ISequenceItemRunnable
    {
        private CompositeSequenceItemAction(IReadOnlyList<ISequenceItemAction> steps) => Steps = steps;

        public IReadOnlyList<ISequenceItemAction> Steps { get; }

        public bool IsFail => Steps.Any(step => step.IsFail);

        /// <param name="models">An empty list is fine. It has no steps, and its result is an empty list too</param>
        public static CompositeSequenceItemAction FanOutBuildFrom(ISequenceItemActionBuilder sequenceItemActionBuilder, IReadOnlyCollection<object> models)
            => new CompositeSequenceItemAction(models
                .Select((model, index) => sequenceItemActionBuilder
                    .WithThisResponseModel(model)
                    .WithThisPeerIndex(index + 1, models.Count)
                    .Build())
                .ToArray());

        public async Task<object> ActionAsync(AddToFailHoleAsync addToFailHoleAsync, CancellationToken cancelToken)
        {
            var results = new List<object>();
            foreach (var step in Steps)
            {
                var result = await step.ActionAsync(addToFailHoleAsync, cancelToken);
                if (((ISequenceItemResult)step).IsItemSuccess || step.SequenceItem.is_continue_on_failure)
                    results.Add(result);
            }

            return results.ToArray();
        }
    }
}
