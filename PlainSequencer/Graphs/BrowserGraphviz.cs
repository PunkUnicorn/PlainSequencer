using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Graphs
{
    /// <summary>
    /// Draws with an installed Edge or Chrome, which runs the small copy of Graphviz in wasm-graphviz. It uses the browser's DevTools protocol, so it doesn't need Playwright
    /// </summary>
    public class BrowserGraphviz : IGraphviz
    {
        /// <summary>It normally takes a second or two, but a small computer can be much slower</summary>
        private static readonly TimeSpan maxWait = TimeSpan.FromSeconds(60);

        private readonly string program;

        public BrowserGraphviz(string program) => this.program = program;

        /// <summary>Null if there isn't one</summary>
        public static BrowserGraphviz Find() => FindProgram() is string program ? new BrowserGraphviz(program) : null;

        /// <summary>The path of an installed Edge or Chrome, or null if there isn't one</summary>
        public static string FindProgram()
        {
            if (OperatingSystem.IsMacOS())
                return new[] { "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge" }.FirstOrDefault(File.Exists);

            if (!OperatingSystem.IsWindows())
                return GraphDrawer.FindInPath("google-chrome", "google-chrome-stable", "microsoft-edge", "microsoft-edge-stable", "chromium", "chromium-browser");

            // On Windows they aren't in the path
            var folders = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData }.Select(Environment.GetFolderPath);
            return new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" }
                .SelectMany(name => folders.Select(folder => Path.Combine(folder, name)))
                .FirstOrDefault(File.Exists);
        }

        public async Task<IReadOnlyDictionary<string, byte[]>> DrawAsync(string dot, IReadOnlyCollection<string> formats)
        {
            // Always a new profile. One that was just used can still be closing, which makes the next browser hang
            var folder = GraphDrawer.MakeTempFolder();
            using var timeout = new CancellationTokenSource(maxWait);
            using var process = StartBrowser(folder);
            try
            {
                using var devTools = new DevTools();
                await devTools.ConnectAsync(await FindAddressAsync(process, folder, timeout.Token), timeout.Token);
                return await DrawAsync(devTools, dot, formats);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"{program} took longer than {maxWait.TotalSeconds} seconds to draw the graph");
            }
            finally
            {
                await StopAsync(process, folder);
            }
        }

        private Process StartBrowser(string folder)
        {
            var startInfo = new ProcessStartInfo(program)
            {
                CreateNoWindow = true,
                // Browsers write about all sorts of things, which aren't this run's errors
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "--headless=new", "--remote-debugging-port=0", $"--user-data-dir={folder}", "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-gpu", "about:blank" })
                startInfo.ArgumentList.Add(argument);

            var process = Process.Start(startInfo);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }

        /// <summary>The browser chooses its own port, and writes it to a file when it is ready</summary>
        private async Task<Uri> FindAddressAsync(Process process, string folder, CancellationToken cancellationToken)
        {
            var filename = Path.Combine(folder, "DevToolsActivePort");
            while (true)
            {
                if (TryRead(filename) is [var port, var path, ..] && path.Length > 0)
                    return new Uri($"ws://127.0.0.1:{port}{path}");

                if (process.HasExited && process.ExitCode != 0)
                    throw new InvalidOperationException($"{program} stopped with exit code {process.ExitCode} before it could draw the graph");

                await Task.Delay(20, cancellationToken);
            }
        }

        private static string[] TryRead(string filename)
        {
            try
            {
                return File.Exists(filename) ? File.ReadAllLines(filename) : Array.Empty<string>();
            }
            catch (IOException)
            {
                // It is still being written
                return Array.Empty<string>();
            }
        }

        private static async Task<IReadOnlyDictionary<string, byte[]>> DrawAsync(DevTools devTools, string dot, IReadOnlyCollection<string> formats)
        {
            var target = await devTools.SendAsync("Target.createTarget", new { url = "about:blank" });
            var session = (string)(await devTools.SendAsync("Target.attachToTarget", new { targetId = target["targetId"], flatten = true }))["sessionId"];

            var evaluated = await devTools.SendAsync("Runtime.evaluate", new { awaitPromise = true, returnByValue = true, expression = $@"(async () => {{
                const source = new Blob([{JsonConvert.ToString(ReadGraphviz())}], {{ type: 'text/javascript' }});
                const {{ Graphviz }} = await import(URL.createObjectURL(source));
                const svg = (await Graphviz.load()).dot({JsonConvert.ToString(dot)});
                document.body.style.margin = 0;
                document.body.innerHTML = svg.slice(svg.indexOf('<svg'));
                const size = document.querySelector('svg').getBoundingClientRect();
                return {{ svg, width: Math.ceil(size.width), height: Math.ceil(size.height) }};
            }})()" }, session);

            if (evaluated["exceptionDetails"] is JObject error)
                throw new InvalidOperationException($"Graphviz failed: {error.SelectToken("exception.description") ?? error["text"]}");

            var graph = evaluated["result"]["value"];
            var images = new Dictionary<string, byte[]>();
            if (formats.Contains("svg"))
                images["svg"] = new UTF8Encoding(false).GetBytes((string)graph["svg"]);

            if (formats.Contains("png"))
            {
                // A browser can't make a picture bigger than this, and cuts off the rest
                const double mostPixels = 16_000;
                double width = (double)graph["width"], height = (double)graph["height"];
                var scale = Math.Min(1, mostPixels / Math.Max(width, height));

                var picture = await devTools.SendAsync("Page.captureScreenshot", new { captureBeyondViewport = true, clip = new { x = 0, y = 0, width, height, scale } }, session);
                images["png"] = Convert.FromBase64String((string)picture["data"]);
            }

            return images;
        }

        private static string ReadGraphviz()
        {
            using var stream = typeof(BrowserGraphviz).Assembly.GetManifestResourceStream("PlainSequencer.Graphs.wasm-graphviz.index.js");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private static async Task StopAsync(Process process, string folder)
        {
            // It is only ever this one, as it has its own profile
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);

            // Its files can stay locked for a moment. If they still are, it's only a temporary folder
            for (var tries = 0; tries < 20; tries++)
            {
                try
                {
                    Directory.Delete(folder, true);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(100);
                }
            }
        }

        /// <summary>Sends commands to the browser one at a time, and waits for each reply</summary>
        private class DevTools : IDisposable
        {
            private readonly ClientWebSocket socket = new ClientWebSocket();
            private CancellationToken cancellationToken;
            private int lastId;

            public Task ConnectAsync(Uri address, CancellationToken cancellationToken)
            {
                this.cancellationToken = cancellationToken;
                socket.Options.Proxy = null;
                return socket.ConnectAsync(address, cancellationToken);
            }

            public async Task<JToken> SendAsync(string method, object parameters, string sessionId = null)
            {
                var id = ++lastId;
                var command = new JObject { ["id"] = id, ["method"] = method, ["params"] = JObject.FromObject(parameters) };
                if (sessionId is not null)
                    command["sessionId"] = sessionId;

                await socket.SendAsync(Encoding.UTF8.GetBytes(command.ToString(Formatting.None)), WebSocketMessageType.Text, true, cancellationToken);

                while (true)
                {
                    // Events come through here too, and aren't needed
                    var reply = JObject.Parse(await ReceiveAsync());
                    if ((int?)reply["id"] != id)
                        continue;

                    return reply["error"] is JObject error
                        ? throw new InvalidOperationException($"The browser couldn't do {method}: {error["message"]}")
                        : reply["result"];
                }
            }

            private async Task<string> ReceiveAsync()
            {
                using var message = new MemoryStream();
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    var part = await socket.ReceiveAsync(buffer, cancellationToken);
                    if (part.MessageType == WebSocketMessageType.Close)
                        throw new InvalidOperationException("The browser closed before it had drawn the graph");

                    message.Write(buffer, 0, part.Count);
                    if (part.EndOfMessage)
                        return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                }
            }

            public void Dispose() => socket.Dispose();
        }
    }
}
