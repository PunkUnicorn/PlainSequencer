using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// repeat_until, repeat_model, max_repeats and repeat_wait_seconds, which run a step again until something is true. Most use a recipe step, as that has the most to go wrong. These run whole recipes. HttpSequencer_LivePage.cs has the one for --live
    /// </summary>
    public class HttpSequencer_RepeatUntil : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_RepeatUntil() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string InFolder(string name) => Path.Combine(folder, name);

        private string Read(string name) => File.ReadAllText(InFolder(name));

        private void Write(string name, string yaml) => File.WriteAllText(InFolder(name), yaml);

        private RecipeRunner.Result Run(string yaml, CannedApis apis = null, Action<CommandLineOptions> change = null)
        {
            Write("main.yaml", $"working_directory: '{folder}'\n{yaml}");
            var options = new CommandLineOptions
            {
                YamlFile = InFolder("main.yaml"),
                HtmlFile = InFolder("railway.html"),
                GraphFiles = new[] { InFolder("run.dot"), InFolder("run.html") }
            };
            change?.Invoke(options);
            return RecipeRunner.Run(options, apis);
        }

        private static JToken Output(RecipeRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            return JToken.Parse(result.Output);
        }

        private const string AddOne = "sequence:\n  - name: add one\n    transform: { new_model_template: '{{model + 1}}' }\n";

        private const string CarryOn = "    repeat_model: '{{this_model}}'\n";

        /// <param name="settings">Of the step itself</param>
        /// <param name="inside">Of its recipe</param>
        private static string Repeat(string until, string settings = CarryOn, string inside = "", string start = "0") => $@"
sequence:
  - name: start
    transform: {{ new_model_template: '{start}' }}
  - name: again
    repeat_until: '{until}'
{settings}
    recipe:
      file: side.yaml
{inside}
  - name: last
    transform: {{ new_model_template: '{{{{model | object.to_json}}}}' }}
