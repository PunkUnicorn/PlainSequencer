using FluentAssertions;
using Newtonsoft.Json;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceRecipeLoader;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// new_variables, this_model, retry_type, the recipe's working_directory and command_directory, what fails a command, and unknown settings. These run whole recipes.
    /// </summary>
    public class HttpSequencer_RecipeSettings : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_RecipeSettings() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private RecipeRunner.Result RunYaml(string yaml, params string[] args) => RunYaml(yaml, null, args);

        private RecipeRunner.Result RunYaml(string yaml, CannedApis apis, params string[] args)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = args.Append($"folder={folder.Replace('\\', '/')}") }, apis);
        }

        private static string Text(RecipeRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            return JsonConvert.DeserializeObject<string>(result.Output);
        }

        private const string Data = @"
sequence:
  - name: first
    transform:
      new_model_template: '{ ""list"": [ { ""name"": ""a"" }, { ""name"": ""b"" } ], ""number"": 7, ""code"": ""00123"" }'
    new_variables:";

        private static string Then(string template) => $@"
  - name: middle
    transform:
      new_model_template: '{{""gone"": true}}'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{template}'
";

        #region unknown settings

        [Theory]
        [InlineData("runid: a\nsequence:\n  - name: one\n    transform:\n      new_model_template: a\n", "  runid")]
        [InlineData("sequence:\n  - name: one\n    max_retrys: 2\n    transform:\n      new_model_template: a\n", "  sequence[0].max_retrys (in step 'one')")]
        [InlineData("sequence:\n  - name: one\n    transform:\n      template: a\n", "  sequence[0].transform.template (in step 'one')")]
        [InlineData("sequence:\n  - name: one\n    transform:\n      new_model_template: a\n      saves:\n        - file: a.txt\n", "  sequence[0].transform.saves[0].file (in step 'one')")]
        [InlineData("sequence:\n  - name: one\n    transform:\n      new_model_template: a\n    new_variables:\n      - key: a\n        val: b\n", "  sequence[0].new_variables[0].val (in step 'one')")]
        [InlineData("fail_hole:\n  sequence:\n    - name: oops\n      sav:\n        filename: a.txt\nsequence:\n  - name: one\n    transform:\n      new_model_template: a\n", "  fail_hole.sequence[0].sav (in step 'oops')")]
        public void UnknownSettings_AreAnError(string yaml, string expected)
        {
            var result = RunYaml(yaml);

            result.IsSuccess.Should().BeFalse();
            result.Output.Should().BeEmpty();
            result.Error.Replace("\r", "").TrimEnd('\n').Should().Be($"Unknown settings in the recipe:\n{expected}");
        }

        [Fact]
        public void UnknownSettings_AreAllListed()
        {
            var result = RunYaml("first: 1\nsequence:\n  - name: one\n    second: 2\n    transform:\n      new_model_template: a\n      third: 3\n");

            result.Error.Should().ContainAll("first", "second", "third");
        }

        [Fact]
        public void UnknownSettings_AreAnErrorInJson()
        {
            var filename = Path.Combine(folder, "recipe.json");
            File.WriteAllText(filename, @"{ ""sequence"": [ { ""name"": ""one"", ""transfrom"": { ""new_model_template"": ""a"" } } ] }");

            var result = RecipeRunner.Run(new CommandLineOptions { JsonFile = filename });

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("sequence[0].transfrom (in step 'one')");
        }

        [Theory]
        [InlineData("sequence:\n  - name: one\n    transfrom: a\n")]
        [InlineData("{ \"sequence\": [ { \"name\": \"one\", \"transfrom\": \"a\" } ] }")]
        public void UnknownSettings_AreAnErrorFromStdIn(string contents)
        {
            Action load = () => new LoadRecipe().ConvertUnknownContents(contents);

            load.Should().Throw<UnknownSettingsException>().WithMessage("*sequence[0].transfrom (in step 'one')*");
        }

        private const string NameIsTaken = "which is the name of something that templates already have. Call it something else";
        private const string Kinds = "http, run, check, load, transform, save, python, browser, recipe, fork, ask. Without one, it needs is_fan_out or new_variables";

        [Theory]
        [InlineData("  - name: a\n    http: { url: x }\n    load: { csv: x }", "'a' has http and load. A step can only be one kind, so make each a step of its own")]
        [InlineData("  - name: a\n    run: { exec: x }\n    python: { code: x }\n    check: { pass_template: x }", "'a' has run, check and python. A step can only be one kind, so make each a step of its own")]
        [InlineData("  - name: a\n    http: { url: x }\n    save: { filename: x }", "'a' has http and save. A step can only be one kind, so make each a step of its own. To save the result of the http, put the save inside it")]
        [InlineData("  - name: a\n    load: { csv: x, binary: x }", "'a' has a load with csv and binary. A load can only be of one file, so make each a step of its own")]
        [InlineData("  - name: a\n    load: { csv: x, json: x, text: x }", "'a' has a load with csv, json and text. A load can only be of one file, so make each a step of its own")]
        [InlineData("  - name: a", "'a' has nothing to do. It needs one of " + Kinds)]
        [InlineData("  - max_retries: 1", "Step 1 has nothing to do. It needs one of " + Kinds)]
        [InlineData("  - name: a\n    http:", "'a' has nothing to do. It needs one of " + Kinds)]
        [InlineData("  - name: a\n    new_variables: []", "'a' has nothing to do. It needs one of " + Kinds)]
        [InlineData("  - name: a\n    fan_out_model: '{{[1]}}'", "'a' has a fan_out_model, but not is_fan_out: true")]
        [InlineData("  - name: a\n    is_fan_out: true\n    repeat_until: '{{true}}'", "'a' has no kind, with a repeat_until. Only http, run, transform, python, browser, recipe and ask steps can repeat")]
        [InlineData("  - name: a\n    transform: { new_model_template: x }\n    new_variables: [ { key: ' step ', value: x } ]", "'a' has a variable called step, " + NameIsTaken)]
        [InlineData("  - name: a\n    load: { csv: x, variable_name: model }", "'a' has a variable called model, " + NameIsTaken)]
        public void Clashes_AreAnError(string steps, string expected)
        {
            var result = RunYaml($"sequence:\n{steps}\n");

            result.IsSuccess.Should().BeFalse();
            result.Output.Should().BeEmpty();
            result.Progress.Should().BeEmpty();
            result.Error.Replace("\r", "").TrimEnd('\n').Should().Be($"Mistakes in the recipe:\n  {expected}");
        }

        [Fact]
        public void BrowserChannel_ClashesWithBrowserExecutablePath_UnlessOneIsBlank()
        {
            const string steps = "sequence:\n  - name: a\n    transform: { is_new_model_plain_text: true, new_model_template: hello }\n";

            var result = RunYaml($"browser_channel: chrome\nbrowser_executable_path: /a/browser\n{steps}");
            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Error.Should().Contain("Mistakes in the recipe").And.Contain("The recipe has browser_channel and browser_executable_path");

            Text(RunYaml($"browser_channel: chrome\nbrowser_executable_path:\n{steps}")).Should().Be("hello");
        }

        [Fact]
        public void Clashes_AreAllFound_BeforeAnythingRuns_IncludingInTheFailHole()
        {
            var result = RunYaml(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tidy
      load: { csv: x, json: x }
sequence:
  - name: fine
    save: { filename: '{{args.folder}}/saved.txt', content_template: x }
  - name: two
    transform: { new_model_template: '1' }
    check: { pass_template: 'true' }
  - name: none
");

            result.Error.Should().ContainAll("'two' has check and transform", "'none' has nothing", "'tidy' in the fail hole has a load with").And.NotContain("'fine'");
            File.Exists(Path.Combine(folder, "saved.txt")).Should().BeFalse();
        }

        [Fact]
        public void Clashes_DontIncludeBlankSections_OrThingsThatWorkTogether()
        {
            var result = RunYaml(@"
sequence:
  - name: a
    http:
    transform:
      is_new_model_plain_text: true
      new_model_template: hello
      save: { filename: '{{args.folder}}/one.txt' }
      saves: [ { filename: '{{args.folder}}/two.txt' } ]
  - name: b
    load: { csv: '', text: '{{args.folder}}/one.txt' }
");

            Text(result).Should().Be("hello");
        }

        [Theory]
        [InlineData("is_output_after_failure:", "is_output_after_failure")]
        [InlineData("fail_hole:\n  is_silent_on_stderr:", "fail_hole.is_silent_on_stderr")]
        [InlineData("fail_hole:\n  is_fail_to_sequence:", "fail_hole.is_fail_to_sequence")]
        [InlineData("sequence:\n  - is_fan_out:", "sequence[0].is_fan_out")]
        [InlineData("sequence:\n  - is_continue_on_failure:", "sequence[0].is_continue_on_failure")]
        [InlineData("sequence:\n  - transform:\n      is_new_model_plain_text:", "sequence[0].transform.is_new_model_plain_text")]
        [InlineData("sequence:\n  - save:\n      is_content_binary:", "sequence[0].save.is_content_binary")]
        [InlineData("sequence:\n  - run:\n      is_ignore_exitcode:", "sequence[0].run.is_ignore_exitcode")]
        [InlineData("sequence:\n  - run:\n      is_fail_on_stderr:", "sequence[0].run.is_fail_on_stderr")]
        public void BlankTrueOrFalseSettings_AreAnError_ThatSaysWhere(string yaml, string expectedPath)
        {
            Action load = () => new LoadRecipe().ConvertUnknownContents(yaml + "\n");

            load.Should().Throw<JsonException>().WithMessage($"*'{expectedPath}'*");
        }

        [Fact]
        public void UnknownSettings_StartingWithAnUnderscore_AreNotes()
        {
            var result = RunYaml("_note: hello\nsequence:\n  - name: one\n    _todo:\n      anything: goes\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: fine\n");

            Text(result).Should().Be("fine");
        }

        #endregion

        #region new_variables

        [Theory]
        [InlineData("{{this_model.list}}", "{{v[1].name}} {{v.size}}", "b 2")]
        [InlineData("{{this_model.list[0]}}", "{{v.name}}", "a")]
        [InlineData("{{this_model.number}}", "{{v + 1}}", "8")]
        [InlineData("{{this_model.number > 5}}", "{{if v; \"yes\"; else; \"no\"; end}}", "yes")]
        [InlineData("{{this_model.code}}", "{{v}}", "00123")]
        [InlineData("{{this_model.list | array.map \"name\"}}", "{{v | array.join \"+\"}} {{v | array.join \"+\"}}", "a+b a+b")]
        [InlineData("no. {{this_model.number}}", "{{v}}", "no. 7")]
        [InlineData("plain", "{{v}}", "plain")]
        public void NewVariables_AreThereForLaterSteps(string value, string template, string expected)
        {
            var result = RunYaml($"{Data}\n      - key: v\n        value: '{value}'{Then(template)}");

            Text(result).Should().Be(expected);
        }

        [Theory]
        // Spaces and new lines around one expression are ignored, including those of a yaml block
        [InlineData("' {{[1, 2]}}'", "array [1,2]")]
        [InlineData("'{{[1, 2]}} '", "array [1,2]")]
        [InlineData("|\n          {{[1, 2]}}\n", "array [1,2]")]
        [InlineData("|\n\n          {{ 1 + 1 }}\n", "number 2")]
        [InlineData("' {{\"text\"}} '", "string \"text\"")]
        // Anything else is text as it is written
        [InlineData("' a {{1}} '", "string \" a 1 \"")]
        [InlineData("'{{1}} {{2}} '", "string \"1 2 \"")]
        [InlineData("' spaced '", "string \" spaced \"")]
        [InlineData("|\n          line\n", "string \"line\\n\"")]
        [InlineData("5", "string \"5\"")]
        // How to get other types
        [InlineData("'{{5}}'", "number 5")]
        [InlineData("'{{args.n | string.to_int}}'", "number 42")]
        [InlineData("'{{[\"x\", \"y\"]}}'", "array [\"x\",\"y\"]")]
        [InlineData("'{{ {name: \"Ann\", age: 3} }}'", "object {\"name\":\"Ann\",\"age\":3}")]
        [InlineData("'{{1 < 2}}'", "boolean true")]
        [InlineData("'{{\"[7, 8]\" | object.from_json}}'", "array [7,8]")]
        public void NewVariables_HaveTheTypeOfASingleExpression(string value, string expected)
        {
            var result = RunYaml($"{Data}\n      - key: v\n        value: {value}{Then("{{v | object.typeof}} {{v | object.to_json}}")}", "n=42");

            Text(result).Should().Be(expected);
        }

        [Fact]
        public void NewVariables_CanUseTheOnesBefore_AndNamesAreTemplates()
        {
            var result = RunYaml($@"{Data}
      - key: one
        value: '{{{{this_model.number}}}}'
      - key: '{{{{args.name}}}}'
        value: '{{{{one * 2}}}}'{Then("{{one}} {{two}}")}", "name=two");

            Text(result).Should().Be("7 14");
        }

        [Fact]
        public void NewVariables_OverwriteEarlierOnes()
        {
            var result = RunYaml(@"
sequence:
  - name: first
    transform:
      new_model_template: '1'
    new_variables:
      - key: v
        value: old
  - name: second
    transform:
      new_model_template: '{{v}} and new'
    new_variables:
      - key: v
        value: '{{v}} then {{this_model}}, given {{model}}'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{v}}'
");

            Text(result).Should().Be("old then old and new, given 1");
        }

        [Fact]
        public void NewVariables_AreSeparateForEachFanOut()
        {
            var result = RunYaml(@"
sequence:
  - name: list
    transform:
      new_model_template: '[1, 2, 3]'
  - name: each
    is_fan_out: true
    transform:
      new_model_template: '{{model}}'
    new_variables:
      - key: tens
        value: '{{this_model * 10}}'
  - name: last
    transform:
      new_model_template: '{{tens}}'
");

            result.Error.Should().BeEmpty();
            JsonConvert.DeserializeObject<int[]>(result.Output).Should().Equal(10, 20, 30);
        }

        [Fact]
        public void ThisModel_IsOnlyForTheStepsOwnResult()
        {
            var result = RunYaml($"{Data}\n      - key: v\n        value: a{Then("[{{this_model}}]")}");

            Text(result).Should().Be("[]");
        }

        /// <summary>Each kind of step is given "before". Those that make a new model make "after"</summary>
        [Theory]
        [InlineData("transform", "after")]
        [InlineData("run", "after")]
        [InlineData("http", "after")]
        [InlineData("check", "before")]
        [InlineData("load", "before")]
        [InlineData("save", "before")]
        public void ThisModel_IsTheResult_AndModelIsWhatTheStepWasGiven(string kind, string expected)
        {
            File.WriteAllText(Path.Combine(folder, "input.txt"), "loaded");
            const string saves = @"
      saves:
        - filename: '{{model}}-{{this_model}}.txt'
        - filename: model.txt
          content_template: '{{model}}'
        - filename: this_model.txt
          content_template: '{{this_model}}'
        - filename: both.txt
          content_template: '{{model}} then {{this_model}}'";
            var settings = kind switch
            {
                "transform" => "\n      is_new_model_plain_text: true\n      new_model_template: after" + saves,
                "run" => (IsWindows ? "\n      exec: cmd.exe\n      args: /c echo after" : "\n      exec: echo\n      args: after") + saves,
                "http" => "\n      method: get\n      url: http://canned/after" + saves,
                "check" => "\n      pass_template: 'true'" + saves,
                "load" => "\n      text: input.txt" + saves,
                _ => "\n      filename: step.txt"
            };

            var result = RunYaml($@"
working_directory: '{{{{args.folder}}}}'
sequence:
  - name: first
    transform:
      is_new_model_plain_text: true
      new_model_template: before
  - name: second
    {kind}:{settings}
    new_variables:
      - key: v
        value: '{{{{model}}}} then {{{{this_model}}}}'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{{{v}}}}, so model is {{{{model}}}}'
", new CannedApis().Reply("http://canned/after", "after"));

            Text(result).Should().Be($"before then {expected}, so model is {expected}");
            if (kind == "save")
                Saved("step.txt").Should().Be("before");
            else
                new[] { $"before-{expected}.txt", "model.txt", "this_model.txt", "both.txt" }.Select(Saved)
                    .Should().Equal(expected, "before", expected, $"before then {expected}");
        }

        [Fact]
        public void ThisModel_InAnHttpSave_IsTheReplyAsData()
        {
            var result = RunYaml(@"
working_directory: '{{args.folder}}'
sequence:
  - name: get
    http:
      method: get
      url: http://canned/pet
      save:
        working_directory: '{{this_model.kind}}'
        filename: '{{this_model.name}}.txt'
        content_template: '{{this_model.name}} is {{response.content.name}}, {{response.status_code}}'
", new CannedApis().Reply("http://canned/pet", @"{ ""kind"": ""cat"", ""name"": ""Tom"" }"));

            result.IsSuccess.Should().BeTrue(result.Error);
            Saved("cat/Tom.txt").Should().Be("Tom is Tom, OK");
        }

        private string Saved(string filename) => File.ReadAllText(Path.Combine(folder, filename));

        [Theory]
        [InlineData("v", "{{this_model.number.oops.oops | string.nope}}")]
        [InlineData("v", "{{ model. }}")]
        [InlineData("''", "blank name")]
        public void NewVariables_ThatGoWrong_FailTheStep(string key, string value)
        {
            var result = RunYaml($"{Data}\n      - key: {key}\n        value: '{value}'{Then("never")}");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("first");
            result.Notation.Should().NotContain("->", "no step should run after it");
        }

        [Fact]
        public void NewVariables_WithABuiltInNameFromATemplate_FailTheStep()
        {
            var result = RunYaml($"{Data}\n      - key: '{{{{args.name}}}}'\n        value: oops{Then("never")}", "name=step");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("new_variables has a variable called step, " + NameIsTaken);
            result.Notation.Should().NotContain("->", "no step should run after it");
        }

        [Fact]
        public void BuiltInNames_AreAllThatTemplatesHave()
        {
            // The fail hole's model is everything that the failed step's templates had
            RunYaml(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: save names
      save:
        filename: '{{args.folder}}/names.txt'
        content_template: '{{model | object.keys | array.join "" ""}}'
sequence:
  - name: first
    check: { pass_template: 'false' }
");

            // These are only in some templates, so they aren't in that one
            var onlyInSome = new[] { "this_model", "response", "read", "breadcrumb" };
            BuiltInNames.All.Should().BeEquivalentTo(Saved("names.txt").Split(' ').Concat(onlyInSome));
        }

        [Theory]
        [InlineData("step.Name", ".Name, it is .name")]
        [InlineData("prev_step.ActionResult.id", ".ActionResult, it is .action_result")]
        [InlineData("command_args.IsQuiet", ".IsQuiet, it is .is_quiet")]
        [InlineData("if !command_args.IsQuiet; end", ".IsQuiet, it is .is_quiet")]
        public void CSharpNames_AreAnError(string expression, string expected)
        {
            var result = RunYaml(Data.Replace("    new_variables:", "") + Then($"{{{{{expression}}}}}"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("There is no " + expected);
        }

        [Fact]
        public void NamesInData_ArentChanged()
        {
            var result = RunYaml(@"
sequence:
  - name: first
    transform:
      new_model_template: '{ ""Id"": 7, ""someKey"": 8, ""FailMessage"": ""mine"", ""fail_message"": ""other"", ""inner"": [ { ""Name"": ""a"" } ] }'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model.Id}} {{model.id}} {{model.someKey}} {{model.FailMessage}} {{model.inner[0].Name}} {{model.inner[0].LastName}} {{model.inner.Count}}.'
");

            Text(result).Should().Be("7  8 mine a  .");
        }

        [Fact]
        public void NewVariables_ArentSetByAStepThatFails()
        {
            var result = RunYaml(@"
sequence:
  - name: first
    is_continue_on_failure: true
    check:
      pass_template: 'false'
    new_variables:
      - key: v
        value: oops
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: 'v is {{v ?? ""missing""}}'
is_output_after_failure: true
");

            result.Output.Should().Contain("v is missing");
        }

        #endregion

        #region retry_type

        [Theory]
        [InlineData("slow-backoff", 10, true)]
        [InlineData("fast-backoff", 1, false)]
        [InlineData("Fast-Backoff ", 1, false)]
        [InlineData("auto", 5, true)]
        [InlineData("auto", 6, false)]
        [InlineData("", 5, true)]
        [InlineData(null, 5, true)]
        [InlineData(null, 6, false)]
        public void RetryType_IsSlowOrFast(string retryType, int maxRetries, bool isSlow)
            => RetryDelay.IsSlow(retryType, maxRetries).Should().Be(isSlow);

        [Theory]
        [InlineData(true, new[] { 1.0, 2, 4, 8, 16, 30, 30 })]
        [InlineData(false, new[] { 0.1, 0.2, 0.4, 0.8, 1.6, 2, 2 })]
        public void RetryType_DoublesTheWaitUpToALimit(bool isSlow, double[] expectedSeconds)
            => Enumerable.Range(1, expectedSeconds.Length).Select(retry => RetryDelay.Get(isSlow, retry).TotalSeconds).Should().Equal(expectedSeconds);

        /// <summary>
        /// Only checks for the least time. When all the tests run together they compete for threads, so there is no safe limit on the most
        /// </summary>
        [Fact]
        public void RetryType_IsWaitedForByAStep()
        {
            var timer = Stopwatch.StartNew();
            var result = RunYaml(@"
sequence:
  - name: load
    max_retries: 2
    retry_type: slow-backoff
    load:
      text: '{{args.folder}}/missing.txt'
");

            result.IsSuccess.Should().BeFalse();
            timer.Elapsed.TotalSeconds.Should().BeGreaterThan(2.9, "it waits 1 second and then 2");
        }

        [Fact]
        public void RetryType_ThatIsUnknown_FailsTheStep()
        {
            var result = RunYaml(@"
sequence:
  - name: first
    retry_type: quickly
    transform:
      new_model_template: '1'
");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Unknown retry_type 'quickly'");
        }

        #endregion

        #region working_directory

        private const string Saves = @"
sequence:
  - name: first
    transform:
      new_model_template: 'hello'
      save:
        filename: inline.txt
      saves:
        - working_directory: inner
          filename: 'inner.txt'
        - working_directory: '{{args.folder}}/elsewhere'
          filename: 'absolute.txt'
  - name: second
    save:
      filename: step.txt
";

        [Fact]
        public void WorkingDirectory_IsWhereEverySaveGoes()
        {
            var result = RunYaml("run_id: my-run\nworking_directory: '{{args.folder}}/out/{{run_id}}'" + Saves);

            result.Error.Should().BeEmpty();
            var saved = Directory.GetFiles(folder, "*.txt", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'));
            saved.Should().BeEquivalentTo("out/my-run/inline.txt", "out/my-run/step.txt", "out/my-run/inner/inner.txt", "elsewhere/absolute.txt");
            File.ReadAllText(Path.Combine(folder, "out", "my-run", "step.txt")).Should().Be("hello");
        }

        [Fact]
        public void WorkingDirectory_IsAlsoForTheFailHole()
        {
            var result = RunYaml(@"
working_directory: '{{args.folder}}/out'
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: save fail
      save:
        filename: failed.txt
        content_template: '{{model.step.fail_message}}'
sequence:
  - name: first
    check:
      pass_template: 'false'
      fail_info_template: 'told you so'
");

            result.IsSuccess.Should().BeFalse();
            File.ReadAllText(Path.Combine(folder, "out", "failed.txt")).Should().Contain("told you so");
        }

        [Theory]
        [InlineData("text", "a.txt", "hello", "{{v}}", "hello")]
        [InlineData("json", "a.json", "{\"b\": 5}", "{{v.b}}", "5")]
        [InlineData("csv", "a.csv", "b,c\n5,6", "{{v[0].c}}", "6")]
        [InlineData("binary", "a.bin", "hello", "{{v.size}}", "5")]
        public void WorkingDirectory_IsWhereLoadsComeFrom(string kind, string filename, string contents, string template, string expected)
        {
            Directory.CreateDirectory(Path.Combine(folder, "in"));
            File.WriteAllText(Path.Combine(folder, "in", filename), contents);
            File.WriteAllText(Path.Combine(folder, filename), contents);

            // Relative to the folder, and a full path that isn't in it
            foreach (var load in new[] { filename, "{{args.folder}}/" + filename })
                Text(RunYaml($@"
working_directory: '{{{{args.folder}}}}/in'
sequence:
  - name: load
    load:
      variable_name: v
      {kind}: '{load}'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{template}'
")).Should().Be(expected);
        }

        private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        /// <summary>The folder that a command runs in, with these settings at the top of the recipe</summary>
        private string FindWhereCommandsRun(string settings)
        {
            var command = IsWindows ? "exec: cmd.exe\n      args: /c cd" : "exec: pwd";

            return Text(RunYaml($"{settings}\nsequence:\n  - name: where\n    run:\n      {command}\n")).Trim();
        }

        [Fact]
        public void CommandDirectory_IsWhereCommandsRun_AndIsMadeForThem()
        {
            Path.GetFileName(FindWhereCommandsRun("command_directory: '{{args.folder}}/new'")).Should().Be("new");
        }

        [Theory]
        [InlineData("")]
        [InlineData("command_directory:")]
        [InlineData("command_directory: ' {{args.not_there}} '")]
        public void CommandDirectory_IsWherePlainSequencerStarted_IfLeftOut(string setting)
        {
            // Whatever the working_directory is, which a command doesn't make either
            FindWhereCommandsRun("working_directory: '{{args.folder}}/data'\n" + setting).Should().Be(Directory.GetCurrentDirectory());
            Directory.Exists(Path.Combine(folder, "data")).Should().BeFalse();
        }

        [Fact]
        public void CommandDirectory_CanBeTheSameAsTheWorkingDirectory()
        {
            Path.GetFileName(FindWhereCommandsRun("run_id: my-run\nworking_directory: '{{args.folder}}/{{run_id}}'\ncommand_directory: '{{working_directory}}'")).Should().Be("my-run");
        }

        [Fact]
        public void CommandDirectory_DoesntChangeSavesOrLoads()
        {
            File.WriteAllText(Path.Combine(folder, "in.txt"), "hello");

            Text(RunYaml(@"
working_directory: '{{args.folder}}'
command_directory: '{{args.folder}}/tools'
sequence:
  - name: load
    load:
      text: in.txt
      save:
        filename: out.txt
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{text}}'
")).Should().Be("hello");

            File.Exists(Path.Combine(folder, "out.txt")).Should().BeTrue();
        }

        [Fact]
        public void Directories_AreFullPathsInTemplates()
        {
            var result = RunYaml(@"
working_directory: '{{start_directory}}/data'
command_directory: some/tools
sequence:
  - name: a
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{start_directory}}|{{working_directory}}|{{command_directory}}'
");

            Text(result).Should().Be($"{Directory.GetCurrentDirectory()}|{Path.GetFullPath("data")}|{Path.GetFullPath("some/tools")}");
        }

        private const string WhichSystem = "{{if is_windows}}windows{{else}}other{{end}}";

        [Fact]
        public void IsWindows_IsInStepsAndDirectories()
        {
            var result = RunYaml($@"
working_directory: '{{{{args.folder}}}}/work-{WhichSystem}'
command_directory: '{{{{args.folder}}}}/commands-{WhichSystem}'
sequence:
  - name: a
    transform:
      is_new_model_plain_text: true
      new_model_template: '{WhichSystem} {{{{working_directory}}}} {{{{command_directory}}}}'
");

            var system = IsWindows ? "windows" : "other";
            Text(result).Should().StartWith($"{system} ").And.Contain($"work-{system}").And.EndWith($"commands-{system}");
        }

        [Fact]
        public void IsWindows_CanChooseTheCommand()
        {
            File.WriteAllText(Path.Combine(folder, "a.txt"), "");

            Text(RunYaml(@"
command_directory: '{{args.folder}}'
sequence:
  - name: list
    run:
      exec: '{{if is_windows}}cmd{{else}}ls{{end}}'
      args: '{{if is_windows}}/c dir /b a.*{{else}}a.txt{{end}}'
")).Should().Be("a.txt");
        }

        [Fact]
        public void StartDirectory_CanBeLoadedFrom_WhateverTheWorkingDirectoryIs()
        {
            // The tests' own folder, so with a name of its own
            var filename = Path.GetFileName(folder) + ".txt";
            File.WriteAllText(filename, "hello");
            try
            {
                Text(RunYaml($@"
working_directory: '{{{{args.folder}}}}/{{{{run_id}}}}'
sequence:
  - name: load
    load:
      text: '{{{{start_directory}}}}/{filename}'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{{{text}}}}'
")).Should().Be("hello");
            }
            finally
            {
                File.Delete(filename);
            }
        }

        [Fact]
        public void CommandDirectory_IsWhereCommandsAreLookedForFirst()
        {
            var filename = IsWindows ? "hi.cmd" : "hi.sh";
            File.WriteAllText(Path.Combine(folder, filename), IsWindows ? "@echo hi" : "#!/bin/sh\necho hi\n");
            if (!IsWindows)
                Process.Start("chmod", $"+x {Path.Combine(folder, filename)}").WaitForExit();

            var result = RunYaml($"command_directory: '{{{{args.folder}}}}'\nsequence:\n  - name: hi\n    run:\n      exec: {filename}\n");

            Text(result).Should().Be("hi");
        }

        /// <summary>Runs a command that writes "out" to stdout, maybe "careful" to stderr, then exits</summary>
        private RecipeRunner.Result RunCommand(int exitCode, bool isStdErr, params string[] settings)
        {
            var command = IsWindows
                ? $"exec: cmd.exe\n      args: '/c \"echo out&{(isStdErr ? "echo careful>&2&" : "")}exit {exitCode}\"'"
                : $"exec: /bin/sh\n      args: '-c \"echo out; {(isStdErr ? "echo careful >&2; " : "")}exit {exitCode}\"'";

            return RunYaml($"sequence:\n  - name: command\n    run:\n      {string.Join("\n      ", settings.Prepend(command))}\n");
        }

        private const string IgnoreExitCode = "is_ignore_exitcode: true";
        private const string FailOnStdErr = "is_fail_on_stderr: true";

        [Theory]
        [InlineData(0, false)]
        [InlineData(0, false, FailOnStdErr)]
        [InlineData(0, true)]
        [InlineData(0, true, "is_fail_on_stderr: false")]
        [InlineData(3, false, IgnoreExitCode)]
        [InlineData(3, false, IgnoreExitCode, FailOnStdErr)]
        [InlineData(3, true, IgnoreExitCode)]
        public void Command_Passes_AndItsResultIsOnlyStdOut(int exitCode, bool isStdErr, params string[] settings)
        {
            Text(RunCommand(exitCode, isStdErr, settings)).Should().Be("out");
        }

        [Theory]
        [InlineData(3, false, true, false)]
        [InlineData(3, false, true, false, FailOnStdErr)]
        [InlineData(3, false, true, false, "is_ignore_exitcode: false")]
        [InlineData(3, true, true, true)]
        [InlineData(3, true, true, true, FailOnStdErr)]
        [InlineData(0, true, false, true, FailOnStdErr)]
        [InlineData(3, true, false, true, FailOnStdErr, IgnoreExitCode)]
        public void Command_Fails_AndSaysWhy(int exitCode, bool isStdErr, bool isExitCodeExpected, bool isStdErrExpected, params string[] settings)
        {
            var result = RunCommand(exitCode, isStdErr, settings);

            result.IsSuccess.Should().BeFalse();
            result.Error.Contains("returning non-zero exitcode: 3").Should().Be(isExitCodeExpected);
            // The command itself is in the diagram too, so look for stderr's text on a line of its own
            result.Error.Contains("\\ncareful").Should().Be(isStdErrExpected);
        }

        [Fact]
        public void Command_ThatPasses_HasItsStdErrInTheDiagram()
        {
            RunCommand(0, true).Notation.Should().MatchRegex(@"Stderr from '[^']+':\\ncareful");
            RunCommand(0, false).Notation.Should().NotContain("Stderr from");
        }

        [Fact]
        public void WorkingDirectory_ThatIsRelative_IsAFullPathInTemplates()
        {
            var result = RunYaml("working_directory: some/where\nsequence:\n  - name: a\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{{working_directory}}'\n");

            Text(result).Should().Be(Path.GetFullPath("some/where"));
        }

        [Fact]
        public void WorkingDirectory_CanBeUsedInTemplates()
        {
            var result = RunYaml(@"
working_directory: '{{args.folder}}/out'
sequence:
  - name: save
    transform:
      new_model_template: 'hello'
      save:
        filename: a.txt
  - name: load it back
    load:
      text: '{{working_directory}}/a.txt'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: 'loaded {{text}}'
");

            Text(result).Should().Be("loaded hello");
        }

        [Fact]
        public void RunId_IsDifferentEveryRun_UnlessTheRecipeHasOne()
        {
            const string recipe = "sequence:\n  - name: a\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{{run_id}}'\n";

            var first = Text(RunYaml(recipe));
            first.Should().MatchRegex("^[0-9a-f]{8}$");
            Text(RunYaml(recipe)).Should().NotBe(first);
            Text(RunYaml("run_id: mine\n" + recipe)).Should().Be("mine");
        }

        [Theory]
        [InlineData("{{args.run}}", "nightly-42")]
        [InlineData(" {{args.run}} ", "nightly-42")]
        [InlineData("{{args.run}}-{{if is_windows != null}}known{{end}}", "nightly-42-known")]
        [InlineData("{{args.not_there ?? 'default'}}", "default")]
        public void RunId_CanBeATemplate(string runId, string expected)
        {
            var result = RunYaml($"run_id: \"{runId}\"\nworking_directory: '{{{{args.folder}}}}/{{{{run_id}}}}'" + Saves, "run=nightly-42");

            result.Error.Should().BeEmpty();
            result.Progress.Should().StartWith($"{expected} - first - Started");
            File.Exists(Path.Combine(folder, expected, "step.txt")).Should().BeTrue();
        }

        [Theory]
        [InlineData("run=")]
        [InlineData("other=1")]
        public void RunId_IsRandom_IfItsTemplateIsBlank(string arg)
        {
            RunYaml("run_id: '{{args.run}}'\nworking_directory: '{{args.folder}}'" + Saves, arg)
                .Progress.Should().MatchRegex("^[0-9a-f]{8} - first - Started");
        }

        [Theory]
        [InlineData("{{if args.run}}a", "Mistakes in the recipe:\n  The recipe has a broken template in run_id,")]
        [InlineData("{{missing.run}}", "Couldn't fill in the recipe's run_id. Template:\n{{missing.run}}")]
        public void RunId_ThatIsBroken_StopsTheRecipeBeforeItDoesAnything(string runId, string expected)
        {
            var page = Path.Combine(folder, "run.html");
            File.WriteAllText(page, "the last run");
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, $"run_id: '{runId}'" + Saves);

            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, HtmlFile = page, Args = new[] { "run=a" } });

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Error.Should().StartWith(expected);
            File.ReadAllText(page).Should().Be("the last run");
        }

        [Theory]
        [InlineData("name: 'Smoke test of {{args.environment}}, {{run_id}}'", "Smoke test of staging, mine", "Smoke test of staging, mine")]
        [InlineData("name: plain", "plain", "plain")]
        [InlineData("name: '{{args.not_given}}'", "Success", "PlainSequencer run")]
        [InlineData("fail_hole:", "Success", "PlainSequencer run")]
        public void Name_CanBeATemplate_InAllOfThePictures(string setting, string inDiagram, string inPages)
        {
            var page = Path.Combine(folder, "run.html");
            var graph = Path.Combine(folder, "run.dot");
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, $"{setting}\nrun_id: mine\nworking_directory: '{{{{args.folder}}}}'" + Saves);

            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, HtmlFile = page, GraphFiles = new[] { graph }, Args = new[] { "environment=staging", $"folder={folder}" } });

            result.Error.Should().BeEmpty();
            result.Progress.Replace("\r", "").Should().Contain($"title {inDiagram}\n");
            File.ReadAllText(page).Should().Contain($"<title>{inPages}</title>");
            File.ReadAllText(graph).Should().Contain($"label=\"{inPages}\\n");
        }

        [Fact]
        public void Name_ThatIsBroken_StopsTheRecipeBeforeItDoesAnything()
        {
            var result = RunYaml("name: '{{missing.environment}}'\nworking_directory: '{{args.folder}}'" + Saves);

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Error.Should().StartWith("Couldn't fill in the recipe's name.");
            File.Exists(Path.Combine(folder, "step.txt")).Should().BeFalse();
        }

        #endregion

        [Fact]
        public void EveryStepSection_HasAStepType_InTheSameOrder()
        {
            var sections = typeof(SequenceItem).GetProperties()
                .Select(property => property.PropertyType)
                .Where(typeof(IStepSettings).IsAssignableFrom);

            StepType.All.Select(type => type.SettingsClass).Should().Equal(sections);
        }
    }
}
