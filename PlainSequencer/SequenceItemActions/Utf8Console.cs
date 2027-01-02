using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// On Windows, each console has an encoding that programs such as cmd and PowerShell write in, and it's usually an old one that loses most alphabets.
    /// It can only be changed from inside that console. So another PlainSequencer is started in a hidden console of its own, to change it to utf-8 and then start the program there.
    /// Using cmd and chcp for that would be less code, but cmd changes some of what is in the arguments, such as % and ^
    /// </summary>
    internal static class Utf8Console
    {
        private const string Option = "--utf8-console-helper";

        // Passed like this because then the arguments never need quoting. The program itself doesn't get them
        private const string ProgramName = "PLAINSEQUENCER_HELPER_PROGRAM";
        private const string ArgumentsName = "PLAINSEQUENCER_HELPER_ARGUMENTS";
        private const string DirectoryName = "PLAINSEQUENCER_HELPER_DIRECTORY";
        private const string FailMarkName = "PLAINSEQUENCER_HELPER_FAIL_MARK";
        private const string PipeName = "PLAINSEQUENCER_HELPER_PIPE";

        private const uint Utf8CodePage = 65001;

        /// <summary>Changes this to start the helper, which starts what it was going to. Only for Windows</summary>
        /// <returns>What stderr starts with if the program couldn't be started, for <see cref="ThrowIfNotStarted"/></returns>
        public static string Wrap(ProcessStartInfo startInfo)
        {
            var failMark = $"{Guid.NewGuid():N} ";
            startInfo.Environment[ProgramName] = startInfo.FileName;
            startInfo.Environment[ArgumentsName] = startInfo.Arguments;
            startInfo.Environment[DirectoryName] = startInfo.WorkingDirectory;
            startInfo.Environment[FailMarkName] = failMark;

            // The helper stays in this folder, so that the program is looked for in the same places as it would be from here
            startInfo.WorkingDirectory = "";

            var assembly = typeof(Utf8Console).Assembly.Location;
            var isDotnet = Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

            // There is no assembly file if it was published as a single one
            startInfo.FileName = isDotnet || assembly.Length == 0 ? Environment.ProcessPath : Path.ChangeExtension(assembly, ".exe");
            startInfo.Arguments = isDotnet ? $"\"{assembly}\" {Option}" : Option;

            return failMark;
        }

        /// <summary>
        /// For the program's own process id, as the one that starts here is the helper. Make it before the helper starts, and only after <see cref="Wrap"/>.
        /// It can't come through stderr, as the program could be writing there at the same time
        /// </summary>
        public static NamedPipeServerStream MakePipe(ProcessStartInfo startInfo)
        {
            var name = $"PlainSequencer-{Guid.NewGuid():N}";
            startInfo.Environment[PipeName] = name;
            return new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }

        /// <returns>Null if the program couldn't be started. It waits for the helper to say, so it needs the token if the helper ends without doing that</returns>
        public static async Task<int?> ReadProcessIdAsync(NamedPipeServerStream pipe, CancellationToken cancelToken)
        {
            try
            {
                await pipe.WaitForConnectionAsync(cancelToken);
                using var reader = new StreamReader(pipe);
                return int.TryParse(await reader.ReadLineAsync(cancelToken), out var id) ? id : null;
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // It's only for show
                return null;
            }
        }

        /// <param name="id">Null if it couldn't be started</param>
        private static void SendProcessId(int? id)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", Environment.GetEnvironmentVariable(PipeName) ?? "none", PipeDirection.Out);
                pipe.Connect(1000);
                using var writer = new StreamWriter(pipe);
                writer.WriteLine(id);
            }
            catch (Exception)
            {
                // It's only for show, so the program runs anyway
            }
        }

        /// <summary>Gives the same exception as starting the program from here would have</summary>
        public static void ThrowIfNotStarted(string error, string failMark)
        {
            if (!error.StartsWith(failMark, StringComparison.Ordinal))
                return;

            var parts = error.Substring(failMark.Length).Split(' ', 2);
            throw new Win32Exception(int.Parse(parts[0]), parts[1]);
        }

        public static bool IsHelper(string[] args) => OperatingSystem.IsWindows() && args.Length == 1 && args[0] == Option;

        /// <summary>What the helper does. The program shares its console, stdin, stdout and stderr</summary>
        /// <returns>The program's exit code</returns>
        public static int RunHelper()
        {
            SetConsoleCP(Utf8CodePage);
            SetConsoleOutputCP(Utf8CodePage);

            var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable(ProgramName) ?? "", Environment.GetEnvironmentVariable(ArgumentsName) ?? "")
            {
                WorkingDirectory = Environment.GetEnvironmentVariable(DirectoryName) ?? ""
            };
            foreach (var name in new[] { ProgramName, ArgumentsName, DirectoryName, FailMarkName, PipeName })
                startInfo.Environment.Remove(name);

            try
            {
                using var process = Process.Start(startInfo);
                SendProcessId(process.Id);
                process.WaitForExit();
                return process.ExitCode;
            }
            catch (Exception e)
            {
                SendProcessId(null);
                var code = (e as Win32Exception)?.NativeErrorCode ?? 0;
                using var error = Console.OpenStandardError();
                error.Write(Encoding.UTF8.GetBytes($"{Environment.GetEnvironmentVariable(FailMarkName)}{code} {e.Message}"));
                return 1;
            }
        }

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleCP(uint codePage);

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleOutputCP(uint codePage);
    }
}
