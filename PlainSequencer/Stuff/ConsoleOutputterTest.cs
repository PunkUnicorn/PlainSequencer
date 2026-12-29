using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Text;

namespace PlainSequencer.Stuff
{
    public class ConsoleOutputterTest : IConsoleOutputter
    {
        private readonly bool isVerbose;
        private StringBuilder output = new StringBuilder();
        private StringBuilder error = new StringBuilder();
        private StringBuilder progress = new StringBuilder();

        public ConsoleOutputterTest(ICommandLineOptions options = null) => isVerbose = options?.IsVerbose ?? false;

        public string Output => output.ToString();

        public string Error => error.ToString();

        public string Progress => progress.ToString();

        public void WriteLine(string message)
        {
            output.AppendLine(message);
        }

        public void ErrorLine(string message)
        {
            error.AppendLine(message);
        }

        public void ProgressLine(string message)
        {
            progress.AppendLine(message);
        }

        public void VerboseLine(string message)
        {
            if (isVerbose)
                ProgressLine(message);
        }
    }
}