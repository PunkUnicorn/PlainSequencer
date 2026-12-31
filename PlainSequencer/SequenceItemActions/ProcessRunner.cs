using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>Runs another program, giving it text through stdin</summary>
    internal static class ProcessRunner
    {
        public record Result(int ExitCode, string Output, string Error);

        /// <param name="startInfo">The program and its arguments</param>
        /// <param name="workingDirectory">Where to run it, which is made if it doesn't exist, or blank to run it where PlainSequencer is running</param>
        public static Result Execute(ProcessStartInfo startInfo, string input, string workingDirectory)
        {
            var outputLines = new List<string>();
            var errorOutputLines = new List<string>();

            startInfo.CreateNoWindow = true;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardInput = true;
            startInfo.RedirectStandardError = true;

            // Otherwise these use the console's code page, which on Windows loses most alphabets
            startInfo.StandardInputEncoding = new UTF8Encoding(false);
            startInfo.StandardOutputEncoding = Encoding.UTF8;
            startInfo.StandardErrorEncoding = Encoding.UTF8;

            if (!string.IsNullOrEmpty(workingDirectory))
            {
                Directory.CreateDirectory(workingDirectory);
                startInfo.WorkingDirectory = workingDirectory;

                // A process isn't looked for in its own working directory, so do that here. Otherwise it is found as usual, such as from the path
                var inWorkingDirectory = Path.Combine(workingDirectory, startInfo.FileName);
                if (File.Exists(inWorkingDirectory))
                    startInfo.FileName = inWorkingDirectory;
            }

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (sender, e) => { if (e.Data != null) outputLines.Add(e.Data); };
            process.ErrorDataReceived += (sender, e) => { if (e.Data != null) errorOutputLines.Add(e.Data); };

            process.Start();

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                using (var standardInput = process.StandardInput)
                    standardInput.Write(input);
            }
            catch (IOException)
            {
                // The program finished without reading all of its stdin, which it is free to do
            }

            process.WaitForExit();
            process.CancelOutputRead();
            process.CancelErrorRead();

            return new Result(process.ExitCode, string.Join(Environment.NewLine, outputLines), string.Join(Environment.NewLine, errorOutputLines));
        }
    }
}
