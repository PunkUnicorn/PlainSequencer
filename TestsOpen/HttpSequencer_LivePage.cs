using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer;
using PlainSequencer.Browser;
using PlainSequencer.Live;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// --live and --live-no-open. These run whole recipes, with a viewer that only reads the updates. HttpSequencer_BrowserLivePage.cs has the ones with a real browser
    /// </summary>
    public class HttpSequencer_LivePage : LivePageTest
    {
        private static readonly HttpClient client = new HttpClient();

        /// <summary>Reads updates as the page does, until the last one, or until it has enough. Then it says so, as the page does when it is closed</summary>
        private static async Task<List<JObject>> WatchAsync(string address, int most = int.MaxValue, TaskCompletionSource started = null)
        {
            var updates = new List<JObject>();
            using var reader = new StreamReader(await client.GetStreamAsync($"{address}/events"));
            while (updates.Count < most && !(updates.Any() && (bool)updates.Last()["IsFinished"]) && await reader.ReadLineAsync() is string line)
            {
                if (line.StartsWith("data: "))
                    updates.Add(JObject.Parse(line[6..]));
                if (updates.Any())
                    started?.TrySetResult();
            }

            try
            {
                await client.GetAsync($"{address}/seen?viewer={updates.Last()["viewer"]}");
            }
            catch (HttpRequestException)
            {
                // The program can end before it replies
            }
            return updates;
        }

        [Theory]
        [InlineData("http://localhost:8080/my-run", "http://localhost:8080/my-run", "/my-run")]
        [InlineData(" http://localhost:8080 ", "http://localhost:8080/", "")]
        [InlineData("http://LOCALHOST/a/b/", "http://localhost/a/b/", "/a/b")]
        public void WholeAddress_IsUsedAsItIs(string live, string expected, string path)
        {
            LiveAddress.Parse(live).Uri.AbsoluteUri.Should().Be(expected);
            LiveAddress.Parse(live).Path.Should().Be(path);
        }

        [Fact]
        public void Port_GetsADifferentAddressEachTime()
        {
            LiveAddress.Parse("8080").Uri.AbsoluteUri.Should().MatchRegex("^http://localhost:8080/[0-9a-f]{16}$");
            LiveAddress.Parse("8080").Path.Should().NotBe(LiveAddress.Parse("8080").Path);
        }

        [Theory]
        [InlineData("http://example.com:8080/", false, false, "only for this computer")]
        [InlineData("http://0.0.0.0:8080/", false, false, "only for this computer")]
        [InlineData("https://localhost:8080/", false, false, "http://localhost")]
        [InlineData("http://localhost:8080/?a=1", false, false, "--live can't use")]
        [InlineData("localhost:8080", false, false, "--live can't use")]
        [InlineData("0", false, false, "--live can't use")]
        [InlineData("70000", false, false, "--live can't use")]
        [InlineData("", true, false, "--live-no-open needs --live too")]
        [InlineData("8080", true, true, "no way to find the page")]
        public void OptionsThatCantWork_AreAnError_BeforeAnythingRuns(string live, bool isNoOpen, bool isQuiet, string expected)
        {
            var result = Run(live: live, isNoOpen: isNoOpen, isQuiet: isQuiet);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain(expected);
            result.Progress.Should().BeNullOrEmpty();
        }

        [Fact]
        public void PortInUse_IsAnError_BeforeAnythingRuns()
        {
            using var other = new HttpListener();
            other.Prefixes.Add(LiveAddress.Parse(address).Prefix);
            other.Start();

            var result = Run();

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("--live can't use port");
            result.Progress.Should().BeNullOrEmpty();
        }

        [Fact]
        public async Task Browser_IsOpened_AndSeesTheWholeRun_FromBeforeItsFirstStep()
        {
            Task<List<JObject>> watching = null;
            string opened = null;

            var result = Run(url =>
            {
                opened = url;
                watching = Task.Run(() => WatchAsync(url));
            }, maxWait: TimeSpan.FromMinutes(1));

            result.IsSuccess.Should().BeTrue(result.Error);
            opened.Should().Be(address);

            var updates = await watching;
            ((string)updates.First()["Heading"]).Should().Contain("my run").And.Contain("Running. 0 steps so far");
            updates.Count(update => (bool)update["IsFinished"]).Should().Be(1);
            ((string)updates.Last()["Heading"]).Should().Contain("Succeeded in");
            updates.SelectMany(update => ((JObject)update["Details"]).Properties()).Select(detail => detail.Name).Distinct().Should().BeEquivalentTo("step1", "step2", "result");
            string.Concat(updates).Should().Contain("(hidden) and more").And.NotContain("s3cretvalue");
        }

        [Fact]
        public async Task NoOpen_ShowsTheAddress_AndALateViewerCatchesUp_ThenGetsOnlyChanges()
        {
            Task<List<JObject>> watching = null;
            var result = Run(_ => throw new Exception("it shouldn't be opened"), async () =>
            {
                // It has the first update once one of its own has been read
                watching = Task.Run(() => WatchAsync(address));
                await WatchAsync(address, most: 1);
                await Task.Delay(500);
            }, isNoOpen: true, isQuiet: true);

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Progress.Should().StartWith($"Watch the run at {address}").And.NotContain("Couldn't open");

            var updates = await watching;
            static IEnumerable<string> Details(JObject update) => ((JObject)update["Details"]).Properties().Select(detail => detail.Name);
            Details(updates.First()).Should().Equal("step1", "step2");
            ((string)updates.First()["Dot"]).Should().Contain("second\\nhttp, running");
            updates.Skip(1).SelectMany(Details).Should().NotContain("step1").And.Contain("result");
        }

        [Fact]
        public void BrowserThatCantOpen_OrNeverComes_DoesntStopTheRun()
        {
            var failed = Run();
            failed.IsSuccess.Should().BeTrue(failed.Error);
            failed.Progress.Should().Contain(address).And.Contain("Couldn't open a browser: no browser in this test");

            Run(_ => { }, maxWait: TimeSpan.FromMilliseconds(50)).IsSuccess.Should().BeTrue();
        }

        /// <summary>A slow update is followed by a long gap, which used to leave the page saying that it had lost touch with the run</summary>
        [Fact]
        public async Task EndOfTheRun_IsSent_WithoutWaitingForTheGapAfterAnUpdate()
        {
            Task<List<JObject>> watching = null;
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, Many(2));

            RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Live = address },
                livePage: new LivePage(url => watching = Task.Run(() => WatchAsync(url)), TimeSpan.FromMinutes(1), updateGap: TimeSpan.FromMinutes(10))).IsSuccess.Should().BeTrue();

            ((string)(await watching).Last()["Heading"]).Should().Contain("Succeeded in");
        }

        [Fact]
        public void ClosingThePage_DoesntChangeTheRun()
        {
            var result = Run(duringSecond: () => WatchAsync(address, most: 1), isNoOpen: true);

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Error.Should().BeEmpty();
        }

        [Fact]
        public void OtherRequests_AreRefused()
        {
            var statuses = new Dictionary<string, HttpStatusCode>();
            string policy = null;
            Run(duringSecond: async () =>
            {
                async Task Ask(string what, HttpMethod method, string url, string host = null)
                {
                    using var request = new HttpRequestMessage(method, url);
                    request.Headers.Host = host;
                    using var response = await client.SendAsync(request);
                    statuses[what] = response.StatusCode;
                    if (what == "page")
                        policy = await response.Content.ReadAsStringAsync();
                }

                var site = new Uri(address).GetLeftPart(UriPartial.Authority);
                await Ask("page", HttpMethod.Get, address);
                await Ask("no path", HttpMethod.Get, $"{site}/");
                await Ask("longer path", HttpMethod.Get, $"{address}2");
                await Ask("events elsewhere", HttpMethod.Get, $"{site}/events");
                await Ask("post", HttpMethod.Post, address);
                // As when a website points its own name at this computer
                await Ask("another host", HttpMethod.Get, address, "evil.test");
            }, isNoOpen: true).IsSuccess.Should().BeTrue();

            statuses["page"].Should().Be(HttpStatusCode.OK);
            policy.Should().Contain("default-src 'none'").And.Contain("connect-src 'self'").And.NotContain("s3cretvalue");
            statuses.Where(status => status.Key != "page").Should().HaveCount(5).And.OnlyContain(status => (int)status.Value >= 400);
        }

        private const string WithSide = @"
