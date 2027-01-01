using FluentAssertions;
using PlainSequencer.Options;
using PlainSequencer.Script;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace TestsOpen
{
    /// <summary>The lines in the progress output for when each step starts, and succeeds or fails. These run whole scripts.</summary>
    public class HttpSequencer_Breadcrumbs : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Breadcrumbs() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private ScriptRunner.Result RunYaml(string yaml, CannedApis apis = null)
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, $"run_id: r1\nworking_directory: '{folder.Replace('\\', '/')}'\n{yaml}");
            return ScriptRunner.Run(new CommandLineOptions { YamlFile = filename, Args = new[] { "who=me" } }, apis);
        }

        private static string[] Lines(ScriptRunner.Result result)
            => result.Progress.Replace("\r", "").Split('\n').Where(line => line.StartsWith("r1 - ")).Select(line => line.Substring("r1 - ".Length)).ToArray();

        /// <summary>The breadcrumb of each step, in the order they started</summary>
        private static string[] Headings(ScriptRunner.Result result)
            => Lines(result).Where(line => line.EndsWith(" - Started")).Select(line => line.Substring(0, line.Length - " - Started".Length)).ToArray();

        [Fact]
        public void Defaults_AreTheNameAndWhatTheStepUses_WithTemplatesFilledIn()
        {
            File.WriteAllText(Path.Combine(folder, "in7.json"), "{}");

            var result = RunYaml(@"
sequence:
  - name: make
    transform:
      new_model_template: '{ ""id"": 7 }'
  - name: load it
    load:
      json: in{{model.id}}.json
  - name: check it
    check:
      pass_template: 'true'
  - name: save it
    save:
      filename: out{{model.id}}.txt
  - name: get it
    http:
      method: get
      url: http://canned/{{model.id}}
", new CannedApis().Reply("http://canned/7", "{}"));

            result.IsSuccess.Should().BeTrue(result.Error);
            Headings(result).Should().Equal("make", "load it in7.json", "check it", "save it out7.txt", "get it http://canned/7");
        }

        [Fact]
        public void Default_ForACommand_IsTheProgram_EvenIfItFails()
        {
            var result = RunYaml("sequence:\n  - name: run it\n    run:\n      exec: no-such-{{1 + 1}}\n");

            result.IsSuccess.Should().BeFalse();
            Lines(result).Should().Equal("run it no-such-2 - Started", "run it no-such-2 - Failed");
        }

        [Fact]
        public void FanOut_ShowsThePosition_OnEveryStepAfterIt()
        {
            var result = RunYaml(@"
sequence:
  - name: list
    transform:
      new_model_template: '[[1, 2], [3]]'
  - name: outer
    fan_out_model: '{{model}}'
    transform:
      new_model_template: '{{model}}'
  - name: inner
    fan_out_model: '{{model}}'
    transform:
      new_model_template: '{{model}}'
  - name: last
    transform:
      new_model_template: '{{model}}'
");

            Headings(result).Should().Equal(
                "list",
                "[1 of 2] outer", "[1 of 2, 1 of 2] inner", "[1 of 2, 1 of 2] last", "[1 of 2, 2 of 2] inner", "[1 of 2, 2 of 2] last",
                "[2 of 2] outer", "[2 of 2, 1 of 1] inner", "[2 of 2, 1 of 1] last");
        }

        [Theory]
        [InlineData("'number {{model.id}}'", "number 7")]
        [InlineData("\"two\\nlines\"", "two lines")]
        [InlineData("'{{model.text}}'", "{{1 + 1}}")]
        [InlineData("", "step")]
        [InlineData("'{{ oops. }}'", "step")]
        [InlineData("'{{model.oops.oops}}'", "step")]
        public void Breadcrumb_CanBeSet_AndABadOneOnlyLosesTheDescription(string breadcrumb, string expected)
        {
            var result = RunYaml($@"
sequence:
  - name: make
    transform:
      new_model_template: '{{ ""id"": 7, ""text"": ""{{{{""{{{{1 + 1}}}}""}}}}"" }}'
  - name: step
    transform:
      breadcrumb: {breadcrumb}
      new_model_template: done
");

            result.IsSuccess.Should().BeTrue(result.Error);
            Headings(result).Should().Equal("make", expected);
        }

        [Theory]
        [InlineData("{{run_id}} {{args.who}} {{model.id}} {{earlier}}", "r1 me 7 kept")]
        [InlineData("{{sequence_item.name}} {{sequence_item_node.Name}} {{sequence_item_run.Model.id}} {{peer_index}}", "b b 7 0")]
        [InlineData("{{prev_sequence_item.name}} {{prev_sequence_item_result.ActionResult.id}} {{next_sequence_items.size}}", "a 7 0")]
        [InlineData("{{working_directory | string.size > 0}} {{command_args.YamlFile | string.size > 0}} {{now | string.size > 0}}", "true true true")]
        public void EveryBreadcrumb_HasTheSameModelAsOtherTemplates(string template, string expected)
        {
            var result = RunYaml($@"
sequence:
  - name: a
    transform:
      new_model_template: '{{ ""id"": 7 }}'
    new_variables:
      - key: earlier
        value: kept
  - name: b
    start_breadcrumb: 'r1 - {template} | {{{{breadcrumb}}}}'
    success_breadcrumb: 'r1 - {template}'
    transform:
      breadcrumb: '{template}'
      is_new_model_plain_text: true
      new_model_template: '{template}'
");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Trim().Should().Be($"\"{expected}\"");
            Lines(result).Skip(2).Should().Equal($"{expected} | {expected}", expected);
        }

        [Fact]
        public void UniqueNo_IsTheOneTheStepUses()
        {
            var result = RunYaml("sequence:\n  - name: save\n    save:\n      filename: no{{unique_no}}.txt\n      content_template: x\n");

            var saved = Path.GetFileName(Directory.GetFiles(folder, "no*.txt").Single());
            saved.Should().Be("no1.txt");
            Headings(result).Should().Equal($"save {saved}");
        }

        [Fact]
        public void Steps_FinishBeforeTheNextOneStarts_EvenAfterAFail()
        {
            var result = RunYaml(@"
sequence:
  - name: a
    is_continue_on_failure: true
    check:
      pass_template: 'false'
  - name: b
    transform:
      new_model_template: b
");

            result.IsSuccess.Should().BeFalse();
            Lines(result).Should().Equal("a - Started", "a - Failed", "b - Started", "b - Success");
        }

        [Fact]
        public void StartFailAndSuccess_CanBeSet_AndABlankOrBadOneIsTheDefault()
        {
            var result = RunYaml(@"
sequence:
  - name: a
    start_breadcrumb: 'r1 - go {{breadcrumb}}'
    success_breadcrumb: 'r1 - {{sequence_item.name}} gave {{sequence_item_result.ActionResult}}'
    transform:
      new_model_template: hello
  - name: b
    start_breadcrumb:
    fail_breadcrumb: 'r1 - oh no, {{sequence_item_run.FailMessage}}'
    success_breadcrumb: '{{ oops. }}'
    check:
      pass_template: 'false'
");

            var lines = Lines(result);
            lines.Take(3).Should().Equal("go a", "a gave hello", "b - Started");
            lines.Skip(3).Single().Should().StartWith("oh no, Failed check: 'b'");

            RunYaml("sequence:\n  - name: c\n    success_breadcrumb: '{{ oops. }}'\n    transform:\n      new_model_template: x\n")
                .Progress.Should().Contain("r1 - c - Success");
        }

        [Fact]
        public void RunId_IsShort_AndNewEachTime_UnlessTheScriptHasOne()
        {
            string RunIdOf(string runId) => ScriptRunner.Run(new CommandLineOptions { Direct = new SequenceScript
            {
                run_id = runId,
                sequence = new List<SequenceItem> { new SequenceItem { name = "a", transform = new Transform { new_model_template = "x" } } }
            } }).Progress.Split(" - ")[0];

            RunIdOf(null).Should().MatchRegex("^[0-9a-f]{8}$").And.NotBe(RunIdOf(null));
            RunIdOf("my own, longer run id").Should().Be("my own, longer run id");
        }

        [Fact]
        public void Breadcrumbs_ArentInTheDiagram()
        {
            var result = RunYaml("sequence:\n  - name: a\n    transform:\n      breadcrumb: my heading\n      new_model_template: b\n");

            Headings(result).Should().Equal("my heading");
            result.Notation.Should().Contain("Transforming").And.NotContain("my heading").And.NotContain("Started").And.NotContain("Success");
        }
    }
}
