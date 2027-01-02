using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Options;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;

namespace TestsOpen
{
    /// <summary>--check-recipe, which finds a recipe's mistakes without running it, and gives hints for what works but might not be meant</summary>
    public class HttpSequencer_CheckRecipe : IDisposable
    {
        private const string NoMistakes = "No mistakes found. Only running the recipe can show whether it works";

        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_CheckRecipe() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string WriteFile(string name, string contents)
        {
            var filename = Path.Combine(folder, name);
            File.WriteAllText(filename, contents);
            return filename;
        }

        private RecipeRunner.Result Check(string yaml, Action<CommandLineOptions> change = null, CannedApis apis = null)
        {
            var options = new CommandLineOptions { YamlFile = WriteFile("main.yaml", yaml), IsCheckRecipe = true, Args = Array.Empty<string>() };
            change?.Invoke(options);
            return RecipeRunner.Run(options, apis ?? new CannedApis());
        }

        private static string[] Lines(string text) => text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        private void ShouldHint(string yaml, params string[] hints)
        {
            var result = Check(yaml);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue("a hint isn't a mistake");
            Lines(result.Output).Should().Equal(hints.Length == 0
                ? new[] { NoMistakes }
                : new[] { NoMistakes, "Hints, for what might not be meant:" }.Concat(hints.Select(hint => $"  {hint}")));
        }

        private static string Transform(string template, string more = "")
            => $"sequence:\n  - name: a\n{more}    transform:\n      new_model_template: |\n        {template.Replace("\r", "").Replace("\n", "\n        ")}\n";

