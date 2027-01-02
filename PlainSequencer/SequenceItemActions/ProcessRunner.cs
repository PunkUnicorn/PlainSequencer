using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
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
        /// <param name="started">Gets its process id, once it has started</param>
        /// <param name="cancelToken">Ends the program, and everything that it started</param>
        public static async Task<Result> ExecuteAsync(ProcessStartInfo startInfo, string input, string directory, bool isUtf8Console = false, Action<int> started = null, CancellationToken cancelToken = default)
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

            using var pipe = failMark is null ? null : Utf8Console.MakePipe(startInfo);

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (sender, e) => { if (e.Data != null) outputLines.Add(e.Data); };
            process.ErrorDataReceived += (sender, e) => { if (e.Data != null) errorOutputLines.Add(e.Data); };

            process.Start();
            using var job = WindowsJob.TryMake(process);
            using var showing = new CancellationTokenSource();
            var shown = ShowIdAsync();

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await GiveInputAndWaitAsync(process, input).WaitAsync(cancelToken);

                // In a terminal, Ctrl+C can end the program just before it's known about here
                if (process.ExitCode == EndedByCtrlC && !OperatingSystem.IsWindows())
                    await Task.Delay(200, cancelToken);
            }
            catch (OperationCanceledException)
            {
                await StopAsync(process);
                throw;
            }

            job?.LetGo();

            // The helper sent it before this, so it's only to read it
            showing.CancelAfter(TimeSpan.FromSeconds(1));
            await shown;
            process.CancelOutputRead();
            process.CancelErrorRead();

            var error = string.Join(Environment.NewLine, errorOutputLines);
            if (failMark is not null)
                Utf8Console.ThrowIfNotStarted(error, failMark);

            return new Result(process.ExitCode, string.Join(Environment.NewLine, outputLines), error);

            async Task ShowIdAsync()
            {
                if ((pipe is null ? process.Id : await Utf8Console.ReadProcessIdAsync(pipe, showing.Token)) is int id)
                    started?.Invoke(id);
            }
        }

        private const int EndedByCtrlC = 130;

        private static async Task GiveInputAndWaitAsync(Process process, string input)
        {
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
        }

        private static async Task StopAsync(Process process)
        {
            try
            {
                // In a terminal, Ctrl+C goes to the program as well, which may have something to tidy up. On Windows it's in a console of its own, so has no idea
                if (!OperatingSystem.IsWindows())
                    await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(1)));

                process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // It has already finished
            }
        }
    }
}
