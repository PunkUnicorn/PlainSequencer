using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// skip_if, which makes a step do nothing but pass on its model, and how a skipped step looks in the progress and pictures. These run whole recipes
    /// </summary>
    public class HttpSequencer_SkipIf : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_SkipIf() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string InFolder(string name) => Path.Combine(folder, name);

        private RecipeRunner.Result Run(string yaml, CannedApis apis = null, params string[] args)
        {
            File.WriteAllText(InFolder("recipe.yaml"), yaml);
            return RecipeRunner.Run(new CommandLineOptions
            {
                YamlFile = InFolder("recipe.yaml"),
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

        private static string Picture(string skipIf, string more = "") => $@"
run_id: r1
working_directory: '{{{{args.folder}}}}'
sequence:
  - name: find
    transform:
      new_model_template: '{{ ""total"": 0 }}'
    new_variables:
      - key: picture
        value: older
  - name: get picture
    skip_if: '{skipIf}'
{more}
    http:
      method: get
      url: https://api.test/picture
      save:
        filename: picture.json
    new_variables:
      - key: picture
        value: '{{{{this_model.picture}}}}'
  - name: last
    transform:
      new_model_template: '{{ ""model"": {{{{model | object.to_json}}}}, ""picture"": ""{{{{picture}}}}"", ""is_skipped"": {{{{prev_step.is_skipped}}}} }}'
";

        private static CannedApis Api() => new CannedApis().Reply("https://api.test/picture", "{ \"picture\": \"new\" }");

        [Fact]
        public void True_DoesNothing_AndPassesOnTheModel()
        {
            var api = Api();
            var output = Output(Run(Picture("{{model.total == 0}}"), api));

            api.Requests.Should().BeEmpty();
            File.Exists(InFolder("picture.json")).Should().BeFalse("its saves aren't done either");
            output["model"]["total"].Value<int>().Should().Be(0);
            output["picture"].Value<string>().Should().Be("older", "its new_variables aren't set");
            output["is_skipped"].Value<bool>().Should().BeTrue();
        }

        [Theory]
        [InlineData("{{model.total > 0}}")]
        [InlineData("false")]
        [InlineData("")]
        [InlineData("{{args.skip}}")]
        public void FalseOrBlank_RunsTheStep(string skipIf)
        {
            var api = Api();
            var output = Output(Run(Picture(skipIf), api, "skip="));

            api.Requests.Should().HaveCount(1);
            File.Exists(InFolder("picture.json")).Should().BeTrue();
            output["picture"].Value<string>().Should().Be("new");
            output["is_skipped"].Value<bool>().Should().BeFalse();
        }

        [Theory]
        [InlineData("{{model.total}}", "it has to give true, false or blank, but gave '0'")]
        [InlineData("{{model.gone.total}}", "skip_if: {{model.gone.total}}")]
        public void AnythingElse_FailsTheStep_WithoutARetry(string skipIf, string why)
        {
            var api = Api();
            var result = Run(Picture(skipIf, "    max_retries: 2"), api);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll("Couldn't work out the skip_if of 'get picture'", why);
            api.Requests.Should().BeEmpty();
            result.Progress.Should().ContainAll("r1 - get picture https://api.test/picture - Started", "r1 - get picture https://api.test/picture - Failed");
        }

        [Fact]
        public void WithoutBraces_IsAMistake_BeforeAnythingRuns()
        {
            var api = Api();
            var result = Run(Picture("model.total == 0"), api);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("'get picture' has a skip_if of model.total == 0, which is only text. Put it in braces, as in '{{model.total == 0}}'");
            result.Progress.Should().BeEmpty();
        }

        [Fact]
        public void FirstAndLastSteps_CanBeSkipped()
        {
            var output = Output(Run(@"
sequence:
  - name: first
    skip_if: true
    transform: { new_model_template: a }
  - name: middle
    transform: { new_model_template: '{{model}}b' }
  - name: last
    skip_if: '{{true}}'
    transform: { new_model_template: c }
"));
            output.Value<string>().Should().Be("b");
        }

        private const string FanOut = @"
run_id: r1
sequence:
  - name: list
    transform:
      new_model_template: '[1, 2, 3]'
  - name: times ten
    is_fan_out: true
    fan_out_max_at_once: 3
    skip_if: '{{model == 2}}'
    transform:
      new_model_template: '{{model * 10}}'
  - name: add one
    transform:
      new_model_template: '{{model + 1}}'
";

        [Fact]
        public void FanOut_SkipsOnlySomeItems_AndTheyStillCarryOn()
            => Output(Run(FanOut)).Values<int>().Should().Equal(11, 3, 31);

        [Fact]
        public void Progress_HasOneLineForASkippedStep()
        {
            var lines = Run(FanOut).Progress.Replace("\r", "").Split('\n');

            lines.Where(line => line.StartsWith("r1 - [2 of 3] times ten")).Should().Equal("r1 - [2 of 3] times ten - Skipped");
            lines.Should().Contain("r1 - [1 of 3] times ten - Success");
        }

        [Fact]
        public void Progress_CanHaveItsOwnSkipBreadcrumb()
            => Run(FanOut.Replace("    skip_if:", "    skip_breadcrumb: 'no need for {{model}}'\n    skip_if:")).Progress.Should().Contain("no need for 2").And.NotContain("times ten - Skipped");

        [Fact]
        public void Pictures_ShowASkippedStep()
        {
            var diagram = Run(FanOut).Progress.Replace("\r", "");

            diagram.Should().ContainAll("list-->times ten:2\n", "note over times ten://Fan out 2//\\nSkipped\n", "list->times ten:1\n");

            var dot = File.ReadAllText(InFolder("run.dot"));
            dot.Should().ContainAll("after 7 steps, 1 skipped", "[label=\"times ten\\n2 of 3, transform, skipped\", class=skipped,");
            dot.Split("class=skipped").Should().HaveCount(2);

            File.ReadAllText(InFolder("run.html")).Should().ContainAll("after 7 steps, 1 skipped", "2 of 3, transform, skipped</p><p>Skipped, because its skip_if was true.");
            var railway = File.ReadAllText(InFolder("railway.html"));
            railway.Should().ContainAll("<li class=\"stop skipped\">", "<span class=\"time\">Skipped</span>");
        }

        [Fact]
        public void DiagramOfAFail_ShowsTheSkippedStepBeforeIt()
        {
            var result = Run(@"
sequence:
  - name: one
    transform: { new_model_template: 1 }
  - name: two
    skip_if: '{{model == 1}}'
    transform: { new_model_template: 2 }
  - name: three
    check: { pass_template: false }
");
            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll("one-->two:", "two-xthree:");
        }
    }
}