        [Fact]
        public void NothingIsRun()
        {
            var apis = new CannedApis();
            var result = Check(@"
working_directory: '{{start_directory}}'
sequence:
  - name: ask
    http: { url: 'https://api.test/' }
  - name: keep
    save: { filename: kept.txt }
", apis: apis);

            result.IsSuccess.Should().BeTrue();
            result.Output.Trim().Should().Be(NoMistakes);
            result.Progress.Should().BeEmpty();
            apis.Requests.Should().BeEmpty();
            Directory.GetFiles(folder).Should().ContainSingle();
        }

        [Fact]
        public void Mistakes_AreErrors_AndTheHintsAreStillGiven()
        {
            var result = Check("sequence:\n  - name: a\n    check: { pass_template: '{{if x' }\n  - name: b\n    recipe: { file: gone.yaml }\n  - name: c\n    save: { filename: '{{modle}}' }\n");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("'a' has a broken template in check.pass_template").And.Contain("gone.yaml, which isn't there");
            Lines(result.Output).Should().Equal("Hints, for what might not be meant:",
                "  'c' uses modle in save.filename, but nothing in the recipe has that name, so it's always blank");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NoSteps_IsAMistake(bool isCheckRecipe)
        {
            var result = Check("name: nothing\n", options => options.IsCheckRecipe = isCheckRecipe);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("The recipe has no steps");
        }

        [Fact]
        public void NormalRuns_HaveNoHints()
        {
            var result = Check(Transform("{{modle}}1"), options => options.IsCheckRecipe = false);

            result.IsSuccess.Should().BeTrue();
            (result.Error + result.Output + result.Progress).Should().NotContain("nothing in the recipe has that name").And.NotContain("Hints");
        }

        [Fact]
        public void NamesThatASettingDoesntHave()
            => ShouldHint(@"
name: '{{model}} {{run_id}}'
run_id: '{{run_id}}'
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tell
      save: { filename: '{{this_model}}' }
sequence:
  - name: a
    display_title: '{{this_model}}'
    http: { url: '{{response}}{{read}}', breadcrumb: '{{breadcrumb}}', save: { filename: '{{read}}' } }
  - name: b
    browser: { url: '{{read.x}}' }
    new_variables: [ { key: x, value: '{{response.status_code}}' } ]
",
                "The recipe uses run_id in run_id, which doesn't have it, so it's always blank there",
                "The recipe uses model in name, which doesn't have it, so it's always blank there",
                "'a' uses this_model in display_title, which doesn't have it, so it's always blank there",
                "'a' uses breadcrumb in http.breadcrumb, which doesn't have it, so it's always blank there",
                "'a' uses response in http.url, which doesn't have it, so it's always blank there",
                "'a' uses read in http.url, which doesn't have it, so it's always blank there",
                "'a' uses read in http.save.filename, which doesn't have it, so it's always blank there",
                "'b' uses read in browser.url, which doesn't have it, so it's always blank there",
                "'b' uses response in new_variables[0].value, which doesn't have it, so it's always blank there",
                "'tell' in the fail hole uses this_model in save.filename, which doesn't have it, so it's always blank there");

        [Fact]
        public void NamesThatNothingHas()
            => ShouldHint(Transform("{{modle.x}}{{for cat in cats; cat; end}}"),
                "'a' uses modle in transform.new_model_template, but nothing in the recipe has that name, so it's always blank",
                "'a' uses cats in transform.new_model_template, but nothing in the recipe has that name, so it's always blank");

        [Fact]
        public void AVariableWhoseNameIsATemplate_CouldBeAnyName()
            => ShouldHint(Transform("{{anything}}", "    new_variables: [ { key: '{{model.name}}', value: 1 } ]\n"));

        [Fact]
        public void AMissingBrace()
            => ShouldHint(Transform("{\"a\": \"{ model.x | string.upcase }}\"}"),
                "'a' has { model.x | string.upcase }} in transform.new_model_template, which is only text. It needs another { at the start to be a template");

        [Fact]
        public void ABrokenTitle()
            => ShouldHint(Transform("1", "    display_title: '{{model'\n"),
                "'a' has a broken template in display_title, so its default is used instead. It's at line 1, column 1: this {{ has no }} to end it, or has a quote inside it that isn't closed");

        [Fact]
        public void SettingsThatAreIgnored()
            => ShouldHint(@"
sequence:
  - name: a
    is_fan_out: false
    fan_out_model: '{{model.x}}'
    http: { url: x, body: y }
  - name: b
    is_fan_out: false
    fan_out_model: '{{model.x}}'
    fan_out_max_at_once: 2
    http: { url: x, body: y, method: get }
  - name: c
    http: { url: x, form: [ { key: y, file: z } ] }
",
                "'a' has is_fan_out: false, so its fan_out_model is ignored",
                "'a' has an http body but no method, so it's sent as a get. To send it as a post, add method: post",
                "'b' has is_fan_out: false, so its fan_out_model and fan_out_max_at_once are ignored",
                "'c' has an http form but no method, so it's sent as a get. To send it as a post, add method: post");

        [Fact]
        public void AVariableNamedAfterScribansOwn()
            => ShouldHint("sequence:\n  - name: a\n    load: { text: a.txt, variable_name: string }\n    new_variables: [ { key: date, value: 1 } ]\n",
                "'a' has a variable called date, which replaces Scriban's own date in later steps",
                "'a' has a variable called string, which replaces Scriban's own string in later steps");

        [Fact]
        public void OtherRecipes_AreCheckedToo_AndForArgsTheyArentGiven()
        {
            WriteFile("side.yaml", @"
run_id: '{{args.run}}'
sequence:
  - name: in
    skip_if: '{{args.skip}}'
    display_title: '{{args.title}}'
    transform: { new_model_template: '{{args.a}}{{args.b}}{{args.c}}{{args.d ?? 1}}{{if args.e}}{{args.e}}{{end}}{{args.f ? args.f : 1}}{{mine}}' }
");
            // A variable of the main recipe's isn't in the other one
            ShouldHint(@"
sequence:
  - name: a
    recipe: { file: side.yaml, args: [ { key: a, value: 1 } ] }
    new_variables: [ { key: mine, value: 1 } ]
  - name: b
    fork: { file: side.yaml, args: [ { key: a, value: 1 }, { key: b, value: 1 }, { key: c, value: 1 } ] }
",
                "'a' doesn't give side.yaml a value for args.b and args.c, so they're blank there",
                "In side.yaml: 'in' uses mine in transform.new_model_template, but nothing in the recipe has that name, so it's always blank");
        }

        [Fact]
        public void AFailHoleThatIsTurnedOff()
            => ShouldHint("fail_hole:\n  is_fail_to_sequence: false\n  sequence: [ { name: tell, save: { filename: a } } ]\n" + Transform("1"),
                "The fail_hole has is_fail_to_sequence: false, so its sequence is ignored");

        /// <summary>None of this deserves a hint. Add anything that wrongly gets one</summary>
        private const string FineRecipe = @"
name: '{{args.city}} {{run_id}}'
working_directory: 'out/{{run_id}}'
command_directory: '{{working_directory}}'
fail_hole:
  stderr_template: '{{step.name}}{{loaded}}'
sequence:
  - name: a
    load: { csv: x.csv }
  - name: b
    load: { json: x.json, variable_name: loaded }
  - name: c
    display_title: '{{breadcrumb}}'
    display_image: '{{this_model.x}}{{model}}'
    success_breadcrumb: '{{breadcrumb}} {{step.action_result}}'
    http:
      url: '{{args.url}}'
      body: '{""a"":{""model"":1}, ""b"":{""c"":{{model.x}}}} {model: 1}} {{ ""{model}}"" }}'
      method: post
      saves: [ { filename: '{{response.status_code}}{{this_model.x}}' } ]
      expect_status: [ 4xx, '{{model.x}}' ]
    repeat_until: '{{response.status == 404}}'
    repeat_model: '{{response.headers}}{{this_model}}'
    new_variables: [ { key: x, value: '{{this_model}}{{response.status}}' }, { key: y, value: '{{x}}' } ]
  - name: d
    browser: { url: '{{y}}', actions: [ { click: '{{read.x}}' } ], save: { filename: '{{read.x}}{{this_model.x}}' } }
  - name: e
    transform:
      new_model_template: |
        {{ func f(x1, y1)
             ret x1 + y1
           end
           func g
             ret $0
           end
           add(a1, b1) = a1 + b1
           f 1 2; g 1; add 1 2
           for i in 1..3 limit:2; i; for.index; for.last; end
           for p in csv; p.key; end
           tablerow t in model; t; tablerow.index; end
           capture z; 'a'; end; z
           q = {nme: 1, other: model.v}; q.nme
           while q.nme < 0; while.index; end
           case model.x; when 1, 2; 'a'; else; 'b'; end
           [1,2] | array.each @(do; ret $0 + 1; end)
           [1,2] | array.each @g
           date.now.year; empty; model.a?.b; model[""x""]; !model.y; null; true; this[""model""]
           n = 1; n += 2; n++; h = @string.upcase
           object.format 5 format:""x"" culture:""en""
           $loc = 5; $loc
        }}
  - name: f
    transform: { new_model_template: '{{with model; anything; end}}' }
";

        [Fact]
        public void WhatIsFine_HasNoHints() => ShouldHint(FineRecipe);

        [Theory]
        [InlineData("test1.yml")]
        [InlineData("test2.yaml")]
        [InlineData("test3.yaml")]
        [InlineData("test3-colleague.yaml")]
        [InlineData("test4.yaml")]
        [InlineData("test4-album.yaml")]
        [InlineData("test5.yaml")]
        [InlineData("test5-acts.yaml")]
        [InlineData("test5-heckler.yaml")]
        [InlineData("test6.yaml")]
        public void OurOwnRecipes_HaveNoHints(string name)
        {
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = Path.Combine(AppContext.BaseDirectory, name), IsCheckRecipe = true, Args = Array.Empty<string>() }, new CannedApis());

            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be(NoMistakes);
        }

        [Fact]
        public void OptionsForARun_AreMistakes()
        {
            void ShouldRefuse(Action<CommandLineOptions> change, string why)
            {
                var result = Check(FineRecipe, change);
                result.IsSuccess.Should().BeFalse();
                result.Output.Should().BeEmpty();
                result.Error.Should().Contain($"--check-recipe can't be used with {why}");
            }

            ShouldRefuse(options => options.IsDrawRecipe = true, "--draw-recipe");
            ShouldRefuse(options => options.Live = "18080", "--live");
            ShouldRefuse(options => options.HtmlFile = Path.Combine(folder, "run.html"), "--html-file");
            ShouldRefuse(options => options.GraphFiles = new[] { Path.Combine(folder, "run.svg") }, "--html-file or --graph-file");
            Directory.GetFiles(folder).Should().ContainSingle();
        }

        [Theory]
        [InlineData("main.yaml", "sequence:\n  - name: a\n    save: { filename: '{{modle}}' }\n", 0, "'a' uses modle", "")]
        [InlineData("main.yaml", "sequence:\n  - name: a\n", 1, "", "nothing to do")]
        [InlineData("main.json", "{ \"sequence\" ", 1, "", "Couldn't load the recipe")]
        public void CommandLine_ExitCode_AndWhereItGoes(string name, string contents, int exitCode, string stdOut, string stdErr)
        {
            var progressFile = WriteFile("progress.txt", "from the last run");
            using var process = Process.Start(new ProcessStartInfo("dotnet",
                $"\"{typeof(Program).Assembly.Location}\" {(name.EndsWith("json") ? "--json" : "--yaml")} \"{WriteFile(name, contents)}\" --check-recipe --progress-file \"{progressFile}\"")
            {
                RedirectStandardOutput = true, RedirectStandardError = true
            });
            var readStdOut = process.StandardOutput.ReadToEndAsync();
            var readStdErr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            process.ExitCode.Should().Be(exitCode);
            (stdOut == "" ? readStdOut.Result == "" : readStdOut.Result.Contains(stdOut)).Should().BeTrue(readStdOut.Result);
            (stdErr == "" ? readStdErr == "" : readStdErr.Contains(stdErr)).Should().BeTrue(readStdErr);
            File.ReadAllText(progressFile).Should().Be("from the last run");
        }
    }
}
