using System;
using System.Threading;

namespace PlainSequencer.Stuff
{
    /// <summary>
    /// Stops a run partway, such as for Ctrl+C. Side runs share the main run's, so they stop with it.
    /// Nothing has failed, so there is no fail hole, and the pictures are still written with what happened so far
    /// </summary>
    public class RunStopper
    {
        private readonly CancellationTokenSource source = new CancellationTokenSource();
        private readonly object stopLock = new object();
        private bool isRunning;

        /// <summary>For anything that a step waits for</summary>
        public CancellationToken Token => source.Token;

        public bool IsStopped => source.IsCancellationRequested;

        /// <summary>The first step is about to run, so there are no mistakes in the recipe</summary>
        public event Action Started;

        internal void Start()
        {
            Started?.Invoke();
            lock (stopLock)
                isRunning = true;
        }

        /// <summary>The last step has finished, so there is nothing left to stop</summary>
        internal void Finish()
        {
            lock (stopLock)
                isRunning = false;
        }

        /// <returns>False if there is nothing to stop, or it's already stopping. Whoever asked probably wants the whole program to end then</returns>
        public bool TryStop()
        {
            lock (stopLock)
            {
                if (!isRunning || IsStopped)
                    return false;

                // Not by waiting, as that would run what the steps do next on this thread
                _ = source.CancelAsync();
                return true;
            }
        }
    }
}
