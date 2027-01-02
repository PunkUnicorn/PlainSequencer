using PlainSequencer.SequenceItemActions;
using System;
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
            var results = new object[Steps.Count];
            var lastStarted = -1;
            var isStopped = false;

            // Takes the next item as soon as it has finished with one, until there are none left
            async Task RunItemsAsync()
            {
                try
                {
                    for (var i = Interlocked.Increment(ref lastStarted); i < Steps.Count && !Volatile.Read(ref isStopped); i = Interlocked.Increment(ref lastStarted))
                        results[i] = await Steps[i].ActionAsync(addToFailHoleAsync, cancelToken);
                }
                catch (Exception)
                {
                    // A step's fail doesn't throw, so this stops the whole run, once any items that have started are finished
                    Volatile.Write(ref isStopped, true);
                    throw;
                }
            }

            var atOnce = Math.Min(Steps.FirstOrDefault()?.SequenceItem.fan_out_max_at_once ?? 1, Steps.Count);

            // Task.Run because some steps, such as a transform, never wait for anything, so would otherwise finish before the next could start
            if (atOnce > 1)
                await Task.WhenAll(Enumerable.Range(0, atOnce).Select(_ => Task.Run(RunItemsAsync)));
            else
                await RunItemsAsync();

            // In the list's order, whichever finished first. An item that failed part way has no result, only whatever it had got to
            return results
                .Where((_, i) => !((SequenceItemAbstract)Steps[i]).IsStoppedByFail)
                .ToArray();
        }
    }
}
