using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Text;

namespace PlainSequencer.Stuff
{
    /// <summary>Keeps everything for a test to read. Steps can write at the same time, the same as with the real one</summary>
    public class ConsoleOutputterTest : IConsoleOutputter
    {
        private readonly bool isVerbose;
        private readonly StringBuilder output = new StringBuilder();
        private readonly StringBuilder error = new StringBuilder();
        private readonly StringBuilder progress = new StringBuilder();

        public ConsoleOutputterTest(ICommandLineOptions options = null) => isVerbose = options?.IsVerbose ?? false;

        public string Output => output.ToString();

        public string Error => error.ToString();

        public string Progress => progress.ToString();

        public void WriteLine(string message)
        {
            lock (output)
                output.AppendLine(message);
        }

        public void ErrorLine(string message)
        {
            lock (error)
                error.AppendLine(message);
        }

        public void ProgressLine(string message)
        {
            lock (progress)
                progress.AppendLine(message);
        }

        public void VerboseLine(string message)
        {
            if (isVerbose)
                ProgressLine(message);
        }
    }
}