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
    /// repeat_until, max_repeats and repeat_wait_seconds, which run another recipe again until something is true. These run whole recipes. HttpSequencer_LivePage.cs has the one for --live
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

        /// <param name="settings">Of the recipe step's recipe</param>
        /// <param name="more">Of the step itself</param>
        private static string Repeat(string until, string settings = "", string more = "", string start = "0") => $@"
sequence:
  - name: start
    transform: {{ new_model_template: '{start}' }}
  - name: again
{more}
    recipe:
      file: side.yaml
      repeat_until: '{until}'
{settings}
  - name: last
    transform: {{ new_model_template: '{{{{model | object.to_json}}}}' }}
";

        #region going round

        [Fact]
        public void EachGo_GetsTheLastOnesResult_UntilItsTrue()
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
            var output = Output(Run(Repeat("{{this_model.is_ready}}", "      args: [ { key: id, value: '{{model + 7}}' } ]"), apis));

            ((bool)output["is_ready"]).Should().BeTrue();
            apis.Requests.Should().HaveCount(3, "the args are the same each time, even though the model isn't");
        }

        [Fact]
        public void Wait_IsBetweenGoes()
        {
            Write("side.yaml", AddOne);
            var time = Stopwatch.StartNew();
            Output(Run(Repeat("{{this_model == 2}}", "      repeat_wait_seconds: 1")));

            time.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(0.9));
        }

        [Fact]
        public void RepeatNo_IsInTheOtherRecipe_AndAnyItRuns_AndTheRepeatUntil()
        {
            Write("inner.yaml", "sequence:\n  - name: in\n    transform: { is_new_model_plain_text: true, new_model_template: '{{model}} {{repeat_no + 10}}' }\n");
            Write("inner repeat.yaml", "sequence:\n  - name: in\n    transform: { is_new_model_plain_text: true, new_model_template: '{{model}} {{repeat_no + 20}}' }\n");
            Write("side.yaml", "sequence:\n  - name: out\n    transform: { is_new_model_plain_text: true, new_model_template: '{{model}} {{repeat_no}}' }\n  - name: a\n    recipe: { file: inner.yaml }\n  - name: b\n    recipe: { file: inner repeat.yaml, repeat_until: '{{repeat_no == 2}}' }\n");
            var output = Output(Run(Repeat("{{repeat_no == 2}}", "      save: { filename: 'outside {{repeat_no}}.txt' }", start: "\"at\"")));

            output.Value<string>().Should().Be("at 1 11 21 22 2 12 21 22");
            File.Exists(InFolder("outside 0.txt")).Should().BeTrue("the step itself isn't being repeated");
        }

        #endregion

        #region giving up, and failing

        [Theory]
        [InlineData("", 100)]
        [InlineData("      max_repeats: 3", 3)]
        [InlineData("      max_repeats: 1", 1)]
        public void TooManyGoes_FailsTheStep_WithTheLastModel_AndNoRetry(string settings, int most)
        {
            Write("side.yaml", AddOne);
            var result = Run(Repeat("{{this_model < 0}}", settings, "    max_retries: 2\n    retry_type: fast-backoff"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll($"Still not true after {most} go{(most == 1 ? "" : "es")} of side.yaml", "repeat_until: {{this_model < 0}}", $"The last model: {most}");
            Regex.Matches(result.Progress, "add one - Started").Should().HaveCount(most);
            result.Progress.Should().NotContain("last - Started");
        }

        [Fact]
        public void TooManyGoes_CanCarryOn_AndStillSaves()
        {
            Write("side.yaml", AddOne);
            var result = Run("is_output_after_failure: true" + Repeat("{{false}}", "      max_repeats: 4\n      save: { filename: got to.txt }", "    is_continue_on_failure: true"));

            result.IsSuccess.Should().BeFalse();
            result.Output.Trim().Should().Be("4");
            Read("got to.txt").Should().Be("4");
        }

        [Fact]
        public void GoThatFails_IsntRepeated_AndARetryStartsAgain()
        {
            Write("side.yaml", "sequence:\n  - name: not two\n    check: { pass_template: '{{model != 2}}' }\n  - name: add one\n    transform: { new_model_template: '{{model + 1}}' }\n");
            var result = Run(Repeat("{{this_model == 9}}", more: "    max_retries: 1\n    retry_type: fast-backoff"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("side.yaml failed on go 3. 'not two' failed");
            Regex.Matches(result.Progress, "not two - Started").Should().HaveCount(6);
            Regex.Matches(result.Progress, "add one - Started").Should().HaveCount(4);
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
    recipe: {{ file: {side}, repeat_until: '{{{{repeat_no == 3}}}}' }}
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
            diagram.Should().Contain("Ran side.yaml, 12 goes, the last with 1 step");
            Regex.Matches(diagram, "over again:Running side.yaml").Should().ContainSingle("a note for each go would be too many");
            Read("run.dot").Should().Contain("side.yaml, 12 goes, the last with 1 step").And.NotContain("step4");
            foreach (var page in new[] { Read("railway.html"), Read("run.html") })
            {
                page.Should().Contain("It had 12 goes. These are the last 3, with the latest first");
                Regex.Matches(page, "<h3>Go ([0-9]+) of side.yaml</h3>").Select(go => go.Groups[1].Value).Should().Equal("12", "11", "10");
                CountFrames(page).Should().Be(3);
                page.Should().NotContain("<h3>Tries</h3>", "another go isn't a retry");
            }
        }

        [Fact]
        public void Pictures_OfOneGo_AndOfARetry_HaveNoneLeftOver()
        {
            Write("side.yaml", "sequence:\n  - name: ask\n    http: { method: get, url: 'https://api.test/a' }\n  - name: is it up\n    check: { pass_template: '{{model != \"down\"}}' }\n");
            var apis = new CannedApis().Reply("https://api.test/a", "1", "1", "\"down\"", "5");
            Run(Repeat("{{this_model == 5}}", more: "    max_retries: 1\n    retry_type: fast-backoff"), apis).IsSuccess.Should().BeTrue();

            var page = Read("railway.html");
            page.Should().Contain("side.yaml, 1 go with 2 steps").And.NotContain("It had");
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
        [InlineData("recipe: { file: side.yaml, repeat_until: 'this_model.ready' }", "has a repeat_until of this_model.ready, which is only text")]
        [InlineData("recipe: { file: side.yaml, repeat_until: '{{true}}', max_repeats: 0 }", "has a max_repeats of 0. It must be at least 1")]
        [InlineData("recipe: { file: side.yaml, repeat_until: '{{true}}', repeat_wait_seconds: -1 }", "has a repeat_wait_seconds of -1")]
        [InlineData("recipe: { file: side.yaml, max_repeats: 5, repeat_wait_seconds: 1 }", "has a max_repeats and repeat_wait_seconds, but no repeat_until")]
        [InlineData("recipe: { file: side.yaml, repeat_until: '{{true' }", "has a broken template in recipe.repeat_until")]
        [InlineData("fork: { file: side.yaml, repeat_until: '{{true}}' }", "sequence[0].fork.repeat_until")]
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
            Write("main.yaml", Repeat(until));
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = InFolder("main.yaml"), IsCheckRecipe = true });

            result.Error.Should().BeEmpty();
            if (isHint)
                result.Output.Should().Contain("'again' uses only model in recipe.repeat_until");
            else
                result.Output.Should().NotContain("Hints");
        }

        #endregion
    }
}
