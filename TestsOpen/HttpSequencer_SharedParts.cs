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
using System.IO;
using System.Linq;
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

        private static ISequenceItemAction MakeStep(string name)
        {
            var step = new Mock<ISequenceItemAction>();
            step.Setup(s => s.SequenceItem).Returns(new SequenceItem { name = name, check = new Check() });
            var place = step.As<ISequenceItemActionHierarchy>();
            place.Setup(s => s.Name).Returns(name);
            place.Setup(s => s.GetParents()).Returns(Array.Empty<ISequenceItemActionHierarchy>());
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
