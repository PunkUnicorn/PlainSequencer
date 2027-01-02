using FluentAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PlainSequencer.Browser;
using PlainSequencer.Options;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// recipe and fork steps, which run another recipe as a run of its own. A recipe comes back with its result, and a fork goes off on its own trail. These run whole recipes
    /// </summary>
    public class HttpSequencer_SideRuns : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_SideRuns() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string InFolder(string name) => Path.Combine(folder, name);

        private string Read(string name) => File.ReadAllText(InFolder(name));

        private void Write(string name, string yaml)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(InFolder(name)));
            File.WriteAllText(InFolder(name), yaml);
        }

        private RecipeRunner.Result Run(string yaml, CannedApis apis = null, params string[] args)
        {
            Write("main.yaml", yaml);
            return RecipeRunner.Run(new CommandLineOptions
            {
                YamlFile = InFolder("main.yaml"),
                Args = args.Append($"folder={folder.Replace('\\', '/')}"),
                HtmlFile = InFolder("railway.html"),
                GraphFiles = new[] { InFolder("run.dot"), InFolder("run.html") }
            }, apis);
        }

        private static JToken Output(RecipeRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            return JToken.Parse(result.Output);
        }

        /// <summary>Multiplies each item, unless it's the bad one</summary>
        private const string TimesTen = @"
name: times ten
sequence:
  - name: each
    is_fan_out: true
    check: { pass_template: '{{model != (args.bad | string.to_int)}}' }
  - name: multiply
    transform: { new_model_template: '{{model * 10}}' }
";

        private static string MainRecipe(string kind, string more = "") => $@"
name: mother
run_id: m1
sequence:
  - name: list
    transform: {{ new_model_template: '[1, 2, 3]' }}
  - name: aside
    {kind}:
      file: side.yaml
      args:
        - key: bad
          value: '{{{{args.bad}}}}'
{more}
  - name: last
    transform: {{ new_model_template: '{{{{model | object.to_json}}}}' }}
