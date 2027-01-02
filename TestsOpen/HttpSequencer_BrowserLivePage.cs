using FluentAssertions;
using PlainSequencer.Browser;
using PlainSequencer.Live;
using PlainSequencer.Options;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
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

        /// <summary>A browser step can't see into the tab that the link opens. So the browser goes through here, which shows what that tab asks for. It can also add a script to the page, for what a browser step can't do</summary>
        private class Passage : IDisposable
        {
            private readonly HttpListener listener = new HttpListener();
            private readonly HttpClient client = new HttpClient();
            private readonly Uri to;
            private readonly string script;
            private readonly ConcurrentDictionary<string, TaskCompletionSource> asked = new ConcurrentDictionary<string, TaskCompletionSource>();

            public string Address { get; }

            /// <summary>What the page has sent to /saved</summary>
            public byte[] Saved { get; private set; }

            public Passage(string address, string script = null)
            {
                this.script = script;
                to = new Uri(address);
                var from = $"http://localhost:{FreePort.Find()}";
                Address = from + to.AbsolutePath;
                listener.Prefixes.Add($"{from}/");
                listener.Start();
                _ = Task.Run(() => LivePage.ListenAsync(() => listener.IsListening, listener.GetContextAsync, context => _ = Task.Run(() => PassOnAsync(context))));
            }

            /// <summary>Ends once something has asked for this path</summary>
            public Task AskedFor(string path) => For(path).Task;

            private TaskCompletionSource For(string path) => asked.GetOrAdd(path, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

            public void Dispose()
            {
                listener.Close();
                client.Dispose();
            }

            private async Task PassOnAsync(HttpListenerContext context)
            {
                try
                {
                    if (context.Request.Url.AbsolutePath == "/saved")
                    {
                        using var sent = new MemoryStream();
                        await context.Request.InputStream.CopyToAsync(sent);
                        Saved = sent.ToArray();
                        context.Response.Close();
                        return;
                    }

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
                    if (script is not null && reply.Content.Headers.ContentType?.MediaType == "text/html")
                        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes($"<script>{script}</script>"));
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

        /// <summary>The window that asks where to save can't be used from here, so this is in its place</summary>
        private const string SavesToPassage = @"
window.showSaveFilePicker = async options => ({
  createWritable: async () => ({
    write: async file => { await fetch('/saved', { method: 'POST', body: file }); document.title = options.suggestedName; },
    close: async () => {}
  })
});";

        [Fact]
        public void SaveAs_GivesTheSamePageAsAGraphFile()
        {
            using var passage = new Passage(address, SavesToPassage);
            var graph = Path.Combine(folder, "graph.html");
            Task<string> saving = null;

            Run(_ => saving = Task.Run(() => Look("save", @"
        - read: { selector: '#live:has-text(""The run has ended"")', name: ended }
        - read: { selector: 'g.node:has-text(""Result"")', name: last }
        - click: 'g.node:has-text(""first"")'
        - click: '#save'
        - read: { selector: '#live:has-text(""has been saved"")', name: saved }
", passage.Address)), maxWait: TimeSpan.FromMinutes(1), graph: graph, yaml: @"
name: 'my: run'
sequence:
  - name: first
    transform: { new_model_template: ""{{ \""\\n\\n  £5 & </script> $& <b>\"" + args.api_key }}"" }
  - name: second
    http: { method: get, url: 'https://api.test/second' }
").Error.Should().BeEmpty();
            saving.GetAwaiter().GetResult().Should().Contain("has been saved");

            var saved = Encoding.UTF8.GetString(passage.Saved);
            saved.Should().StartWith("<!DOCTYPE html>").And.NotContain("connect-src '").And.NotContain("data-live=").And.NotContain("s3cretvalue").And.Contain("<title>my: run</title>");

            // Everything from the run is the same, and the rest is only the page itself
            static string Between(string page, string start, string end) => page[page.IndexOf(start)..page.IndexOf(end, page.IndexOf(start))].Replace("\r", "").TrimEnd();
            var written = File.ReadAllText(graph);
            Between(saved, "<h1>", "</div>").Should().Be(Between(written, "<h1>", "</div>"));
            Between(saved, "<section id=\"about-step1\"", "</aside>").Should().Be(Between(written, "<section id=\"about-step1\"", "</aside>"));

            var file = Path.Combine(folder, "saved.html");
            File.WriteAllBytes(file, passage.Saved);
            Look("open", @"
        - click: 'g.node:has-text(""first"")'
        - read: { selector: '#about section:visible', name: chosen }
        - read_all: { selector: 'g.node', name: nodes }
        - read_all: { selector: '.tools button:visible', name: buttons }
", new Uri(file).AbsoluteUri).Should().ContainAll("£5 & </script> $& <b>(hidden)", "second", "Result", "Zoom out").And.NotContain("Save as").And.NotContain("Follow");
        }

        /// <summary>Asks for a path with a running step's id in it, once that step is in view and big enough to read</summary>
        private const string SaysWhatIsInView = @"
setInterval(() => {
  const space = graph.getBoundingClientRect();
  for (const node of graph.querySelectorAll('.node.running')) {
    const box = node.getBoundingClientRect();
    if (box.left >= space.left && box.right <= space.right && box.top >= space.top && box.bottom <= space.bottom && currentScale() >= 1) fetch(`/in-view/${node.stepId}`);
  }
}, 100);";

        [Fact]
        public void Follow_MovesToWhicheverStepIsRunning()
        {
            using var passage = new Passage(address, SaysWhatIsInView);
            Task<string> following = null;
            var asks = 0;

            // Only the first and last items ask the api, which are far apart
            Run(_ => following = Task.Run(() => Look("follow", @"
        - click: '#follow'
        - read: { selector: '#follow[aria-pressed=true]', name: pressed }
        - read: { selector: '#live:has-text(""The run has ended"")', name: ended }
        - read_all: { selector: '.tools button:visible', name: buttons }
", passage.Address)), () => passage.AskedFor(++asks == 1 ? "/in-view/step2" : "/in-view/step80").WaitAsync(TimeSpan.FromMinutes(1)), maxWait: TimeSpan.FromMinutes(1), yaml: @"
name: wide run
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{1..40}}'
    transform: { new_model_template: '{{model}}' }
  - name: ask
    skip_if: '{{model != 1 && model != 40}}'
    http: { method: get, url: 'https://api.test/second' }
").Error.Should().BeEmpty();

            asks.Should().Be(2);
            following.GetAwaiter().GetResult().Should().ContainAll("Follow running steps", "The run has ended", "Save as...");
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
