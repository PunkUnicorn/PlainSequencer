using FluentAssertions;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Linq;
using System.Net;
using Xunit;

namespace TestsOpen
{
    /// <summary>--draw-recipe, which draws a recipe without running it</summary>
    public class HttpSequencer_Shape : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Shape() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string InFolder(string name) => Path.Combine(folder, name);

        private string Read(string name) => File.ReadAllText(InFolder(name));

        private const string Side = @"
sequence:
  - name: inner
    transform: { new_model_template: '1' }
  - name: innermost
    save: { filename: inner.txt }
";

        /// <summary>It would fail at once if it was run, as there is nothing at api.test</summary>
        private const string Everything = @"
name: 'about {{args.city}}'
sequence:
  - name: find
    display_icon: 📍
    display_title: 'finding {{args.city}}'
    http: { method: get, url: 'https://api.test/{{args.city}}' }
  - name: log
    fork: { file: side.yaml }
  - name: places
    is_fan_out: true
    fan_out_model: '{{model.places}}'
    skip_if: '{{model.is_shut}}'
    max_retries: 2
    transform: { new_model_template: '{{model}}' }
  - name: tidy
    is_display_off: true
    transform: { new_model_template: '{{model}}' }
  - name: photos
    recipe: { file: side.yaml }
  - name: each photo
    is_fan_out: true
    save: { filename: 'photo {{fan_out_no}}.txt' }
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: report
      save: { filename: failed.txt }
    - name: tell
      fork: { file: side.yaml }
";

        private RecipeRunner.Result Shape(string yaml, Action<CommandLineOptions> change = null, CannedApis apis = null)
        {
            File.WriteAllText(InFolder("main.yaml"), yaml);
            File.WriteAllText(InFolder("side.yaml"), Side);
            var options = new CommandLineOptions
            {
                YamlFile = InFolder("main.yaml"),
                IsDrawRecipe = true,
                Args = new[] { "city=Leeds" },
                HtmlFile = InFolder("railway.html"),
                GraphFiles = new[] { InFolder("run.dot"), InFolder("run.html") }
            };
            change?.Invoke(options);
            return RecipeRunner.Run(options, apis ?? new CannedApis());
        }

        private static string[] Lines(string text) => text.Split('\n').Select(line => line.Trim()).Where(line => line != "").ToArray();

        [Fact]
        public void NothingIsRun()
        {
            var apis = new CannedApis();
            var result = Shape(Everything, apis: apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            apis.Requests.Should().BeEmpty();
            Directory.GetFiles(folder).Select(Path.GetFileName).Should().BeEquivalentTo("main.yaml", "side.yaml", "railway.html", "run.dot", "run.html");
        }

        [Fact]
        public void TheSequenceDiagram_IsTheOutput()
        {
            Lines(Shape(Everything).Output).Should().Equal(
                "title about Leeds",
                "participant \"📍 find\" as find",
                "participant log",
                "participant places",
                "participant photos",
                "participant each photo",
                "participant report",
                "participant tell",
                "participant Result",
                "note over find:http",
                "find->>log:",
                "note over log:fork side.yaml, 2 steps",
                "loop for each of {{model.places}}",
                "opt skipped if {{model.is_shut}}",
                "find->places:",
                "note over places:transform",
                "end",
                "places->photos:",
                "note over photos:recipe side.yaml, 2 steps",
                "loop for each of {{model}}",
                "photos->each photo:",
                "note over each photo:save",
                "end",
                "end",
                "each photo->Result:",
                "group Fail hole",
                "note over report:save",
                "report->>tell:",
                "note over tell:fork side.yaml, 2 steps",
                "end");
        }

        [Fact]
        public void TheGraph_SaysWhatIsInTheRecipe()
        {
            Shape(Everything).Error.Should().BeEmpty();
            var notation = Read("run.dot");

            notation.Should().Contain(@"label=""about Leeds\nThe recipe's shape, before it runs. 6 steps, 1 not drawn""")
                .And.Contain(@"step1 [label=""📍 find\nhttp""]")
                .And.Contain(@"step3 [label=""places\ntransform\nfor each of {{model.places}}\nskipped if {{model.is_shut}}""]")
                .And.Contain(@"step3 -> step5 [label=""""]")
                .And.Contain(@"step6 -> result")
                .And.Contain("subgraph cluster_fail_hole")
                .And.NotContain("step6 -> step7").And.NotContain("step2 ->").And.NotContain(" ms");
        }

        [Theory]
        [InlineData("railway.html")]
        [InlineData("run.html")]
        public void ThePages_HaveSettingsInsteadOfData(string page)
        {
            Shape(Everything).Error.Should().BeEmpty();
            var html = WebUtility.HtmlDecode(Read(page));

            html.Should().Contain("The recipe's shape, before it runs. 6 steps, 1 not drawn")
                .And.Contain("for each of {{model.places}}").And.Contain("skipped if {{model.is_shut}}")
                .And.Contain("\"url\": \"https://api.test/{{args.city}}\"").And.Contain("\"max_retries\": 2")
                .And.Contain("The shape of side.yaml").And.Contain("innermost")
                .And.NotContain("Succeeded in").And.NotContain("<h3>Given</h3>").And.NotContain("finding Leeds")
                // A setting that isn't in the recipe
                .And.NotContain("\"breadcrumb\"").And.NotContain("\"fan_out_max_at_once\"");
        }

        [Fact]
        public void EveryMistake_IsStillFound()
        {
            var result = Shape("sequence:\n  - name: nothing to do\n  - name: gone\n    recipe: { file: gone.yaml }\n");
            result.IsSuccess.Should().BeFalse();
            result.Output.Should().BeEmpty();
            result.Error.Should().Contain("nothing to do");
            File.Exists(InFolder("run.dot")).Should().BeFalse();

            Shape("sequence:\n  - name: gone\n    recipe: { file: gone.yaml }\n").Error.Should().Contain("gone.yaml");
        }

        [Fact]
        public void WithLive_IsAMistake()
        {
            var result = Shape(Everything, options => options.Live = "18080");
            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("--live can't be used with --draw-recipe");
        }

        [Fact]
        public void AForm_IsShown_WithoutTheSettingsItsEntriesLeaveOut()
        {
            Shape(@"
sequence:
  - name: send
    http: { url: x, method: post, form: [ { key: photo, file: cat.jpg } ] }
").Error.Should().BeEmpty();

            WebUtility.HtmlDecode(Read("run.html")).Should().Contain("\"cat.jpg\"").And.NotContain("\"filename\"");
        }

        [Fact]
        public void HiddenText_AndWhatABrowserTypes_ArentShown()
        {
            Shape(@"
name: '{{args.api_key}}'
sequence:
  - name: sign in
    browser:
      url: https://shop.test/
      actions:
        - fill: { selector: '#user', text: 'typed-by-hand' }
        - fill: { selector: '#password', text: '{{args.city}}' }
", options => options.Args = new[] { "api_key=my-token" }).Error.Should().BeEmpty();

            foreach (var page in new[] { "railway.html", "run.html" })
            {
                var html = WebUtility.HtmlDecode(Read(page));
                html.Should().NotContain("my-token").And.NotContain("typed-by-hand");
                html.Should().Contain("not shown, as it could be a password").And.Contain("{{args.city}}");
            }
        }
    }
}