name: main run
sequence:
  - name: start
    transform: { new_model_template: '1' }
  - name: aside
    fork:
      file: side.yaml
      args: [ { key: password, value: 'made-up-secret' } ]
  - name: last
    transform: { new_model_template: '{{model}}' }
";

        private static IEnumerable<string> Details(JObject update) => ((JObject)update["Details"]).Properties().Select(step => (string)step.Value);

        /// <summary>The api is asked from inside the other recipe</summary>
        private const string Side = @"
name: side run
sequence:
  - name: ask
    http: { method: get, url: 'https://api.test/second?{{args.password}}' }
  - name: after
    transform: { new_model_template: '{{model}}' }
";

        [Fact]
        public async Task AnotherRecipe_HasItsOwnPage_ThenAFrameInTheMainOne()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), Side);
            Task<List<JObject>> main = null, side = null;
            string link = null, page = null, late = null;

            Run(_ => main = WatchAsync(address), async () =>
            {
                var step = Details((await WatchAsync(address, 1)).Single()).Single(html => html.Contains("<h2 tabindex=\"-1\">aside</h2>"));
                step.Should().Contain("<p class=\"when\">fork, side.yaml, running</p>").And.NotContain("<iframe");
                link = Regex.Match(step, "<a href=\"([^\"]*)\" target=\"_blank\" rel=\"noopener\">Watch side.yaml as it runs</a>").Groups[1].Value;

                var url = new Uri(new Uri(address), link).AbsoluteUri;
                page = await client.GetStringAsync(url);
                late = (await client.GetAsync($"{address}/side/99")).StatusCode.ToString();
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                side = WatchAsync(url, started: started);
                await started.Task;
            }, yaml: WithSide).Error.Should().BeEmpty();

            link.Should().Be("/my-run/side/1");
            page.Should().Contain("data-live=\"/my-run/side/1\"").And.Contain("<title>side run</title>");
            late.Should().Be("NotFound");

            var end = (await side).Last();
            ((bool)end["IsFinished"]).Should().BeTrue();
            ((string)end["Heading"]).Should().Contain("Succeeded").And.Contain("after 2 steps");

            var framed = (await main).SelectMany(Details).Last(html => html.Contains("aside</h2>"));
            framed.Should().Contain("<iframe").And.NotContain("as it runs</a>");
            (await main).Concat(await side).Should().OnlyContain(update => !update.ToString().Contains("made-up-secret"));
        }

        [Fact]
        public async Task RepeatedRecipe_LinksToTheGoItsOn_AndDropsThePagesOfEarlyOnes()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), Side);
            Task<List<JObject>> main = null;
            var go = 0;
            string details = null;
            HttpStatusCode first = 0, third = 0;

            Run(_ => main = WatchAsync(address), async () =>
            {
                if (++go != 5)
                    return;

                details = Details((await WatchAsync(address, 1)).Single()).Single(html => html.Contains("<h2 tabindex=\"-1\">aside</h2>"));
                first = (await client.GetAsync($"{address}/side/1")).StatusCode;
                third = (await client.GetAsync($"{address}/side/3")).StatusCode;
            }, yaml: "sequence:\n  - name: aside\n    repeat_until: '{{repeat_no == 5}}'\n    recipe: { file: side.yaml }\n").Error.Should().BeEmpty();

            details.Should().Contain("<p class=\"when\">recipe, side.yaml, go 5, running</p>").And.Contain("href=\"/my-run/side/5\"").And.NotContain("<iframe");
            first.Should().Be(HttpStatusCode.NotFound);
            third.Should().Be(HttpStatusCode.OK);

            var end = (await main).SelectMany(Details).Last(html => html.Contains("aside</h2>"));
            Regex.Matches(end, "<iframe").Should().HaveCount(3);
        }

        [Fact]
        public void AnotherRecipe_WithoutLive_HasNoLink()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), Side);
            new LivePage().AddSideRun(new PlainSequencer.Logging.LogSequence()).Should().BeNull();
            Run(live: "", yaml: WithSide).IsSuccess.Should().BeTrue();
        }

        [Fact]
        public void WholeRunStopping_IsTheLastUpdate()
        {
            Task<List<JObject>> watching = null;
            Action run = () => Run(url => watching = Task.Run(() => WatchAsync(url)), maxWait: TimeSpan.FromMinutes(1),
                yaml: "fail_hole:\n  stderr_template: '{{nope.nope}}'\nsequence:\n  - name: fails\n    check: { pass_template: 'false' }\n");

            run.Should().Throw<InvalidOperationException>();
            ((string)watching.GetAwaiter().GetResult().Last()["Heading"]).Should().Contain("What stopped it").And.Contain("nope.nope");
        }

        [Fact]
        public async Task OtherPages_CanBeWrittenInTheSameRun()
        {
            var (html, graph) = (Path.Combine(folder, "run.html"), Path.Combine(folder, "graph.html"));
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, Many(2));
            Task<List<JObject>> watching = null;

            RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Live = address, HtmlFile = html, GraphFiles = new[] { graph } },
                livePage: new LivePage(url => watching = Task.Run(() => WatchAsync(url)), TimeSpan.FromMinutes(1))).IsSuccess.Should().BeTrue();

            ((string)(await watching).Last()["Heading"]).Should().Contain("Succeeded in");
            File.ReadAllText(html).Should().Contain("Succeeded in");
            File.ReadAllText(graph).Should().Contain("Succeeded in").And.Contain("about-step4").And.NotContain("connect-src '").And.NotContain("data-live=");
        }

        /// <summary>Runs the real program, with one step that waits for an API of its own until something has happened</summary>
        private async Task<(int ExitCode, string StdOut, string StdErr)> RunProgramAsync(string options, string lastStep, Func<Task> duringRequest, string path = null)
        {
            using var api = new HttpListener();
            var apiUrl = $"http://localhost:{FreePort.Find()}/";
            api.Prefixes.Add(apiUrl);
            api.Start();

            var recipe = Path.Combine(folder, "real.yaml");
            File.WriteAllText(recipe, $"sequence:\n  - name: waits\n    http: {{ method: get, url: '{apiUrl}' }}\n{lastStep}");
            var start = new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{recipe}\" {options}")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            if (path is not null)
                start.Environment["PATH"] = path + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");

            using var process = Process.Start(start);
            var (stdOut, stdErr) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            var ended = process.WaitForExitAsync();

            var request = api.GetContextAsync();
            await Task.WhenAny(request, ended);
            request.IsCompleted.Should().BeTrue(ended.IsCompleted ? await stdErr : "");
            await duringRequest();
            var response = (await request).Response;
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("7"));
            response.Close();

            await ended;
            return (process.ExitCode, (await stdOut).Replace("\r", "").Trim(), await stdErr);
        }

        [Theory]
        [InlineData("  - name: last\n    transform: { new_model_template: '{{model + 1}}' }\n", 0, "8", "Succeeded in")]
        [InlineData("  - name: last\n    check: { pass_template: 'false' }\n", 1, "", "Failed")]
        public async Task RealProgram_KeepsItsOutputAndExitCode_AndThePageGetsTheEnd(string lastStep, int exitCode, string stdOut, string heading)
        {
            Task<List<JObject>> watching = null;
            var result = await RunProgramAsync($"--live {address} --live-no-open --quiet", lastStep, async () =>
            {
                watching = Task.Run(() => WatchAsync(address));
                // So that the other has most likely started too
                await WatchAsync(address, most: 1);
                await Task.Delay(500);
            });

            result.ExitCode.Should().Be(exitCode, result.StdErr);
            result.StdOut.Should().Be(stdOut);
            ((string)(await watching).Last()["Heading"]).Should().Contain(heading);
        }

        private class LinuxFactAttribute : FactAttribute
        {
            public LinuxFactAttribute()
            {
                if (!OperatingSystem.IsLinux())
                    Skip = "Only Linux has xdg-open";
            }
        }

        /// <summary>With a stand-in for xdg-open, which opens the real browser. Windows has nothing like it to stand in for</summary>
        [LinuxFact]
        public async Task RealProgram_OpensTheBrowser_WithoutItsOutput()
        {
            var opened = Path.Combine(folder, "opened");
            var program = Path.Combine(folder, "xdg-open");
            File.WriteAllText(program, $"#!/bin/sh\necho noise\necho noise >&2\necho \"$1\" > '{opened}.part'\nmv '{opened}.part' '{opened}'\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            // The program waits for its page, so this has to open it before the step can start
            var viewing = Task.Run(async () =>
            {
                while (!File.Exists(opened))
                    await Task.Delay(20);
                return await WatchAsync(File.ReadAllText(opened).Trim());
            });
            var result = await RunProgramAsync($"--live {address} --quiet", "", () => Task.CompletedTask, folder);

            result.Should().Be((0, "7", ""));
            File.ReadAllText(opened).Trim().Should().Be(address);
            ((string)(await viewing).First()["Heading"]).Should().Contain("Running. 0 steps so far");
        }

        [Fact]
        public async Task BigRun_SendsManyChangesTogether_WithoutLosingAny()
        {
            Task<List<JObject>> watching = null;
            Run(url => watching = Task.Run(() => WatchAsync(url)), maxWait: TimeSpan.FromMinutes(1), yaml: Many(300)).IsSuccess.Should().BeTrue();

            var updates = await watching;
            updates.Count.Should().BeLessThan(300, "each of the 600 steps changes several times");
            var latest = new Dictionary<string, string>();
            foreach (var detail in updates.SelectMany(update => ((JObject)update["Details"]).Properties()))
                latest[detail.Name] = (string)detail.Value;
            latest.Should().HaveCount(601, "it has the result too");
            latest.Values.Should().NotContain(html => html.Contains("running"));
        }

        /// <summary>Windows gives an error for a request whose browser has gone away. It used to end the listening, so every page after that waited forever</summary>
        [Fact]
        public async Task RequestThatFails_DoesntStopTheNextOnes()
        {
            var requests = new Queue<Func<int>>(new Func<int>[] { () => 1, () => throw new HttpListenerException(64), () => throw new InvalidDataException("odd"), () => 2 });
            var replied = new List<int>();

            await LivePage.ListenAsync(() => requests.Any(), async () =>
            {
                await Task.Yield();
                return requests.Dequeue()();
            }, replied.Add);

            replied.Should().Equal(1, 2);
        }
    }
}
