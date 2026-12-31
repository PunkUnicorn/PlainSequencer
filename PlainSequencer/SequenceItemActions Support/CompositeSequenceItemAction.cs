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

        /// <returns>Null if there is nothing to fan out, which is when the list is empty or its first item is null</returns>
        public static CompositeSequenceItemAction FanOutBuildFrom(ISequenceItemActionBuilder sequenceItemActionBuilder, IEnumerable<object> models)
        {
            if (models?.FirstOrDefault() is null)
                return null;

            return new CompositeSequenceItemAction(models
                .Select((model, index) => sequenceItemActionBuilder
                    .WithThisResponseModel(model)
                    .WithThisPeerIndex(index + 1)
                    .Build())
                .ToArray());
        }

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
