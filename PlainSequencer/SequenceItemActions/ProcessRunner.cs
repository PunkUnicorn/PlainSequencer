using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>Runs another program, giving it text through stdin</summary>
    internal static class ProcessRunner
    {
        public record Result(int ExitCode, string Output, string Error);

        /// <param name="startInfo">The program and its arguments</param>
        /// <param name="directory">Where to run it, which is made if it doesn't exist</param>
        /// <param name="isUtf8Console">True for programs that use their console's encoding, which on Windows isn't utf-8 otherwise. It takes a little longer</param>
        public static async Task<Result> ExecuteAsync(ProcessStartInfo startInfo, string input, string directory, bool isUtf8Console = false)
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

            Directory.CreateDirectory(directory);
            startInfo.WorkingDirectory = directory;

            // A process isn't looked for in the folder it will run in, so do that here. Otherwise it is found as usual, such as from the path
            var inDirectory = Path.Combine(directory, startInfo.FileName);
            if (File.Exists(inDirectory))
                startInfo.FileName = inDirectory;

            var failMark = isUtf8Console && OperatingSystem.IsWindows() ? Utf8Console.Wrap(startInfo) : null;

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (sender, e) => { if (e.Data != null) outputLines.Add(e.Data); };
            process.ErrorDataReceived += (sender, e) => { if (e.Data != null) errorOutputLines.Add(e.Data); };

            process.Start();

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await using var standardInput = process.StandardInput;
                await standardInput.WriteAsync(input);
            }
            catch (IOException)
            {
                // The program finished without reading all of its stdin, which it is free to do
            }

            // This also waits for the last of its output
            await process.WaitForExitAsync();
            process.CancelOutputRead();
            process.CancelErrorRead();

            var error = string.Join(Environment.NewLine, errorOutputLines);
            if (failMark is not null)
                Utf8Console.ThrowIfNotStarted(error, failMark);

            return new Result(process.ExitCode, string.Join(Environment.NewLine, outputLines), error);
        }
    }
}
