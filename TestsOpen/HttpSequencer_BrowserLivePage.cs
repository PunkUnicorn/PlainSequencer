using FluentAssertions;
using PlainSequencer.Browser;
using PlainSequencer.Options;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The --live page in a real browser, so these need Edge on Windows, or Chrome on Linux
    /// </summary>
    [Collection(OneAtATime.Name)]
    public class HttpSequencer_BrowserLivePage : LivePageTest
    {
        /// <summary>Looks at the page with the browser step, in a run of its own</summary>
        private string Look(string name, string actions, string url = null)
        {
            var filename = Path.Combine(folder, $"{name}.yaml");
            File.WriteAllText(filename, $"sequence:\n  - name: look\n    browser:\n      url: '{url ?? address}'\n      max_wait_seconds: 60\n      actions:\n{actions}");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename }, jitBrowserStep: new JitBrowserStep(HttpSequencer_Browser.BuiltFolder));
            result.IsSuccess.Should().BeTrue(result.Error);
            return result.Output;
        }

        [Fact]
        public async Task RedrawsAsTheRunGoesOn_AndKeepsTheEnd()
        {
            Task<string> staying = null;
            string during = null;

            // One page looks part way through. The other chooses a step, and stays until the end
            Run(_ => staying = Task.Run(() => Look("stay", @"
        - click: 'g.node:has-text(""first"")'
        - read: { selector: '#live:has-text(""The run has ended"")', name: ended }
        - read: { selector: 'g.node:has-text(""Result"")', name: last }
        - read_all: { selector: 'g.node', name: nodes }
        - read: { selector: '#about section:visible', name: chosen }
")), async () => during = await Task.Run(() => Look("during", @"
        - read: { selector: 'g.node.running', name: running }
        - read: { selector: '#heading', name: heading }
")), maxWait: TimeSpan.FromMinutes(1)).IsSuccess.Should().BeTrue();

            during.Should().Contain("http, running").And.Contain("Running. 2 steps so far");
            (await staying).Should().ContainAll("The run has ended", "Result", "first", "second", "(hidden) and more").And.NotContain("running");
        }

        [Fact]
        public void Questions_AreAnsweredInThePage()
        {
            File.WriteAllText(Path.Combine(folder, "shop.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"120\"><rect width=\"300\" height=\"120\" fill=\"teal\"/></svg>");
            Task<string> answering = null;

            var result = Run(_ => answering = Task.Run(() => Look("answer", $@"
        - read: {{ selector: '#questions .asked', name: question }}
        - read: {{ selector: 'g.node.waiting', name: node }}
        - screenshot: '{folder}/choices.png'
        - click: '#questions button:has-text(""No"")'
        - read: {{ selector: '#questions div.question', name: answered }}
        - fill: {{ selector: '#questions input', text: 'the <logo>' }}
        - screenshot: '{folder}/text.png'
        - press: {{ selector: '#questions input', key: Enter }}
        - read: {{ selector: '#live:has-text(""The run has ended"")', name: ended }}
        - read: {{ selector: 'g.node:has-text(""Result"")', name: last }}
")), maxWait: TimeSpan.FromMinutes(1), yaml: $@"
name: shop check
working_directory: '{folder}'
sequence:
  - name: look at the shop
    ask: {{ question: 'Does this page look right?', choices: [Yes, No], picture: shop.svg }}
  - name: say why
    ask: {{ question: 'You said {{{{model}}}}. What is wrong?' }}
");

            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be("\"the <logo>\"");
            answering.GetAwaiter().GetResult().Should().ContainAll("Does this page look right?", "ask, waiting for an answer", "Answered in the web page: No", "The run has ended", "the <logo>");
        }

        /// <summary>The api is asked from inside the other recipe</summary>
        private void WriteSide() => File.WriteAllText(Path.Combine(folder, "side.yaml"), @"
name: side run
sequence:
  - name: ask
    http: { method: get, url: 'https://api.test/second' }
  - name: after
    transform: { new_model_template: '{{model}}' }
");

        private const string WithSide = @"
name: main run
sequence:
  - name: start
    transform: { new_model_template: '1' }
  - name: aside
    fork: { file: side.yaml }
  - name: last
    transform: { new_model_template: '{{model}}' }
";

        /// <summary>A browser step can't see into the tab that the link opens. So the browser goes through here, which shows what that tab asks for</summary>
        private class Passage : IDisposable
        {
            private readonly HttpListener listener = new HttpListener();
            private readonly HttpClient client = new HttpClient();
            private readonly Uri to;
            private readonly ConcurrentDictionary<string, TaskCompletionSource> asked = new ConcurrentDictionary<string, TaskCompletionSource>();

            public string Address { get; }

            public Passage(string address)
            {
                to = new Uri(address);
                var from = $"http://localhost:{FreePort.Find()}";
                Address = from + to.AbsolutePath;
                listener.Prefixes.Add($"{from}/");
                listener.Start();
                _ = Task.Run(ServeAsync);
            }

            /// <summary>Ends once something has asked for this path</summary>
            public Task AskedFor(string path) => For(path).Task;

            private TaskCompletionSource For(string path) => asked.GetOrAdd(path, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

            public void Dispose()
            {
                listener.Close();
                client.Dispose();
            }

            private async Task ServeAsync()
            {
                try
                {
                    while (true)
                    {
                        var context = await listener.GetContextAsync();
                        _ = Task.Run(() => PassOnAsync(context));
                    }
                }
                catch (Exception) when (!listener.IsListening) { }
            }

            private async Task PassOnAsync(HttpListenerContext context)
            {
                try
                {
                    using var reply = await client.GetAsync(new Uri(to, context.Request.RawUrl), HttpCompletionOption.ResponseHeadersRead);
                    context.Response.StatusCode = (int)reply.StatusCode;
                    context.Response.ContentType = reply.Content.Headers.ContentType?.ToString();
                    context.Response.SendChunked = true;
                    For(context.Request.Url.AbsolutePath).TrySetResult();

                    // Updates have to go on as they come
                    using var body = await reply.Content.ReadAsStreamAsync();
                    var buffer = new byte[65536];
                    for (int size; (size = await body.ReadAsync(buffer)) > 0;)
                    {
                        await context.Response.OutputStream.WriteAsync(buffer.AsMemory(0, size));
                        await context.Response.OutputStream.FlushAsync();
                    }
                    context.Response.Close();
                }
                catch (Exception)
                {
                    // The tab has closed
                    context.Response.Abort();
                }
            }
        }

        [Fact]
        public async Task LinkToAnotherRecipe_OpensItsOwnPage_ThenBecomesAFrame()
        {
            WriteSide();
            using var passage = new Passage(address);
            Task<string> main = null, side = null;

            Run(_ => main = Task.Run(() => Look("main", $@"
        - click: 'g.node:has-text(""aside"")'
        - click: 'text=Watch side.yaml as it runs'
        - read: {{ selector: '#live:has-text(""The run has ended"")', name: ended }}
        - read: {{ selector: '#about section:visible h2', name: chosen }}
        - read: {{ selector: '{InFrame("h1")}', name: framed }}
        - read: {{ selector: '{InFrame(".outcome")}', name: outcome }}
", passage.Address)), async () =>
            {
                // Only the tab that the link opens asks for this. Its script does, so the page works there too
                await passage.AskedFor("/my-run/side/1/events").WaitAsync(TimeSpan.FromMinutes(1));

                side = Task.Run(() => Look("side", @"
        - read: { selector: 'g.node.running:has-text(""ask"")', name: running }
        - read: { selector: 'h1', name: title }
", $"{address}/side/1"));
                await side;
            }, maxWait: TimeSpan.FromMinutes(1), yaml: WithSide).Error.Should().BeEmpty();

            (await side).Should().ContainAll("http, running", "side run");
            (await main).Should().ContainAll("The run has ended", "\"chosen\": \"aside\"", "\"framed\": \"side run\"", "after 2 steps");
        }

        /// <summary>Playwright's own way for a selector to go inside a frame, which is what its FrameLocator makes</summary>
        private static string InFrame(string selector) => $"iframe.side-run:visible >> internal:control=enter-frame >> {selector}";

        [Theory]
        [InlineData("railway.html", "summary:has-text(\"outer\")")]
        [InlineData("graph.html", "g.node:has-text(\"outer\")")]
        public void FinishedPages_ShowTheOtherRecipe_AndTheOneInsideThat(string page, string step)
        {
            File.WriteAllText(Path.Combine(folder, "outer.yaml"), "name: outer run\nsequence:\n  - name: inner\n    recipe: { file: inner.yaml }\n");
            File.WriteAllText(Path.Combine(folder, "inner.yaml"), "name: inner run\nsequence:\n  - name: deepest\n    transform: { new_model_template: '\"found it\"' }\n");
            File.WriteAllText(Path.Combine(folder, "main.yaml"), "sequence:\n  - name: outer\n    recipe: { file: outer.yaml }\n");
            RecipeRunner.Run(new CommandLineOptions
            {
                YamlFile = Path.Combine(folder, "main.yaml"),
                HtmlFile = Path.Combine(folder, "railway.html"),
                GraphFiles = new[] { Path.Combine(folder, "graph.html") }
            }).Error.Should().BeEmpty();

            // The button needs the frame's script to be allowed
            var seen = Look("look", $@"
        - click: '{step}'
        - read: {{ selector: '{InFrame("h1")}', name: outer }}
        - click: '{InFrame("button:has-text(\"Open all\")")}'
        - read: {{ selector: '{InFrame(InFrame("h1"))}', name: inner }}
        - click: '{InFrame(InFrame("summary:has-text(\"deepest\")"))}'
        - read: {{ selector: '{InFrame(InFrame("details[open]:has-text(\"deepest\")"))}', name: deepest }}
", new Uri(Path.Combine(folder, page)).AbsoluteUri);

            seen.Should().ContainAll("outer run", "inner run", "found it");
        }

        /// <summary>More steps than are animated, and far more than could be redrawn in time if each line's way to its new place was worked out</summary>
        [Fact]
        public async Task KeepsUpWithABigRun()
        {
            Task<string> staying = null;

            Run(_ => staying = Task.Run(() => Look("big", @"
        - click: 'g.node:has-text(""second"")'
        - click: '#in'
        - read: { selector: '#live:has-text(""The run has ended"")', name: ended }
        - read: { selector: 'g.node:has-text(""Result"")', name: last }
        - read: { selector: '#heading', name: heading }
        - read_all: { selector: 'g.node', name: nodes }
        - read: { selector: '#about section:visible', name: chosen }
")), () => Task.Delay(1500), maxWait: TimeSpan.FromMinutes(1), yaml: Many(150, "  - name: second\n    http: { method: get, url: 'https://api.test/second' }")).IsSuccess.Should().BeTrue();

            var page = await staying;
            page.Should().ContainAll("The run has ended", "after 301 steps", "150 of 150, transform", "https://api.test/second").And.NotContain("running");
            page.Split("transform, ").Length.Should().Be(301);
        }
    }
}
