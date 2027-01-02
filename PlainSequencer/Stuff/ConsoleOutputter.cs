using PlainSequencer.Asking;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.IO;

namespace PlainSequencer.Stuff
{
    public class ConsoleOutputter : IConsoleOutputter, IDisposable
    {
        private readonly bool isQuiet;
        private readonly bool isVerbose;
        private readonly TextWriter progressFile;
        private readonly TypingLine typingLine;

        public ConsoleOutputter(ICommandLineOptions options = null, TypingLine typingLine = null)
        {
            this.typingLine = typingLine ?? new TypingLine();
            isQuiet = options?.IsQuiet ?? false;
            isVerbose = options?.IsVerbose ?? false;

            // Checking a recipe has no progress, so it shouldn't replace the file from the last run
            if (!string.IsNullOrWhiteSpace(options?.ProgressFile) && !options.IsCheckRecipe)
                // Synchronized so that steps can write at the same time, which Console already allows
                progressFile = TextWriter.Synchronized(new StreamWriter(options.ProgressFile) { AutoFlush = true });
        }

        public void ProgressLine(string message)
        {
            if (progressFile is not null)
                progressFile.WriteLine(message);
            else if (!isQuiet)
                typingLine.WriteAround(() => Console.WriteLine(message));
        }

        public void VerboseLine(string message)
        {
            if (isVerbose)
                ProgressLine(message);
        }

        public void Dispose() => progressFile?.Dispose();

        public void WriteLine(string message)
        {
            typingLine.WriteAround(() => Console.WriteLine(message));
        }

        public void ErrorLine(string message)
        {
            typingLine.WriteAround(() => Console.Error.WriteLine(message));
        }
    }
}