using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PlainSequencer.Asking;
using PlainSequencer.Graphs;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Live
{
    /// <summary>
    /// Serves the --live page while a recipe runs, and one for each run of another recipe. Apart from answering the questions of ask steps it can only be looked at, and trouble with it never changes how the run goes
    /// </summary>
    public class LivePage
    {
        /// <summary>The least time between updates, as each one can move the whole graph</summary>
        private readonly TimeSpan updateGap;

        /// <summary>The gap is at least this many times as long as the update took to make, as steps have to wait for that</summary>
        private const int GapForEachUpdate = 10;

        private readonly Action<string> openBrowser;
        private readonly TimeSpan maxWaitToOpen;
        private readonly TimeSpan maxWaitToFinish;

        /// <summary>For each viewer, whether it has the end of the run, or has gone</summary>
        private readonly ConcurrentDictionary<int, TaskCompletionSource> seen = new ConcurrentDictionary<int, TaskCompletionSource>();
        private readonly ConcurrentDictionary<HttpListenerContext, Task> replies = new ConcurrentDictionary<HttpListenerContext, Task>();
        private readonly TaskCompletionSource firstViewer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>The run on each page, by the end of its path. The main run's is blank. They're kept until the main run ends, so that a link to one still works just after it has finished, apart from the early goes of one that is repeated</summary>
        private readonly ConcurrentDictionary<string, WatchedRun> runs = new ConcurrentDictionary<string, WatchedRun>();
        private int lastViewer;
        private int lastSideRun;

        /// <summary>The end of the address that the page sends answers to</summary>
        private const string Answer = "/answer";

        private HttpListener listener;
        private LiveAddress address;
        private SecretHider secrets;
        private Questions questions;

        /// <summary>The most that the page can send, which is a lot for an answer</summary>
        private const int MostAnswerCharacters = 1_000_000;

        /// <param name="openBrowser">Opens the address in the user's browser. It throws if it can't</param>
        public LivePage(Action<string> openBrowser = null, TimeSpan? maxWaitToOpen = null, TimeSpan? maxWaitToFinish = null, TimeSpan? updateGap = null)
        {
            this.openBrowser = openBrowser ?? OpenBrowser;
            this.maxWaitToOpen = maxWaitToOpen ?? TimeSpan.FromSeconds(10);
            this.maxWaitToFinish = maxWaitToFinish ?? TimeSpan.FromSeconds(5);
            this.updateGap = updateGap ?? TimeSpan.FromMilliseconds(300);
        }

        /// <summary>Starts serving the page</summary>
        /// <returns>Why it can't, or null. Null too if there is no --live</returns>
        public string Start(ICommandLineOptions options, ILogSequence log, SecretHider secrets, Questions questions)
        {
            if (string.IsNullOrWhiteSpace(options.Live))
                return null;

            runs[""] = new WatchedRun(log);
            this.secrets = secrets;
            this.questions = questions;
            address = LiveAddress.Parse(options.Live);

            var starting = new HttpListener();
            starting.Prefixes.Add(address.Prefix);
            try
            {
                starting.Start();
            }
            catch (HttpListenerException e)
            {
                return $"--live can't use port {address.Uri.Port}, so something else may be using it. {e.Message}";
            }

            listener = starting;
            _ = Task.Run(ListenAsync);
            return null;
        }

        private class WatchedRun
        {
            public WatchedRun(ILogSequence log) => Log = log;

            public ILogSequence Log { get; }
            public TaskCompletionSource Ended { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        /// <summary>Gives a run of another recipe a page of its own, at an address inside the main one</summary>
        /// <returns>The page's path, for a link from the main page, or null if there is no --live</returns>
        public string AddSideRun(ILogSequence log)
        {
            if (listener is null)
                return null;

            var end = $"/side/{Interlocked.Increment(ref lastSideRun)}";
            runs[end] = new WatchedRun(log);
            return address.Path + end;
        }

        /// <param name="path">From <see cref="AddSideRun"/></param>
        public void EndSideRun(string path)
        {
            if (path is not null && runs.TryGetValue(path[address.Path.Length..], out var run))
                run.Ended.TrySetResult();
        }

        /// <summary>Takes away the page of a run that has ended, and that nothing links to any more. So a recipe that is repeated hundreds of times doesn't keep all of them</summary>
        /// <param name="path">From <see cref="AddSideRun"/>, or null</param>
        public void DropSideRun(string path)
        {
            if (path is not null)
                runs.TryRemove(path[address.Path.Length..], out _);
        }

        /// <summary>Opens the page, and waits for it, as a short run would be over before it was ready. With --live-no-open it only says where the page is</summary>
        /// <param name="isNeeded">Whether it's the only place to answer the recipe's questions, so that nobody finding it would be an error</param>
        public async Task OpenAsync(ICommandLineOptions options, IConsoleOutputter outputter, bool isNeeded = false)
        {
            if (listener is null)
                return;

            outputter.ProgressLine($"Watch the run at {address.Uri.AbsoluteUri}");
            if (options.IsLiveNoOpen)
                return;

            try
            {
                openBrowser(address.Uri.AbsoluteUri);
            }
            catch (Exception e)
            {
                if (isNeeded)
                    outputter.ErrorLine($"Couldn't open a browser: {e.Message}. This recipe has questions to answer, so open {address.Uri.AbsoluteUri}");
                else
                    outputter.ProgressLine($"Couldn't open a browser: {e.Message}");
                return;
            }

            await Task.WhenAny(firstViewer.Task, Task.Delay(maxWaitToOpen));
        }

        /// <summary>Waits for every page to have the end of the run, as they can't ask for anything after this</summary>
        public async Task FinishAsync()
        {
            if (listener is null)
                return;

            foreach (var run in runs.Values)
                run.Ended.TrySetResult();
            await Task.WhenAny(Task.WhenAll(replies.Values.ToArray()), Task.Delay(maxWaitToFinish));
            listener.Close();
        }

        private Task ListenAsync() => ListenAsync(() => listener.IsListening, listener.GetContextAsync, context =>
        {
            // Kept until it's done, as closing the listener cuts off any that aren't
            var reply = replies[context] = Task.Run(() => ReplyAsync(context));
            _ = reply.ContinueWith(_ => replies.TryRemove(context, out Task _), TaskScheduler.Default);
        });

        /// <summary>Keeps going after an error, until the listener is closed. On Windows, getting the next request can fail because of that one request, such as when a browser has gone away.
        /// The listener would still be open, so without this every later request would be taken but never answered</summary>
        public static async Task ListenAsync<T>(Func<bool> isListening, Func<Task<T>> next, Action<T> reply)
        {
            while (isListening())
            {
                T request;
                try
                {
                    request = await next();
                }
                catch (Exception)
                {
                    // In case it fails every time
                    if (isListening())
                        await Task.Delay(50);
                    continue;
                }
                reply(request);
            }
        }

        private async Task ReplyAsync(HttpListenerContext context)
        {
            try
            {
                var response = context.Response;
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["X-Content-Type-Options"] = "nosniff";
                response.Headers["X-Frame-Options"] = "DENY";
                response.Headers["Referrer-Policy"] = "no-referrer";

                var path = FindPath(context.Request);
                var (runPath, page) = SplitPath(path);
                if (path is null || !runs.TryGetValue(runPath, out var watched))
                    response.StatusCode = (int)HttpStatusCode.NotFound;
                else if (page == "")
                    await WriteAsync(response, "text/html; charset=utf-8", watched.Log.Read(run => GraphPageWriter.WriteLive(run, secrets, address.Path + runPath)));
                else if (page == "/answer")
                    response.StatusCode = (int)await TakeAnswerAsync(context.Request);
                else if (page == "/events")
                    await SendUpdatesAsync(response, watched);
                else if (page == "/seen" && int.TryParse(context.Request.QueryString["viewer"], out var viewer) && seen.TryGetValue(viewer, out var isSeen))
                {
                    isSeen.TrySetResult();
                    response.StatusCode = (int)HttpStatusCode.NoContent;
                }
                else
                    response.StatusCode = (int)HttpStatusCode.NotFound;

                response.Close();
            }
            catch (Exception)
            {
                // Usually the page was closed, and nothing about the page is worth troubling the run with
                context.Response.Abort();
            }
        }

        /// <summary>The part after the page's address, or null if the request isn't for it. A website that has pointed its own name at this computer gives that name as the host</summary>
        private string FindPath(HttpListenerRequest request)
        {
            var path = request.Url?.AbsolutePath ?? "";
            var isAllowed = request.HttpMethod == (path.EndsWith(Answer, StringComparison.Ordinal) ? "POST" : "GET") && IPAddress.IsLoopback(request.RemoteEndPoint.Address)
                && string.Equals(request.Headers["Host"], address.Host, StringComparison.OrdinalIgnoreCase)
                && path.StartsWith(address.Path, StringComparison.Ordinal);

            return isAllowed ? path[address.Path.Length..].TrimEnd('/') : null;
        }

        /// <summary>An answer changes the run, so it has to come from the page. Any website can send something here, but only from its own origin, and it can't see a question's id</summary>
        private async Task<HttpStatusCode> TakeAnswerAsync(HttpListenerRequest request)
        {
            if (!string.Equals(request.Headers["Origin"], $"http://{address.Host}", StringComparison.OrdinalIgnoreCase)
                || !(request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) ?? false))
                return HttpStatusCode.Forbidden;

            var buffer = new char[MostAnswerCharacters + 1];
            using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
            var length = await reader.ReadBlockAsync(buffer);
            if (length > MostAnswerCharacters)
                return HttpStatusCode.RequestEntityTooLarge;

            (string Question, int? Choice, string Text) answer;
            try
            {
                var sent = JObject.Parse(new string(buffer, 0, length));
                answer = ((string)sent["question"], (int?)sent["choice"], (string)sent["text"]);
            }
            catch (Exception e) when (e is JsonException or ArgumentException or FormatException or OverflowException or InvalidCastException)
            {
                return HttpStatusCode.BadRequest;
            }

            return questions.AnswerInPage(answer.Question, answer.Choice, answer.Text) switch
            {
                AnswerOutcome.Taken => HttpStatusCode.NoContent,
                AnswerOutcome.TooLate => HttpStatusCode.Conflict,
                AnswerOutcome.NoSuchQuestion => HttpStatusCode.NotFound,
                _ => HttpStatusCode.BadRequest
            };
        }

        /// <summary>Which run's page it is for, and what is wanted from it</summary>
        private static (string Run, string Page) SplitPath(string path)
        {
            var end = new[] { "/events", "/seen", Answer }.FirstOrDefault(end => path?.EndsWith(end, StringComparison.Ordinal) ?? false) ?? "";
            return (path?[..^end.Length], end);
        }

        private static async Task WriteAsync(HttpListenerResponse response, string contentType, string text)
        {
            response.ContentType = contentType;
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>Everything so far, then what changes, until the run ends. Each step's details go too, as the page can't ask for them once this has closed</summary>
        private async Task SendUpdatesAsync(HttpListenerResponse response, WatchedRun watched)
        {
            var viewer = Interlocked.Increment(ref lastViewer);
            seen[viewer] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            response.SendChunked = true;
            for (int version = -1, questionVersion = -1; ;)
            {
                var making = Stopwatch.StartNew();
                var update = watched.Log.Read(run => GraphPageWriter.WriteUpdate(run, secrets, version));
                // After the run, so that the update with its end has every answer
                var asked = questions.ChangesSince(questionVersion);
                var cards = watched.Log.Read(run => GraphPageWriter.WriteQuestions(run, secrets, asked.Changed));
                var took = making.Elapsed;
                (version, questionVersion) = (update.Version, asked.Version);

                await WriteAsync(response, "text/event-stream; charset=utf-8", $"data: {JsonConvert.SerializeObject(new { viewer, update.Heading, update.Dot, update.Details, Questions = cards, update.IsFinished })}\n\n");
                await response.OutputStream.FlushAsync();
                firstViewer.TrySetResult();

                if (update.IsFinished)
                {
                    await Task.WhenAny(seen[viewer].Task, Task.Delay(maxWaitToFinish));
                    return;
                }

                // The end is sent straight away, as after a slow update the gap can be longer than FinishAsync waits
                await Task.WhenAny(watched.Ended.Task, Task.Delay(took * GapForEachUpdate > updateGap ? took * GapForEachUpdate : updateGap));
                await Task.WhenAny(watched.Log.WaitForChangeAsync(version), questions.WaitForChangeAsync(questionVersion));
            }
        }

        private static void OpenBrowser(string url)
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
                return;
            }

            var opener = GraphDrawer.FindInPath(OperatingSystem.IsMacOS() ? "open" : "xdg-open")
                ?? throw new InvalidOperationException("there is no xdg-open");

            // Whatever a browser writes shouldn't get into this program's output
            Process.Start(new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", "exec \"$0\" \"$1\" >/dev/null 2>&1", opener, url } })?.Dispose();
        }
    }
}