";

        #region what they do

        [Fact]
        public void Recipe_ComesBackWithItsResult_SoItsFanOutIsJoined()
        {
            Write("side.yaml", TimesTen);
            var result = Run(MainRecipe("recipe"));

            Output(result).Values<int>().Should().Equal(10, 20, 30);
            Regex.Matches(result.Progress, "m1 - last - Started").Should().ContainSingle("the next step runs once, with the whole list");
        }

        [Fact]
        public void Fork_RunsToItsEnd_ThenCarriesOnWithTheModelFromBefore()
        {
            Write("side.yaml", TimesTen);
            var result = Run(MainRecipe("fork"));

            Output(result).Values<int>().Should().Equal(1, 2, 3);
            result.Progress.IndexOf("[3 of 3] multiply - Success").Should().BeGreaterThan(0).And.BeLessThan(result.Progress.IndexOf("m1 - last - Started"));
        }

        [Fact]
        public void Recipe_ThatFails_StopsTheMainOne_AndSaysWhy()
        {
            Write("side.yaml", TimesTen);
            var result = Run(MainRecipe("recipe"), null, "bad=2");

            result.IsSuccess.Should().BeFalse();
            result.Output.Should().BeEmpty();
            result.Progress.Should().NotContain("last - Started");
            result.Error.Should().ContainAll("Failed check: 'each'", "Error: side.yaml failed. 'each' failed: Failed check: 'each'");
        }

        [Fact]
        public void Fork_ThatFails_LetsTheMainOneFinish_ButItCountsAsFailed()
        {
            Write("side.yaml", TimesTen);
            var result = Run("is_output_after_failure: true" + MainRecipe("fork"), null, "bad=2");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Error: side.yaml failed. 'each' failed");
            result.Progress.Should().Contain("m1 - aside side.yaml - Failed").And.Contain("m1 - last - Success");
            JToken.Parse(result.Output).Values<int>().Should().Equal(1, 2, 3);
        }

        [Fact]
        public void Recipe_CanCarryOnWithWhatSucceeded_WithoutTheItemsThatFailed()
        {
            // The check is after the fan out, so that the item fails part way
            Write("side.yaml", "is_output_after_failure: true\n" + TimesTen.Replace("  - name: each\n    is_fan_out: true\n", "  - name: split\n    is_fan_out: true\n    transform: { new_model_template: '{{model}}' }\n  - name: each\n"));
            var result = Run("is_output_after_failure: true" + MainRecipe("recipe", "    is_continue_on_failure: true"), null, "bad=2");

            result.IsSuccess.Should().BeFalse();
            JToken.Parse(result.Output).Values<int>().Should().Equal(10, 30);
        }

        [Fact]
        public void Args_AreAllThatIsPassedIn_ApartFromTheModel()
        {
            Write("side.yaml", "sequence:\n  - name: one\n    transform: { new_model_template: '{ \"given\": \"{{args.given}}\", \"other\": \"{{args.other}}\", \"colour\": \"{{colour}}\", \"model\": {{model}} }' }\n");
            var output = Output(Run(@"
sequence:
  - name: first
    transform: { new_model_template: 7 }
    new_variables: [ { key: colour, value: blue } ]
  - name: aside
    recipe:
      file: side.yaml
      args: [ { key: given, value: 'a=b {{args.other}} {{colour}}' } ]
", null, "other=main"));

            ((string)output["given"]).Should().Be("a=b main blue");
            ((string)output["other"]).Should().BeEmpty();
            ((string)output["colour"]).Should().BeEmpty("variables stay in their own recipe");
            ((int)output["model"]).Should().Be(7);
        }

        [Theory]
        [InlineData("", "data", "tools")]
        [InlineData("working_directory: mine\n", "mine", "tools")]
        [InlineData("command_directory: mine\n", "data", "mine")]
        [InlineData("working_directory: '{{args.nothing}}'\n", "data", "tools")]
        public void Folders_AreTheMainRecipes_UnlessItHasItsOwn(string settings, string working, string command)
        {
            // Two levels deep, as the one in the middle has to pass them on
            Write("inner.yaml", settings + "sequence:\n  - name: look\n    transform: { new_model_template: '[ {{working_directory | string.literal}}, {{command_directory | string.literal}} ]' }\n");
            Write("side.yaml", "sequence:\n  - name: go in\n    recipe: { file: inner.yaml }\n");
            var main = $"working_directory: '{Path.Combine(folder, "data")}'\ncommand_directory: '{Path.Combine(folder, "tools")}'\nsequence:\n  - name: aside\n    recipe: {{ file: side.yaml }}\n";

            string Expected(string name) => name == "mine" ? Path.GetFullPath(name) : Path.Combine(folder, name);
            ((IEnumerable<object>)Output(Run(main))).Select(path => path.ToString()).Should().Equal(Expected(working), Expected(command));
        }

        [Fact]
        public void Save_InAnotherRecipe_GoesInTheMainRecipesFolder()
        {
            Write("side.yaml", "sequence:\n  - name: note\n    save: { filename: note.txt, content_template: hello }\n");
            Run("working_directory: '{{args.folder}}/together'\nsequence:\n  - name: aside\n    recipe: { file: side.yaml }\n").Error.Should().BeEmpty();

            File.ReadAllText(Path.Combine(folder, "together", "note.txt")).Trim().Should().Be("hello");
        }

        [Fact]
        public void RunId_SaysWhichRunItIsPartOf_WithADash()
        {
            Write("side.yaml", "sequence:\n  - name: one\n    transform: { new_model_template: '\"{{run_id}}\"' }\n");
            var run = Output(Run("run_id: '12345678'\nsequence:\n  - name: aside\n    recipe: { file: side.yaml }\n"));

            ((string)run).Should().MatchRegex("^12345678-[0-9]+$");
        }

        [Fact]
        public void Cookies_AreSharedWithTheMainRecipe_SoThatItCanSignInForIt()
        {
            using var server = new HttpListener();
            var address = $"http://localhost:{FreePort.Find()}/";
            server.Prefixes.Add(address);
            server.Start();
            var answering = Task.Run(async () =>
            {
                for (var request = 0; request < 2; request++)
                {
                    var context = await server.GetContextAsync();
                    if (context.Request.Url.AbsolutePath == "/sign-in")
                        context.Response.Headers["Set-Cookie"] = "who=Ann; path=/";
                    context.Response.Close(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(context.Request.Headers["Cookie"] ?? "nobody")), false);
                }
            });

            Write("side.yaml", $"sequence:\n  - name: sign in\n    http: {{ method: get, url: '{address}sign-in' }}\n");
            Write("main.yaml", $"sequence:\n  - name: aside\n    recipe: {{ file: side.yaml }}\n  - name: after\n    http: {{ method: get, url: '{address}who' }}\n");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = InFolder("main.yaml") }, new HttpClientProvider());

            result.Error.Should().BeEmpty();
            result.Output.Should().Contain("who=Ann");
            result.Notation.Should().Contain("nobody");
        }

        [Fact]
        public void Recipe_CanSaveItsResult_SetVariables_AndBeCutShort()
        {
            Write("side.yaml", TimesTen);
            var output = Output(Run(@"
working_directory: '{{args.folder}}'
sequence:
  - name: list
    transform: { new_model_template: '[1, 2, 3]' }
  - name: aside
    take_only_n: 2
    recipe: { file: side.yaml, save: { filename: saved.json } }
    new_variables: [ { key: most, value: '{{this_model | array.last}}' } ]
  - name: last
    transform: { new_model_template: '{{most}}' }
"));
            output.Value<int>().Should().Be(20);
            JToken.Parse(Read("saved.json")).Values<int>().Should().Equal(10, 20);
        }

        [Fact]
        public void Retry_RunsAllOfItAgain()
        {
            Write("side.yaml", "sequence:\n  - name: ask\n    http: { method: get, url: 'https://api.test/ready' }\n  - name: ready\n    check: { pass_template: '{{model.ready}}' }\n");
            var apis = new CannedApis().Reply("https://api.test/ready", "{ \"ready\": false }", "{ \"ready\": true }");
            var output = Output(new[] { Run("sequence:\n  - name: aside\n    max_retries: 1\n    retry_type: fast-backoff\n    recipe: { file: side.yaml }\n", apis) }
                .Select(result => { result.Error = result.IsSuccess ? "" : result.Error; return result; }).Single());

            ((bool)output["ready"]).Should().BeTrue();
            apis.Requests.Should().HaveCount(2);
        }

        [Fact]
        public void SideRecipes_CanUseOthers_WhichAreRelativeToTheirOwnFolder()
        {
            Write("sides/middle.yaml", "sequence:\n  - name: deeper\n    recipe: { file: deepest.json }\n  - name: add\n    transform: { new_model_template: '{{model + 1}}' }\n");
            Write("sides/deepest.json", "{ \"sequence\": [ { \"name\": \"end\", \"transform\": { \"new_model_template\": \"{{model * 10}}\" } } ] }");

            Output(Run("sequence:\n  - name: start\n    transform: { new_model_template: 4 }\n  - name: aside\n    recipe: { file: sides/middle.yaml }\n")).Value<int>().Should().Be(41);
        }

        [Fact]
        public void FailHole_CanRunARecipe()
        {
            Write("side.yaml", "working_directory: '{{args.to}}'\nsequence:\n  - name: note\n    save: { filename: fail.txt, content_template: '{{model.step.name}}' }\n");
            Run(@"
sequence:
  - name: oops
    check: { pass_template: false }
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: report
      fork: { file: side.yaml, args: [ { key: to, value: '{{args.folder}}' } ] }
").IsSuccess.Should().BeFalse();

            Read("fail.txt").Should().Be("oops");
        }

        [Fact]
        public void SideRecipe_HasItsOwnFailHoleAndTimeout()
        {
            Write("side.yaml", "client_timeout_seconds: 90\nsequence:\n  - name: bad\n    check: { pass_template: false }\nfail_hole:\n  stderr_template: 'side says {{step.name}}'\n");
            var result = Run("sequence:\n  - name: aside\n    fork: { file: side.yaml }\nfail_hole:\n  stderr_template: 'main says {{step.name}}'\n");

            result.Error.Replace("\r", "").Should().Be("side says bad\nmain says aside\n");
        }

        #endregion

        #region at the same time, and files

        private static string EachItem(string more) => $@"
run_id: m1
sequence:
  - name: list
    transform: {{ new_model_template: '[1, 2, 3, 4]' }}
  - name: aside
    is_fan_out: true
    fan_out_max_at_once: 4
    recipe:
      file: side.yaml
      args: [ {{ key: folder, value: '{{{{args.folder}}}}' }}, {{ key: name, value: '{more}' }} ]
";

        [Fact]
        public void ItemsAtOnce_EachHaveTheirOwnRun_AndFanOutNoCarriesOnInside()
        {
            Write("side.yaml", "working_directory: '{{args.folder}}'\nsequence:\n  - name: split\n    is_fan_out: true\n    fan_out_model: '{{[model, model * 10]}}'\n    save: { filename: 'item {{fan_out_no}}.txt' }\n  - name: number\n    transform: { new_model_template: '{ \"id\": \"{{run_id}}\", \"model\": {{model}} }' }\n");
            var output = Output(Run(EachItem("")));

            output.SelectMany(item => item).Select(one => (int)one["model"]).Should().Equal(1, 10, 2, 20, 3, 30, 4, 40);
            output.Select(item => (string)item[0]["id"]).Should().OnlyHaveUniqueItems().And.OnlyContain(id => id.StartsWith("m1-"));
            Directory.GetFiles(folder, "item *.txt").Should().HaveCount(8);
            Read("item 3-2.txt").Should().Be("30");
        }

        [Fact]
        public void ItemsThatSaveToTheSameFile_StillClash()
        {
            Write("side.yaml", "working_directory: '{{args.folder}}'\nsequence:\n  - name: save it\n    save: { filename: same.txt }\n");
            var result = Run(EachItem(""));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("of a fan out has already saved to");
        }

        [Fact]
        public void Append_KeepsToTheListsOrder()
        {
            Write("side.yaml", "working_directory: '{{args.folder}}'\nsequence:\n  - name: save it\n    save: { filename: all.txt, is_append: true }\n");
            Output(Run(EachItem("")));

            Read("all.txt").Should().Be("1234");
        }

        #endregion

        #region mistakes, found before anything runs

        private void ShouldStop(string yaml, params string[] expected)
        {
            var result = Run("sequence:\n  - name: start\n    transform: { new_model_template: 1 }\n" + yaml);

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Error.Should().ContainAll(expected);
        }

        [Theory]
        [InlineData("recipe: {}", "'aside' has no file")]
        [InlineData("fork: { file: '{{args.file}}' }", "'aside' has a file of {{args.file}}. It can't be a template")]
        [InlineData("fork: { file: gone.yaml }", "'aside' in main.yaml uses gone.yaml, which isn't there")]
        [InlineData("recipe: { file: side.yaml, args: [ { key: a, value: 1 }, { key: a, value: 2 } ] }", "two values for a")]
        [InlineData("recipe: { file: side.yaml, args: [ { key: a=b, value: 1 } ] }", "It can't have a = in it")]
        [InlineData("recipe: { file: side.yaml, args: [ { value: 1 } ] }", "a blank key")]
        public void MistakesInTheStep(string step, string expected)
        {
            Write("side.yaml", TimesTen);
            ShouldStop($"  - name: aside\n    {step}\n", expected);
        }

        [Fact]
        public void MistakesInTheOtherFiles_AreAllListed()
        {
            Write("typo.yaml", "sequence:\n  - name: one\n    tranform: { new_model_template: 1 }\n");
            Write("empty.yaml", "name: nothing\n");
            Write("mixed.yaml", "sequence:\n  - name: two\n    save: { filename: a }\n    check: { pass_template: true }\n");
            Write("broken.yaml", "sequence: [");

            ShouldStop("  - name: a\n    recipe: { file: typo.yaml }\n  - name: b\n    fork: { file: empty.yaml }\n  - name: c\n    fork: { file: mixed.yaml }\n  - name: d\n    fork: { file: broken.yaml }\n",
                "Couldn't load typo.yaml, which 'a' in main.yaml uses", "sequence[0].tranform", "'b' in main.yaml uses empty.yaml, which has no steps", "In mixed.yaml: Mistakes in the recipe:", "'two' has check and save", "Couldn't load broken.yaml");
        }

        [Fact]
        public void Circles_AreAMistake()
        {
            Write("side.yaml", "sequence:\n  - name: back\n    fork: { file: main.yaml }\n");
            ShouldStop("  - name: aside\n    recipe: { file: side.yaml }\n", "'back' in side.yaml would go round in circles: main.yaml -> side.yaml -> main.yaml");
        }

        [Fact]
        public void BrowserStep_InAnotherRecipe_StillNeedsItsOptionalPart()
        {
            Write("side.yaml", "sequence:\n  - name: look\n    browser: { url: 'http://localhost/' }\n");
            Write("main.yaml", "sequence:\n  - name: aside\n    recipe: { file: side.yaml }\n");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = InFolder("main.yaml") }, jitBrowserStep: new JitBrowserStep(InFolder("missing")));

            result.Progress.Should().BeEmpty();
            result.Error.Should().Contain("'look' is a browser step, which needs an optional part");
        }

        #endregion

        #region pictures

        [Fact]
        public void Recipe_IsOnTheLine_WithItsRunInAFrame()
        {
            Write("side.yaml", TimesTen);
            var diagram = Run(MainRecipe("recipe")).Progress;

            diagram.Should().ContainAll("list->aside:", "aside->last:", "Ran side.yaml, 6 steps");
            Read("run.dot").Should().ContainAll("step1 -> step2 [label=\" 3 items\"]", "step2 -> step3", "side.yaml, 6 steps\"]");
            foreach (var page in new[] { Read("railway.html"), Read("run.html") })
            {
                page.Should().Contain("recipe, side.yaml, 6 steps");
                Frame(page).Should().ContainAll("<title>times ten</title>", "after 6 steps", "<b>multiply</b>");
            }
        }

        private static string Frame(string page) => WebUtility.HtmlDecode(Regex.Match(page, "<iframe class=\"side-run\"[^>]* sandbox=\"allow-scripts\"[^>]* srcdoc=\"([^\"]*)\"").Groups[1].Value);

        [Fact]
        public void Fork_LeavesTheLine_WhichCarriesOnFromTheStepBefore()
        {
            Write("side.yaml", TimesTen);
            var diagram = Run(MainRecipe("fork")).Progress;

            diagram.Should().ContainAll("list->>aside:", "list->last:").And.NotContain("aside->");
            Read("run.dot").Should().ContainAll("step1 -> step2 [label=\" 3 items\", arrowhead=vee]", "step1 -> step3", "step3 -> result").And.NotContain("step2 -> ");
            Read("railway.html").Should().ContainAll("<li class=\"stop fork\">", "<b>last</b>");
            Frame(Read("run.html")).Should().Contain("after 6 steps");
        }

        [Fact]
        public void Fork_AsTheFirstStepOrTheLast_IsStillDrawn()
        {
            Write("side.yaml", "sequence:\n  - name: one\n    transform: { new_model_template: 1 }\n");
            Run("sequence:\n  - name: start\n    fork: { file: side.yaml }\n  - name: middle\n    transform: { new_model_template: 5 }\n  - name: end\n    fork: { file: side.yaml }\n");

            Read("run.dot").Should().ContainAll("step1 -> step2", "step2 -> step3 [label=\" 5\", arrowhead=vee]", "step2 -> result").And.NotContain("step3 -> ");
        }

        [Fact]
        public void Fork_ForEachItem_IsWhereTheLineSplits()
        {
            Write("side.yaml", "sequence:\n  - name: one\n    transform: { new_model_template: 1 }\n");
            Output(Run("sequence:\n  - name: start\n    transform: { new_model_template: '[1, 2]' }\n  - name: aside\n    is_fan_out: true\n    fork: { file: side.yaml }\n  - name: last\n    transform: { new_model_template: '{{model}}' }\n")).Values<int>().Should().Equal(1, 2);

            Read("run.dot").Should().ContainAll("step1 -> step2 [label=\" 1\"]", "step2 -> step3", "step4 -> step5");
            Read("railway.html").Should().Contain("Once for each of 2 items").And.NotContain("stop fork");
        }

        [Fact]
        public void Skipped_DoesntRunTheOtherRecipe()
        {
            Write("side.yaml", TimesTen);
            var result = Run(MainRecipe("recipe", "    skip_if: true"));

            Output(result).Values<int>().Should().Equal(1, 2, 3);
            result.Progress.Should().Contain("m1 - aside side.yaml - Skipped").And.NotContain("multiply");
            Read("railway.html").Should().NotContain("<iframe");
        }

        [Fact]
        public void Secrets_AreHiddenInEveryPage_EvenThoseMadeUpForTheOtherRecipe()
        {
            Write("side.yaml", "sequence:\n  - name: one\n    display_title: 'with {{args.password}}'\n    transform: { new_model_template: '\"{{args.user}} {{args.password}}\"' }\n");
            var result = Run("sequence:\n  - name: aside\n    recipe: { file: side.yaml, args: [ { key: password, value: 'made-up-secret' }, { key: user, value: '{{args.api_key}}' } ] }\n", null, "api_key=main-secret");

            result.Output.Should().Contain("main-secret made-up-secret");
            foreach (var file in new[] { "railway.html", "run.html", "run.dot" })
                Read(file).Should().NotContainAny("main-secret", "made-up-secret").And.Contain("(hidden)");
        }

        #endregion
    }
}
