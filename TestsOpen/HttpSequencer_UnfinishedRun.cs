using Autofac;
using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TestsShared;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// How a run is drawn before it ends, for watching it as it happens. An API looks at the run each time it gets a request, as that is always part way through a step
    /// </summary>
    public class HttpSequencer_UnfinishedRun : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");
        private readonly CommandLineOptions options = new CommandLineOptions();
        private RunRecord record;

        public HttpSequencer_UnfinishedRun() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private class WatchingApi : HttpMessageHandler, IHttpClientProvider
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

        private bool Run(string yaml, Func<string, Task<bool>> reply)
        {
            options.YamlFile = Path.Combine(folder, "script.yaml");
            File.WriteAllText(options.YamlFile, yaml);

            using var container = AutofacTestSession.ConfigureTestSession(options, new WatchingApi(reply));
            record = container.Resolve<ILogSequence>().Record;
            return Task.Run(() => container.Resolve<IApplication>().RunAsync(null)).GetAwaiter().GetResult();
        }

        private string Dot(bool isNumbered = true) => DotWriter.Write(record, new SecretHider(options), isNumbered);

        private string Page() => GraphPageWriter.Write(record, new SecretHider(options), Dot());

        private const string Request = @"
name: my run
sequence:
  - name: get
    http: { method: get, url: 'https://api.test/get' }
";

        [Fact]
        public void RunningStep_SaysSo_WithoutATimeThatWouldKeepChanging()
        {
            string dot = null, again = null, page = null, railway = null;
            Run(Request, async _ =>
            {
                (dot, page, railway) = (Dot(), Page(), HtmlWriter.Write(record, new SecretHider(options)));
                await Task.Delay(20);
                again = Dot();
                return true;
            }).Should().BeTrue();

            dot.Should().Contain(@"label=""my run\nRunning. 1 step so far""").And.Contain(@"step1 [label=""get\nhttp, running"", class=running").And.NotContain("result");
            again.Should().Be(dot);
            page.Should().Contain("Running. 1 step so far").And.Contain("<section id=\"about-step1\" class=\"running\"").And.Contain("http, running</p>");
            railway.Should().Contain("There is no result yet").And.NotContain("Failed");
        }

        [Fact]
        public void Retry_ShowsTheWait_ThenWhichTryItIs()
        {
            var firstFailed = new TaskCompletionSource();
            var waitSeen = new TaskCompletionSource();
            var requests = 0;
            string waiting = null, waitingPage = null, retrying = null;

            Run(@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{[""retries"", ""watches""]}}'
    fan_out_max_at_once: 2
    max_retries: 1
    retry_type: slow-backoff
    http: { method: get, url: 'https://api.test/{{model}}' }
", async path =>
            {
                if (path == "/retries")
                {
                    if (Interlocked.Increment(ref requests) == 1)
                    {
                        firstFailed.SetResult();
                        return false;
                    }
                    await waitSeen.Task;
                    retrying = Dot(isNumbered: false);
                    return true;
                }

                // The wait is a second, which is plenty of time to see it
                await firstFailed.Task;
                while (record.Steps.All(step => step.RetryAt is null) && Volatile.Read(ref requests) == 1)
                    await Task.Delay(5);
                (waiting, waitingPage) = (Dot(isNumbered: false), Page());
                waitSeen.SetResult();
                return true;
            }).Should().BeTrue();

            waiting.Should().Contain(@"step1 [label=""each\n1 of 2, http, waiting to retry, 1 try so far"", class=waiting").And.Contain("dashed");
            waiting.Should().Contain(@"step2 [label=""each\n2 of 2, http, running"", class=running");
            waitingPage.Should().Contain("class=\"waiting\"").And.Contain("waiting to retry, 1 try so far");
            retrying.Should().Contain(@"step1 [label=""each\n1 of 2, http, running, try 2"", class=running");
            record.Steps.Should().OnlyContain(step => step.RetryAt == null);
        }

        [Fact]
        public void Fails_AreCountedSoFar_AndNeverLookLikeASuccess()
        {
            string dot = null;
            Run(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tell someone
      http: { method: get, url: 'https://api.test/tell' }
sequence:
  - name: breaks
    check: { pass_template: 'false' }
", _ =>
            {
                dot = Dot();
                return Task.FromResult(true);
            }).Should().BeFalse();

            dot.Should().Contain("Running. 1 step so far, 1 failed").And.Contain("tell someone\\nhttp, running");
            dot.Split('\n').Single(line => line.Contains("[label=\"breaks")).Should().Contain("#c4122f").And.NotContain("running");
        }

        [Fact]
        public void Numbers_StayTheSame_AsStepsStartOutOfOrder()
        {
            var lastStarted = new TaskCompletionSource();
            var seen = new Dictionary<StepRecord, int>();
            string part = null;

            // The second item gets to its last step first, which then moves down the list when the first item's starts
            Run(@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{[1, 2]}}'
    fan_out_max_at_once: 2
    http: { method: get, url: 'https://api.test/each/{{model}}' }
    new_variables:
      - key: item
        value: '{{model}}'
  - name: last
    http: { method: get, url: 'https://api.test/last/{{item}}' }
", async path =>
            {
                if (path == "/each/1")
                    await lastStarted.Task;
                if (path == "/last/2")
                {
                    foreach (var step in record.Steps)
                        seen[step] = step.Number;
                    part = Dot();
                    lastStarted.SetResult();
                }
                return true;
            }).Should().BeTrue();

            seen.Should().HaveCount(3);
            seen.Should().OnlyContain(step => step.Key.Number == step.Value);
            record.Steps.Select(step => step.Number).Should().BeEquivalentTo(new[] { 1, 2, 3, 4 }).And.NotBeInAscendingOrder();

            part.Should().Contain("step3 [label=\"last");
            Dot().Should().Contain("step3 [label=\"last").And.Contain("step4 [label=\"last");
            // A file's ids are by place, so they're the same each time a script runs
            Dot(isNumbered: false).Split('\n').Select(line => line.Trim()).Where(line => line.Contains("[label=\"each") || line.Contains("[label=\"last"))
                .Select(line => line.Split(' ')[0]).Should().Equal("step1", "step2", "step3", "step4");
        }
    }
}
