using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Live;
using PlainSequencer.Options;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>ask steps in the --live page, by reading the updates and sending answers as the page does. HttpSequencer_BrowserLivePage.cs has one with a real browser</summary>
    public class HttpSequencer_AskInPage : LivePageTest
    {
        private static readonly HttpClient client = new HttpClient();

        /// <summary>Sees each question once when it's asked, and again when it's answered</summary>
        private async Task<string> WatchAsync(string address, Func<JObject, Task> onQuestion)
        {
            var all = new StringBuilder();
            using var reader = new StreamReader(await client.GetStreamAsync($"{address}/events"));
            while (await reader.ReadLineAsync() is string line)
            {
                if (!line.StartsWith("data: "))
                    continue;

                all.AppendLine(line);
                var update = JObject.Parse(line[6..]);
                foreach (var question in update["Questions"])
                    await onQuestion((JObject)question);

                if (!(bool)update["IsFinished"])
                    continue;

                // The program can end before it replies
                await client.GetAsync($"{address}/seen?viewer={update["viewer"]}").ContinueWith(_ => { });
                break;
            }
            return all.ToString();
        }

        private async Task<HttpStatusCode> SendAsync(string json, string url = null, string origin = "", string type = "application/json", string host = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{url ?? address}/answer") { Content = new StringContent(json, Encoding.UTF8, type) };
            request.Headers.Host = host;
            if (origin is not null)
                request.Headers.Add("Origin", origin == "" ? new Uri(address).GetLeftPart(UriPartial.Authority) : origin);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        private static string Choose(JObject question, int choice) => $"{{ \"question\": \"{question["Id"]}\", \"choice\": {choice} }}";

        private static string Write(JObject question, string text) => $"{{ \"question\": \"{question["Id"]}\", \"text\": \"{text}\" }}";

        private RecipeRunner.Result Ask(string yaml, Func<JObject, Task> onQuestion, out string watched, Typist typist = null)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            Task<string> watching = null;
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Live = address, IsQuiet = typist is null, Args = new[] { "api_key=s3cretvalue", $"folder={folder}" } },
                livePage: new LivePage(url => watching = Task.Run(() => WatchAsync(url, onQuestion)), TimeSpan.FromMinutes(1)), keyboard: typist, typingLine: typist?.Line);
            watched = watching.GetAwaiter().GetResult();
            return result;
        }

        private const string Choices = "sequence:\n  - name: look\n    ask: { question: 'Is <b> right?', choices: [Yes, 'No, {{args.api_key}}'] }\n";

        [Fact]
        public void Choice_IsTheResult_AndThePageSaysSo()
        {
            var shown = new ConcurrentQueue<JObject>();
            var status = HttpStatusCode.OK;

            var result = Ask(Choices, async question =>
            {
                shown.Enqueue(question);
                if (!(bool)question["IsAnswered"])
                    status = await SendAsync(Choose(question, 1));
            }, out var watched);

            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be("\"No, s3cretvalue\"");
            status.Should().Be(HttpStatusCode.NoContent);

            shown.Should().HaveCount(2);
            ((string)shown.First()["Html"]).Should().Contain("Is &lt;b&gt; right?").And.Contain("<button value=\"0\">Yes</button><button value=\"1\">No, (hidden)</button>");
            shown.Last()["Id"].Should().BeEquivalentTo(shown.First()["Id"]);
            ((string)shown.Last()["Html"]).Should().Contain("Answered in the web page: No, (hidden)").And.NotContain("<button");
            watched.Should().Contain("ask, waiting for an answer").And.NotContain("s3cretvalue");
        }

        [Fact]
        public void Text_IsTheResult_ButNotIfItsBlank()
        {
            var blank = HttpStatusCode.OK;
            string html = null;

            var result = Ask("sequence:\n  - name: look\n    ask: { question: 'What?', default_answer: '\"fine\"', max_wait_seconds: 600 }\n", async question =>
            {
                if ((bool)question["IsAnswered"])
                    return;

                html = (string)question["Html"];
                blank = await SendAsync(Write(question, " "));
                await SendAsync(Write(question, " a \\u00e9 "));
            }, out _);

            result.Output.Trim().Should().Be("\"a é\"");
            blank.Should().Be(HttpStatusCode.BadRequest);
            html.Should().Contain("required value=\"&quot;fine&quot;\"").And.Contain("If nobody answers within 600 seconds");
        }

        [Fact]
        public void FirstAnswer_InThePage_StopsTheConsole_AndItsHalfTypedAnswerIsntUsed()
        {
            var late = HttpStatusCode.OK;
            var typist = new Typist("half an answ", "second\r");

            var result = Ask("sequence:\n  - name: one\n    ask: { question: a }\n  - name: two\n    ask: { question: b }\n  - name: both\n    transform: { is_new_model_plain_text: true, new_model_template: '{{prev_step.parent.action_result}}, {{model}}' }\n", async question =>
            {
                if ((bool)question["IsAnswered"] || ((string)question["Html"]).Contains("two"))
                    return;

                while (!typist.Shown.Contains("answ"))
                    await Task.Delay(20);
                await SendAsync(Write(question, "from the page"));
                late = await SendAsync(Write(question, "again"));
            }, out var watched, typist);

            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be("\"from the page, second\"");
            late.Should().Be(HttpStatusCode.Conflict);
            result.Progress.Should().Contain("Answered in the web page: from the page");
            typist.Shown.Should().StartWith("> half an answ\n");
            watched.Should().Contain("Answered in the console: second");
        }

        [Fact]
        public void AnswersFromAnywhereElse_AreRefused()
        {
            var statuses = new ConcurrentDictionary<string, HttpStatusCode>();

            var result = Ask(Choices, async question =>
            {
                if ((bool)question["IsAnswered"])
                    return;

                var yes = Choose(question, 0);
                statuses["another website"] = await SendAsync(yes, origin: "http://evil.test");
                statuses["a file"] = await SendAsync(yes, origin: "null");
                statuses["no origin"] = await SendAsync(yes, origin: null);
                statuses["a plain form"] = await SendAsync(yes, type: "text/plain");
                statuses["another host"] = await SendAsync(yes, host: "evil.test");
                statuses["another path"] = await SendAsync(yes, url: new Uri(address).GetLeftPart(UriPartial.Authority));
                statuses["another question"] = await SendAsync("{ \"question\": \"0123456789abcdef\", \"choice\": 0 }");
                statuses["no such choice"] = await SendAsync(Choose(question, 2));
                statuses["text for a choice"] = await SendAsync(Write(question, "Yes"));
                statuses["not json"] = await SendAsync("{");
                statuses["a list"] = await SendAsync("[]");
                statuses["a get"] = (await client.GetAsync($"{address}/answer")).StatusCode;
                await SendAsync(Choose(question, 1));
            }, out _);

            statuses.Should().HaveCount(12).And.OnlyContain(status => (int)status.Value >= 400 && (int)status.Value < 500);
            result.Output.Should().Contain("No, ");
        }

        [Fact]
        public void Picture_IsShownBesideTheQuestion_AndKeptInThePages()
        {
            File.WriteAllText(Path.Combine(folder, "shop.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"><text>s3cretvalue</text></svg>");
            string html = null;

            var result = Ask("working_directory: '{{args.folder}}'\nsequence:\n  - name: look\n    ask: { question: a, choices: [b], picture: [shop.svg, gone.png] }\n", async question =>
            {
                if ((bool)question["IsAnswered"])
                    return;
                html = (string)question["Html"];
                await SendAsync(Choose(question, 0));
            }, out var watched);

            result.Error.Should().BeEmpty();
            html.Should().Contain("<h3>shop.svg</h3>").And.Contain("src=\"data:image/svg+xml;base64,").And.Contain("no file at");
            var svg = Encoding.UTF8.GetString(Convert.FromBase64String(Regex.Match(html, "base64,([^\"]*)").Groups[1].Value));
            svg.Should().Contain("(hidden)").And.NotContain("s3cretvalue");
            Regex.Matches(watched, "shop.svg</h3>").Count.Should().BeGreaterThan(1, "it's in the step's details too");
        }

        [Fact]
        public void LongText_IsShownAfterTheButtons_WithoutItsSecrets()
        {
            string html = null;

            var result = Ask("sequence:\n  - name: look\n    ask: { question: a, choices: [b], text: '<i> {{args.api_key}}' }\n", async question =>
            {
                if ((bool)question["IsAnswered"])
                    return;
                html = (string)question["Html"];
                await SendAsync(Choose(question, 0));
            }, out var watched);

            result.Error.Should().BeEmpty();
            html.Should().MatchRegex("(?s)</button>.*<pre[^>]*>\n&lt;i&gt; \\(hidden\\)</pre>");
            watched.Should().NotContain("s3cretvalue");
        }

        [Fact]
        public void EveryItemInAnotherRecipe_IsAskedInTheMainPage_AndInItsOwn()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), "sequence:\n  - name: inside\n    ask: { question: 'What is {{model}}?' }\n");
            var waiting = new ConcurrentDictionary<string, JObject>();
            var inSide = 0;

            var result = Ask(@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{[""x"", ""y""]}}'
    fan_out_max_at_once: 2
    recipe: { file: side.yaml }
