using PlainSequencer.Stuff.Interfaces;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace PlainSequencer.Stuff
{
    /// <summary>
    /// Listens for Ctrl+C, and for the window or the computer closing. The first stops the run, which then ends in the usual way. Another, or one with no run to stop, ends the program at once as if this wasn't here
    /// </summary>
    internal sealed class StopSignals : IDisposable
    {
        private static readonly PosixSignal[] signals = { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGTERM, PosixSignal.SIGHUP };

        private readonly RunStopper stopper;
        private readonly IConsoleOutputter outputter;
        private readonly ManualResetEventSlim ended = new ManualResetEventSlim();
        private readonly PosixSignalRegistration[] registrations;

        public StopSignals(RunStopper stopper, IConsoleOutputter outputter)
        {
            this.stopper = stopper;
            this.outputter = outputter;
            registrations = signals.Select(signal => PosixSignalRegistration.Create(signal, Handle)).ToArray();
        }

        private void Handle(PosixSignalContext context)
        {
            if (!stopper.TryStop())
                return;

            context.Cancel = true;
            if (context.Signal == PosixSignal.SIGINT)
                outputter.ProgressLine("Stopping. Press Ctrl+C again to quit at once");

            // On Windows these are the window, or the computer, closing. It ends the program as soon as this returns, or after about 5 seconds
            if (OperatingSystem.IsWindows() && context.Signal is (PosixSignal.SIGHUP or PosixSignal.SIGTERM))
                ended.Wait();
        }

        /// <summary>Once the program has nothing left to do</summary>
        public void Dispose()
        {
            ended.Set();
            foreach (var registration in registrations)
                registration.Dispose();
        }
    }
}
