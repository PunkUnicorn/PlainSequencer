using Autofac;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TestsShared;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// What steps share during a run, such as its log and unique_no, which has to be safe for steps that run at the same time
    /// </summary>
    public class HttpSequencer_SharedParts : IDisposable
    {
        private const int Many = 2000;
        private const int AtOnce = 8;

        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_SharedParts() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private ScriptRunner.Result RunYaml(string yaml, CannedApis apis = null)
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, $"working_directory: '{folder.Replace('\\', '/')}'\n{yaml}");
            return ScriptRunner.Run(new CommandLineOptions { YamlFile = filename }, apis);
        }

        /// <summary>Has threads that all start together, and each do their share</summary>
        private static void DoAtOnce(Action<int> action)
        {
            using var start = new Barrier(AtOnce);
            var threads = Enumerable.Range(0, AtOnce).Select(thread => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                for (var i = thread; i < Many; i += AtOnce)
                    action(i);
            }, TaskCreationOptions.LongRunning)).ToArray();

            Task.WaitAll(threads);
        }

        [Fact]
        public void UniqueNo_IsTheSameInAllOfAStepsTemplates()
        {
            var apis = new CannedApis().Reply("http://canned/1", "{}");

            var result = RunYaml(@"
sequence:
  - name: get
    http:
      method: get
      url: http://canned/{{unique_no}}
      save:
        filename: reply {{unique_no}}.json
    new_variables:
      - key: got
        value: '{{unique_no}}'
  - name: next
    transform:
      new_model_template: '[ {{got}}, {{unique_no}} ]'
", apis);

            result.IsSuccess.Should().BeTrue(result.Error);
            File.Exists(Path.Combine(folder, "reply 1.json")).Should().BeTrue();
            JArray.Parse(result.Output).Values<int>().Should().Equal(1, 2);
        }

        [Fact]
        public void UniqueNo_IsTheSameForEachRetry()
        {
            var result = RunYaml(@"
sequence:
  - name: try again
    max_retries: 1
    retry_type: fast-backoff
    success_breadcrumb: 'used {{unique_no}}'
    check:
      pass_template: '{{sequence_item_run.ActionExecuteCount == 2 && unique_no == 1}}'
");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Progress.Should().Contain("used 1");
        }

        [Fact]
        public void UniqueNo_InTheFailHole_IsTheFailedSteps()
        {
            var result = RunYaml(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: save it
      save:
        filename: 'failed {{model.unique_no}}, saved by {{unique_no}}.txt'
        content_template: x
sequence:
  - name: fail
    start_breadcrumb: 'started {{unique_no}}'
    check:
      pass_template: 'false'
");

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().Contain("started 1");
            Directory.GetFiles(folder, "*.txt").Select(Path.GetFileName).Should().Equal("failed 1, saved by 2.txt");
        }

        [Fact]
        public void UniqueNo_IsDifferentForEachItemOfAFanOut()
        {
            var result = RunYaml(@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{1..3}}'
    transform:
      new_model_template: '{{unique_no}}'
  - name: then
    transform:
      new_model_template: '[ {{model}}, {{unique_no}} ]'
");

            result.IsSuccess.Should().BeTrue(result.Error);
            JArray.Parse(result.Output).SelectMany(item => item.Values<int>()).Should().HaveCount(6).And.OnlyHaveUniqueItems();
        }

        /// <summary>It used to be only a guess at the next number, which an item then had, or several fan outs at the same time</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(6)]
        public void UniqueNo_InAFanOutModel_IsntAnythingElses(int atOnce)
        {
            var result = RunYaml($@"
sequence:
  - name: outer
    is_fan_out: true
    fan_out_model: '{{{{1..6}}}}'
    fan_out_max_at_once: {atOnce}
    transform:
      new_model_template: '{{{{unique_no}}}}'
  - name: inner
    is_fan_out: true
    fan_out_model: '[ [ {{{{model}}}}, {{{{unique_no}}}} ] ]'
    transform:
      new_model_template: '[ {{{{model[0]}}}}, {{{{model[1]}}}}, {{{{unique_no}}}} ]'
");

            result.IsSuccess.Should().BeTrue(result.Error);
            JArray.Parse(result.Output).SelectMany(outer => outer).SelectMany(inner => inner.Values<int>()).Should().HaveCount(18).And.OnlyHaveUniqueItems();
        }

        [Fact]
        public void UniqueNo_TakenAtOnce_IsNeverRepeated()
        {
            using var container = AutofacTestSession.ConfigureTestSession(new CommandLineOptions());
            var session = container.Resolve<ISequenceSession>();
            var taken = new int[Many];

            DoAtOnce(i => taken[i] = session.TakeUniqueNo());

            taken.OrderBy(number => number).Should().Equal(Enumerable.Range(1, Many));
        }

        /// <summary>It remembers what it's building, so sharing one could give a step another's data</summary>
        [Fact]
        public void Builder_IsNotShared_InTheRealProgramOrTheTests()
        {
            using var real = Program.ContainerConfig.ConfigureSequenceSession(new[] { "--yaml", "any.yaml" });
            using var test = AutofacTestSession.ConfigureTestSession(new CommandLineOptions());

            foreach (var container in new[] { real, test })
            {
                var factory = container.Resolve<ISequenceItemActionBuilderFactory>();
                factory.ResolveSequenceItemActionBuilder().Should().NotBeSameAs(factory.ResolveSequenceItemActionBuilder());
            }
        }

        private static ISequenceItemAction MakeStep(string name, ISequenceItemAction parent = null, int peerIndex = 0)
        {
            var step = new Mock<ISequenceItemAction>();
            var item = new SequenceItem { name = name, check = new Check() };
            step.Setup(s => s.SequenceItem).Returns(item);
            var place = step.As<ISequenceItemActionHierarchy>();
            place.Setup(s => s.SequenceItem).Returns(item);
            place.Setup(s => s.Name).Returns(name);
            place.Setup(s => s.PeerIndex).Returns(peerIndex);
            place.Setup(s => s.PeerCount).Returns(peerIndex > 0 ? 2 : 0);

            var parentPlace = (ISequenceItemActionHierarchy)parent;
            place.Setup(s => s.Parent).Returns(parentPlace);
            place.Setup(s => s.GetParents()).Returns(parent is null
                ? Array.Empty<ISequenceItemActionHierarchy>()
                : new[] { parentPlace }.Concat(parentPlace.GetParents()).ToArray());
            return step.Object;
        }

        [Fact]
        public void Log_KeepsEverything_FromStepsAtOnce()
        {
            var log = new LogSequence();
            var steps = Enumerable.Range(0, Many).Select(i => MakeStep($"step {i}")).ToArray();
            var shared = MakeStep("shared");
            log.StartItem(shared);

            DoAtOnce(i =>
            {
                log.StartItem(steps[i]);
                log.Progress(steps[i], "a note", SequenceProgressLogLevel.Brief);
                log.Progress(shared, "a note", SequenceProgressLogLevel.Brief);
                log.FinishedAttempt(steps[i], DateTime.Now, null);
                log.Fail(steps[i], $"fail {i}");
                log.FinishedItem(steps[i]);
            });

            log.Record.Steps.Should().HaveCount(Many + 1);
            log.Record.Steps[0].Notes.Should().HaveCount(Many);
            log.Record.Steps.Skip(1).Should().OnlyContain(step => step.Notes.Count == 1 && step.Attempts.Count == 1 && step.Finished != null
                && step.FailMessage == step.Name.Replace("step", "fail"));
        }

        /// <summary>Two items that both fail, run the fail hole, then carry on. Each is in the same order as in a real run, but they can be mixed together</summary>
        private static RunRecord RecordTwoItems(bool isAtOnce)
        {
            var log = new LogSequence();
            log.Record.Name = "two items";
            log.Record.RunId = "r1";
            log.Record.Started = new DateTime(2027, 1, 1);
            log.Record.Finished = log.Record.Started;

            void Do(ISequenceItemAction step, string fail = null)
            {
                log.StartItem(step);
                log.Progress(step, $"did {((ISequenceItemActionHierarchy)step).Name}", SequenceProgressLogLevel.Brief);
                if (fail is not null)
                    log.Fail(step, fail);
                log.FinishedItem(step);
            }

            var list = MakeStep("list");
            var items = new[] { MakeStep("first", list, 1), MakeStep("second", list, 2) };
            Do(list);

            var parts = new Action<int>[]
            {
                i => Do(items[i], $"fail {i + 1}"),
                i =>
                {
                    log.StartFailHole(items[i]);
                    Do(MakeStep($"save fail {i + 1}"));
                },
                i => Do(MakeStep($"after {i + 1}", items[i]))
            };

            if (isAtOnce)
            {
                foreach (var part in parts)
                foreach (var i in new[] { 1, 0 })
                    part(i);
            }
            else
            {
                foreach (var i in new[] { 0, 1 })
                foreach (var part in parts)
                    part(i);
            }

            log.SequenceComplete(false, "the result");
            return log.Record;
        }

        [Fact]
        public void StepsAtOnce_AreDrawnTheSameAsOneAtATime()
        {
            var atOnce = RecordTwoItems(isAtOnce: true);
            atOnce.Steps.Select(step => step.Name).Should().Equal("list", "first", "save fail 1", "after 1", "second", "save fail 2", "after 2");
            atOnce.Steps.Where(step => step.IsInFailHole).Select(step => step.CausedBy.Name).Should().Equal("first", "second");
            atOnce.Result.From.Name.Should().Be("after 1");

            var oneAtATime = RecordTwoItems(isAtOnce: false);
            var secrets = new SecretHider(new CommandLineOptions());

            // Apart from when each step ran, and how long it took
            static string WithoutTimes(string drawing) => Regex.Replace(drawing, @"\d+(\.\d+)?( ms\b| s\b|%)", "TIME");
            foreach (var draw in new Func<RunRecord, string>[]
            {
                run => DotWriter.Write(run, secrets),
                run => HtmlWriter.Write(run, secrets),
                run => GraphPageWriter.Write(run, secrets, ""),
                run => SequenceDiagramWriter.Write(run, "test", SequenceProgressLogLevel.Diagnostic, isExpandable: true)
            })
                WithoutTimes(draw(atOnce)).Should().Be(WithoutTimes(draw(oneAtATime)));
        }

        /// <summary>Each run of the fail hole waits to retry, so they would overlap if they could</summary>
        [Fact]
        public async Task FailHole_RunsForOneFailAtATime()
        {
            using var container = AutofacTestSession.ConfigureTestSession(new CommandLineOptions());
            var app = (Application)container.Resolve<IApplication>();
            app.Script = new SequenceScript
            {
                fail_hole = new SequenceScript.FailHole
                {
                    is_fail_to_sequence = true,
                    is_silent_on_stderr = true,
                    sequence = new()
                    {
                        new SequenceItem
                        {
                            name = "tidy up",
                            max_retries = 1,
                            retry_type = "fast-backoff",
                            start_breadcrumb = "start {{model.fail}}",
                            success_breadcrumb = "end {{model.fail}}",
                            check = new Check { pass_template = "{{sequence_item_run.ActionExecuteCount == 2}}" }
                        }
                    }
                }
            };

            var log = container.Resolve<ILogSequence>();
            var factory = container.Resolve<ISequenceItemActionBuilderFactory>();
            var fails = Enumerable.Range(1, 4)
                .Select(i => (SequenceItemAbstract)factory.Fetch(null, null, new SequenceItem { name = $"fail {i}", check = new Check() }, Array.Empty<SequenceItem>()))
                .ToArray();
            foreach (var fail in fails)
                log.StartItem(fail);

            await Task.WhenAll(fails.Select(fail => Task.Run(() =>
                app.AddToFailHoleAsync(fail, new Dictionary<string, object> { ["fail"] = fail.Name }, CancellationToken.None))));

            var lines = container.Resolve<ConsoleOutputterTest>().Progress.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            lines.Should().HaveCount(8);
            for (var i = 0; i < lines.Length; i += 2)
                lines[i + 1].Should().Be(lines[i].Replace("start", "end"));

            log.Record.Steps.Where(step => step.Name == "tidy up").Select(step => step.CausedBy?.Name).Should().BeEquivalentTo(fails.Select(fail => fail.Name));
        }

        [Fact]
        public void ProgressFile_KeepsLinesWhole_FromStepsAtOnce()
        {
            var filename = Path.Combine(folder, "progress.txt");
            var lines = Enumerable.Range(0, Many).Select(i => $"{i} {new string((char)('a' + i % 26), 50)}").ToArray();

            using (var outputter = new ConsoleOutputter(new CommandLineOptions { ProgressFile = filename }))
                DoAtOnce(i => outputter.ProgressLine(lines[i]));

            File.ReadAllLines(filename).OrderBy(line => line).Should().Equal(lines.OrderBy(line => line));
        }
    }
}