", async question =>
            {
                if ((bool)question["IsAnswered"])
                    return;

                var html = (string)question["Html"];
                waiting[html.Contains("What is x?") && html.Contains("[item 1] inside") ? "x" : html.Contains("What is y?") && html.Contains("[item 2] inside") ? "y" : "neither"] = question;
                if (waiting.Count < 2)
                    return;

                // Both at once, and a side run's page can answer either of them
                using var reader = new StreamReader(await client.GetStreamAsync($"{address}/side/1/events"));
                var update = JObject.Parse((await reader.ReadLineAsync())[6..]);
                inSide = update["Questions"].Count();
                // So that the run needn't wait for it at the end
                await client.GetAsync($"{address}/side/1/seen?viewer={update["viewer"]}");
                await SendAsync(Write(waiting["y"], "why"), url: $"{address}/side/1");
                await SendAsync(Write(waiting["x"], "ex"));
            }, out _);

            result.Error.Should().BeEmpty();
            JArray.Parse(result.Output).Select(answer => (string)answer).Should().Equal("ex", "why");
            inSide.Should().Be(2);
        }

        [Fact]
        public void BrowserThatCantOpen_IsAnErrorIfOnlyThePageCanBeAnswered()
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, "sequence:\n  - name: look\n    ask: { question: a, default_answer: b, max_wait_seconds: 1 }\n");
            LivePage Page() => new LivePage(_ => throw new InvalidOperationException("no browser in this test"));

            RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Live = address, IsQuiet = true }, livePage: Page())
                .Error.Should().Contain($"This recipe has questions to answer, so open {address}");

            var typist = new Typist("c\r");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Live = address }, livePage: Page(), keyboard: typist, typingLine: typist.Line);
            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be("\"c\"");
        }
    }
}