";

        #region going round

        [Fact]
        public void RepeatModel_GivesEachGoTheLastOnesResult()
        {
            Write("side.yaml", AddOne);
            var result = Run(Repeat("{{this_model >= 5}}"));

            Output(result).Value<int>().Should().Be(5);
            Regex.Matches(result.Progress, "add one - Started").Should().HaveCount(5);
            Regex.Matches(result.Progress, "last - Started").Should().ContainSingle();
        }

        [Theory]
        [InlineData("{{true}}")]
        [InlineData(" True ")]
        [InlineData("{{model == 0}}")]
        public void ThereIsAlwaysOneGo_AndModelIsWhatTheStepWasGiven(string until)
        {
            Write("side.yaml", AddOne);
            Output(Run(Repeat(until))).Value<int>().Should().Be(1);
        }

        [Fact]
        public void WaitingForAnApi_BlankIsAnotherGo()
        {
            Write("side.yaml", "sequence:\n  - name: ask\n    http: { method: get, url: 'https://api.test/order/{{args.id}}' }\n");
            var apis = new CannedApis().Reply("https://api.test/order/7", "{}", "{ \"is_ready\": false }", "{ \"is_ready\": true }");
            var output = Output(Run(Repeat("{{this_model.is_ready}}", "", "      args: [ { key: id, value: '{{model + 7}}' } ]"), apis));

            ((bool)output["is_ready"]).Should().BeTrue();
            apis.Requests.Should().HaveCount(3, "every go has the same model without a repeat_model");
        }

        [Fact]
        public void Wait_IsBetweenGoes()
        {
            Write("side.yaml", AddOne);
            var time = Stopwatch.StartNew();
            Output(Run(Repeat("{{this_model == 2}}", CarryOn + "    repeat_wait_seconds: 1")));

            time.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(0.9));
        }

        [Fact]
        public void RepeatNo_IsInTheOtherRecipe_AndAnyItRuns_AndTheRepeatUntil()
        {
            Write("inner.yaml", "sequence:\n  - name: in\n    transform: { is_new_model_plain_text: true, new_model_template: '{{model}} {{repeat_no + 10}}' }\n");
            Write("inner repeat.yaml", "sequence:\n  - name: in\n    transform: { is_new_model_plain_text: true, new_model_template: '{{model}} {{repeat_no + 20}}' }\n");
            Write("side.yaml", "sequence:\n  - name: out\n    transform: { is_new_model_plain_text: true, new_model_template: '{{model}} {{repeat_no}}' }\n  - name: a\n    recipe: { file: inner.yaml }\n  - name: b\n    recipe: { file: inner repeat.yaml }\n    repeat_until: '{{repeat_no == 2}}'\n    repeat_model: '{{this_model}}'\n");
            var output = Output(Run(Repeat("{{repeat_no == 2}}", CarryOn + "    new_variables: [ { key: goes, value: '{{repeat_no}}' } ]", "      save: { filename: 'outside {{repeat_no}}.txt' }", start: "\"at\"")));

            output.Value<string>().Should().Be("at 1 11 21 22 2 12 21 22");
            Directory.GetFiles(folder, "outside*").Select(Path.GetFileName).Should().BeEquivalentTo("outside 1.txt", "outside 2.txt");
        }

        [Fact]
        public void Http_AsksTheSameQuestionAgain()
        {
            var apis = new CannedApis().Reply("https://api.test/order/7", "{ \"status\": \"new\" }", "{ \"status\": \"ready\" }");
            var output = Output(Run("sequence:\n  - name: start\n    transform: { new_model_template: '{ \"id\": 7 }' }\n  - name: wait\n    repeat_until: '{{this_model.status == \"ready\"}}'\n    http:\n      url: 'https://api.test/order/{{model.id}}'\n      save: { filename: log.txt, is_append: true, content_template: '{{repeat_no}} {{this_model.status}} ' }\n", apis));

            ((string)output["status"]).Should().Be("ready");
            Read("log.txt").Should().Be("1 new 2 ready ");
            Read("run.dot").Should().Contain("http, 2 goes, ");
        }

        [Fact]
        public void Http_CanGoThroughPages_KeepingPartOfTheModel()
        {
            var apis = new CannedApis().Reply("https://api.test/7?page=1", "{ \"next\": 2 }").Reply("https://api.test/7?page=2", "{ \"next\": 3 }").Reply("https://api.test/7?page=3", "{ \"last\": true }");
            Output(Run("sequence:\n  - name: start\n    transform: { new_model_template: '{ \"id\": 7, \"page\": 1 }' }\n  - name: pages\n    repeat_until: '{{this_model.last}}'\n    repeat_model: '{{ {id: model.id, page: this_model.next} }}'\n    http: { url: 'https://api.test/{{model.id}}?page={{model.page}}' }\n", apis));

            apis.Requests.Should().Equal("https://api.test/7?page=1", "https://api.test/7?page=2", "https://api.test/7?page=3");
        }

        [Theory]
        [InlineData("transform: { new_model_template: '{{model * 2}}' }")]
        [InlineData("python: { code: 'result = model * 2' }")]
        public void OtherKinds_CanRepeatToo(string step)
        {
            Output(Run($"sequence:\n  - name: start\n    transform: {{ new_model_template: 1 }}\n  - name: double\n    repeat_until: '{{{{this_model > 10}}}}'\n{CarryOn}    {step}\n")).Value<int>().Should().Be(16);
        }

        [Fact]
        public void SuccessBreadcrumb_CanSayHowManyGoes()
            => Run("sequence:\n  - name: a\n    repeat_until: '{{repeat_no == 3}}'\n    success_breadcrumb: 'done in {{repeat_no}}'\n    transform: { new_model_template: 1 }\n").Progress.Should().Contain("done in 3");

        [Fact]
        public void Run_GetsEachGosModel()
        {
            var step = OperatingSystem.IsWindows() ? "{ exec: cmd, args: '/c echo {{model + 1}}' }" : "{ exec: echo, args: '{{model + 1}}' }";
            Output(Run($"sequence:\n  - name: start\n    transform: {{ new_model_template: 1 }}\n  - name: count\n    repeat_until: '{{{{this_model == 4}}}}'\n{CarryOn}    run: {step}\n")).Value<int>().Should().Be(4);
        }

        #endregion

        #region giving up, and failing

        [Fact]
        public void RepeatModel_ThatIsNull_Fails()
        {
            Write("side.yaml", AddOne);
            Run(Repeat("{{false}}", "    repeat_model: '{{this_modle}}'")).Error.Should().Contain("On go 1: 'again' can't have another go, because its repeat_model gave null: {{this_modle}}");
        }

        [Theory]
        [InlineData("", 100)]
        [InlineData("    max_repeats: 3\n", 3)]
        [InlineData("    max_repeats: 1\n", 1)]
        public void TooManyGoes_FailsTheStep_WithTheLastModel_AndNoRetry(string settings, int most)
        {
            Write("side.yaml", AddOne);
            var result = Run(Repeat("{{this_model < 0}}", CarryOn + settings + "    max_retries: 2\n    retry_type: fast-backoff"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll($"Still not true after {most} go{(most == 1 ? "" : "es")}", "repeat_until: {{this_model < 0}}", $"The last result: {most}");
            Regex.Matches(result.Progress, "add one - Started").Should().HaveCount(most);
            result.Progress.Should().NotContain("last - Started");
        }

        [Fact]
        public void TooManyGoes_CanCarryOn_AndStillSaves()
        {
            Write("side.yaml", AddOne);
            var result = Run("is_output_after_failure: true" + Repeat("{{false}}", CarryOn + "    max_repeats: 4\n    is_continue_on_failure: true", "      save: { filename: got to.txt }"));

            result.IsSuccess.Should().BeFalse();
            result.Output.Trim().Should().Be("4");
            Read("got to.txt").Should().Be("4");
        }

        [Fact]
        public void GoThatFails_HasItsOwnRetries_ThenFailsTheStep()
        {
            Write("side.yaml", "sequence:\n  - name: not two\n    check: { pass_template: '{{model != 2}}' }\n  - name: add one\n    transform: { new_model_template: '{{model + 1}}' }\n");
            var result = Run(Repeat("{{this_model == 9}}", CarryOn + "    max_retries: 1\n    retry_type: fast-backoff"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("On go 3: side.yaml failed. 'not two' failed");
            Regex.Matches(result.Progress, "not two - Started").Should().HaveCount(4);
            Regex.Matches(result.Progress, "add one - Started").Should().HaveCount(2);
        }

        [Theory]
        [InlineData("{{this_model}}", "it has to give true, false or blank, but gave '1'")]
        [InlineData("{{this_model.a.b}}", "Couldn't work out the repeat_until of 'again'")]
        public void RepeatUntil_ThatIsntAnAnswer_Fails(string until, string expected)
        {
            Write("side.yaml", AddOne);
            var result = Run(Repeat(until));

            result.Error.Should().ContainAll(expected, $"repeat_until: {until}");
            Regex.Matches(result.Progress, "add one - Started").Should().ContainSingle();
        }

        #endregion

        #region files

        private static string EachItem(string side) => $@"
sequence:
  - name: again
    is_fan_out: true
    fan_out_model: '{{{{[10, 20, 30]}}}}'
    fan_out_max_at_once: 3
    repeat_until: '{{{{repeat_no == 3}}}}'
    repeat_model: '{{{{this_model}}}}'
    recipe: {{ file: {side} }}
";

        [Fact]
        public void Files_AreReplacedByTheNextGo_OrAddedToInOrder()
        {
            Write("side.yaml", AddOne + "  - name: note\n    save: { filename: 'item {{fan_out_no}}.txt' }\n  - name: note all\n    save: { filename: all.txt, is_append: true, content_template: '{{model}} ' }\n  - name: note each\n    save: { filename: 'go {{fan_out_no}}-{{repeat_no}}.txt' }\n");
            Output(Run(EachItem("side.yaml")));

            Read("item 2.txt").Should().Be("23");
            Read("all.txt").Should().Be("11 12 13 21 22 23 31 32 33 ");
            Directory.GetFiles(folder, "go *.txt").Should().HaveCount(9);
        }

        [Fact]
        public void ItemsThatSaveToTheSameFile_StillClash()
        {
            Write("side.yaml", "sequence:\n  - name: note\n    save: { filename: same.txt }\n");
            Run(EachItem("side.yaml")).Error.Should().Contain("of a fan out has already saved to");
        }

        #endregion

        #region pictures

        private static int CountFrames(string page) => Regex.Matches(page, "<iframe class=\"side-run\"").Count;

        [Fact]
        public void Pictures_HaveOneStep_WithACount_AndOnlyTheLastFewGoes()
        {
            Write("side.yaml", AddOne);
            var diagram = Run(Repeat("{{this_model == 12}}")).Progress;

            Regex.Matches(diagram, "start->again:").Should().ContainSingle();
            diagram.Should().Contain("Ran side.yaml, 1 step").And.Contain("over again:12 goes\\nGo 10\\nRunning side.yaml");
            diagram.Should().NotContain("Go 9\\n", "a note for each go would be too many");
            Read("run.dot").Should().Contain("recipe, 12 goes, ").And.NotContain("step4");
            foreach (var page in new[] { Read("railway.html"), Read("run.html") })
            {
                page.Should().Contain("It had 12 goes. Only the last 3 are here");
                Regex.Matches(page, "<h3>Go ([0-9]+) of side.yaml</h3>").Select(go => go.Groups[1].Value).Should().Equal("12", "11", "10");
                CountFrames(page).Should().Be(3);
                page.Should().NotContain("<h3>Tries</h3>", "another go isn't a retry");
            }
        }

        [Fact]
        public void Pictures_OfOneGo_AndOfARetry_HaveOneFrame()
        {
            Write("side.yaml", "sequence:\n  - name: ask\n    http: { method: get, url: 'https://api.test/a' }\n  - name: is it up\n    check: { pass_template: '{{model != \"down\"}}' }\n");
            var apis = new CannedApis().Reply("https://api.test/a", "\"down\"", "5");
            Run(Repeat("{{this_model == 5}}", "    max_retries: 1\n    retry_type: fast-backoff"), apis).IsSuccess.Should().BeTrue();

            var page = Read("railway.html");
            page.Should().Contain("side.yaml, 2 steps, 1 go, 2 tries").And.NotContain("It had");
            CountFrames(page).Should().Be(1);
        }

        [Fact]
        public void DrawRecipe_SaysWhatItIsRepeatedUntil()
        {
            Write("side.yaml", AddOne);
            var diagram = Run(Repeat("{{this_model > 5}}"), change: options => options.IsDrawRecipe = true).Output.Replace("\r", "");

            diagram.Should().Contain("start->again:\nloop repeated until {{this_model > 5}}\nnote over again:recipe side.yaml, 1 step\nend\n");
            Read("run.dot").Should().Contain("repeated until {{this_model > 5}}");
            foreach (var page in new[] { Read("railway.html"), Read("run.html") })
                WebUtility.HtmlDecode(page).Should().Contain("recipe, side.yaml, 1 step, repeated until {{this_model > 5}}");
        }

        #endregion

        #region mistakes and hints

        [Theory]
        [InlineData("recipe: { file: side.yaml }\n    repeat_until: this_model.ready", "has a repeat_until of this_model.ready, which is only text")]
        [InlineData("recipe: { file: side.yaml }\n    repeat_until: '{{true}}'\n    max_repeats: 0", "has a max_repeats of 0. It must be at least 1")]
        [InlineData("recipe: { file: side.yaml }\n    repeat_until: '{{true}}'\n    repeat_wait_seconds: -1", "has a repeat_wait_seconds of -1")]
        [InlineData("recipe: { file: side.yaml }\n    repeat_model: '{{model}}'\n    max_repeats: 5\n    repeat_wait_seconds: 1", "has a repeat_model, max_repeats and repeat_wait_seconds, but no repeat_until")]
        [InlineData("recipe: { file: side.yaml }\n    repeat_until: '{{true'", "has a broken template in repeat_until")]
        [InlineData("fork: { file: side.yaml }\n    repeat_until: '{{true}}'", "is a fork with a repeat_until. Only http, run, transform, python, browser, recipe and ask steps can repeat")]
        [InlineData("check: { pass_template: true }\n    repeat_until: '{{true}}'", "is a check with a repeat_until")]
        public void Mistakes_StopTheRecipeBeforeItRuns(string step, string expected)
        {
            Write("side.yaml", AddOne);
            var result = Run($"sequence:\n  - name: again\n    {step}\n");

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Error.Should().Contain(expected);
        }

        [Theory]
        [InlineData("{{model.ready}}", true)]
        [InlineData("{{model.ready || this_model.ready}}", false)]
        [InlineData("{{model.end < date.now}}", false)]
        [InlineData("{{repeat_no == model}}", false)]
        [InlineData("{{this_model.ready}}", false)]
        public void Hint_IfTheAnswerCantChange(string until, bool isHint)
        {
            Write("side.yaml", AddOne);
            Write("main.yaml", Repeat(until, ""));
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = InFolder("main.yaml"), IsCheckRecipe = true });

            result.Error.Should().BeEmpty();
            if (isHint)
                result.Output.Should().Contain("'again' uses only model in repeat_until");
            else
                result.Output.Should().NotContain("Hints");
        }

        [Theory]
        [InlineData("{{model * 2}}", "", true)]
        [InlineData("{{model * 2}}", CarryOn, false)]
        [InlineData("{{repeat_no * model}}", "", false)]
        [InlineData("{{math.random 1 model}}", "", false)]
        public void Hint_IfATransformCantChange(string template, string settings, bool isHint)
        {
            Write("main.yaml", $"sequence:\n  - name: a\n    repeat_until: '{{{{this_model > 9}}}}'\n{settings}    transform: {{ new_model_template: '{template}' }}\n");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = InFolder("main.yaml"), IsCheckRecipe = true });

            result.Error.Should().BeEmpty();
            result.Output.Contains("'a' is a transform with a repeat_until but no repeat_model").Should().Be(isHint);
        }

        #endregion
    }
}
