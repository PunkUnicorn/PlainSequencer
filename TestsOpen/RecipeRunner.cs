using Autofac;
using TestsShared;
using PlainSequencer;
using PlainSequencer.Asking;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Stuff;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TestsOpen
{
    /// <summary>Runs a whole recipe, as the program would</summary>
    internal static class RecipeRunner
    {
        public class Result
        {
            public bool IsSuccess;
            public string Output;
            public string Error;
            public string Progress;
            public string Notation;
        }

        public static Result Run(CommandLineOptions options, IHttpClientProvider httpClientProvider = null, JitBrowserStep jitBrowserStep = null, GraphDrawer graphDrawer = null, LivePage livePage = null, IKeyboard keyboard = null, TypingLine typingLine = null, RunStopper stopper = null)
        {
            using var container = AutofacTestSession.ConfigureTestSession(options, httpClientProvider, jitBrowserStep, graphDrawer, livePage, keyboard, typingLine, stopper);
            var app = container.Resolve<IApplication>();

            // Task.Run keeps this off xUnit's own few threads. Waiting on one while needing another makes tests that run together hold each other up
            var isSuccess = Task.Run(() => app.RunAsync(null)).GetAwaiter().GetResult();
            var output = container.Resolve<ConsoleOutputterTest>();
            return new Result
            {
                IsSuccess = isSuccess,
                Output = output.Output,
                Error = output.Error,
                Progress = output.Progress,
                Notation = container.Resolve<ILogSequence>().GetSequenceDiagramNotation("test")
            };
        }
    }

    /// <summary>
    /// Stands in for the internet. Each url gives its replies in turn, and repeats the last one. Any other url is a 404
    /// </summary>
    internal class CannedApis : HttpMessageHandler, IHttpClientProvider
    {
        private readonly Dictionary<string, Queue<string>> replies = new Dictionary<string, Queue<string>>();

        public CannedApis() => Client = new HttpClient(this);

        public HttpClient Client { get; }
        public CookieContainer CookieContainer { get; } = new CookieContainer();
        public List<string> Requests { get; } = new List<string>();

        public CannedApis Reply(string url, params string[] bodies)
        {
            replies[url] = new Queue<string>(bodies);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri.AbsoluteUri;
            string body;
            // Steps can ask at the same time
            lock (replies)
            {
                Requests.Add(url);

                if (!replies.TryGetValue(url, out var bodies))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });

                body = bodies.Count > 1 ? bodies.Dequeue() : bodies.Peek();
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    /// <summary>
    /// Stands in for an API, and lets a test do something while a step waits for its reply
    /// </summary>
    internal class WatchingApi : HttpMessageHandler, IHttpClientProvider
    {
        private readonly Func<string, Task<bool>> reply;

        /// <param name="reply">Gets the url's path, and returns whether the request succeeds</param>
        public WatchingApi(Func<string, Task<bool>> reply)
        {
            this.reply = reply;
            Client = new HttpClient(this);
        }

        public HttpClient Client { get; }
        public CookieContainer CookieContainer { get; } = new CookieContainer();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => new HttpResponseMessage(await reply(request.RequestUri.AbsolutePath) ? HttpStatusCode.OK : HttpStatusCode.InternalServerError) { Content = new StringContent("1") };
    }
}
