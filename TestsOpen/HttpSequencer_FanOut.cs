using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PlainSequencer.Stuff.Interfaces;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// is_fan_out, fan_out_model and fan_out_max_at_once, and what happens when there is nothing to fan out. These run whole recipes.
    /// </summary>
    public class HttpSequencer_FanOut : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_FanOut() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private RecipeRunner.Result RunYaml(string yaml, params string[] args)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = args.Append($"folder={folder.Replace('\\', '/')}") });
        }

        /// <summary>A step that fans out, and says what each item was</summary>
        private static string Each(string setting) => $@"
  - name: each
    {setting}
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{{{peer_index}}}}={{{{model}}}}'
";

        private static string Make(string json) => $@"
sequence:
  - name: make
    transform:
      new_model_template: '{json}'";

        private static void ShouldBe(RecipeRunner.Result result, params string[] expected)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            JArray.Parse(result.Output).Values<string>().Should().Equal(expected);
        }

        #region fan_out_model

        [Theory]
        [InlineData("is_fan_out: true\n    fan_out_model: '{{model.list}}'")]
        [InlineData("is_fan_out: true\n    fan_out_model: ' {{ model.list }} '")]
        [InlineData("is_fan_out: true\n    fan_out_model: |\n      {{model.list}}")]
        [InlineData("is_fan_out: true\n    fan_out_model: '[\"{{model.list[0]}}\", \"{{model.list[1]}}\"]'")]
        public void FanOutModel_ChoosesTheList(string setting)
            => ShouldBe(RunYaml(Make("{ \"list\": [ \"a\", \"b\" ] }") + Each(setting)), "1=a", "2=b");

        [Fact]
        public void WithNoKind_TheStepOnlyFansOut()
        {
            var fanOut = Make("{ \"list\": [ \"a\", \"b\" ] }") + "\n  - name: only fan out\n    is_fan_out: true\n    fan_out_model: '{{model.list}}'\n";

            var result = RunYaml(fanOut);
            ShouldBe(result, "a", "b");
            result.Progress.Should().Contain("[2 of 2] only fan out - Success");

            ShouldBe(RunYaml(fanOut + "  - name: next\n    transform: { is_new_model_plain_text: true, new_model_template: '{{fan_out_no}}={{model}}' }\n"), "1=a", "2=b");
        }

        [Fact]
        public void WithNoKind_AndIsFanOutFalse_TheWholeListIsPassedOn()
            => ShouldBe(RunYaml(Make("[ \"a\", \"b\" ]") + "\n  - name: turned off\n    is_fan_out: false\n"), "a", "b");

        [Fact]
        public void WithNoKind_NewVariablesAreSet_AndTheModelIsPassedOn()
            => ShouldBe(RunYaml(Make("[ 1, 2 ]") + @"
  - name: remember
    new_variables: [ { key: size, value: '{{this_model.size}}' } ]
  - name: use both
    transform: { new_model_template: '[ ""{{size}}"", ""{{model[1]}}"" ]' }
"), "2", "2");

        [Fact]
        public void WithNoKind_ThePicturesSayThatItPassesOn()
        {
            var graph = Path.Combine(folder, "run.dot");
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, "sequence:\n  - name: split\n    is_fan_out: true\n    fan_out_model: '{{[ 1, 2 ]}}'\n");

            RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, GraphFiles = new[] { graph } }).Error.Should().BeEmpty();

            File.ReadAllText(graph).Should().Contain("split\\n2 of 2, pass on");
        }

        [Theory]
        [InlineData("fan_out_model:")]
        [InlineData("fan_out_model: ''")]
        public void FanOutModel_Blank_IsTheSameAsLeavingItOut(string setting)
        {
            ShouldBe(RunYaml(Make("[ \"a\", \"b\" ]") + Each($"is_fan_out: true\n    {setting}")), "1=a", "2=b");
            RunYaml(Make("[ \"a\", \"b\" ]") + Each(setting)).Output.Trim().Should().StartWith("\"0=");
        }

        [Theory]
        [InlineData("take_only_n: 99")]
        [InlineData("is_fan_out: false")]
        [InlineData("is_fan_out: false\n    fan_out_model: '{{model}}'\n    fan_out_max_at_once: 2")]
        public void WithoutIsFanOut_TheStepRunsOnce_WithTheWholeList(string setting)
            => RunYaml(Make("[ \"a\", \"b\" ]") + Each(setting)).Output.Trim().Should().Be("\"0=[\\\"a\\\",\\\"b\\\"]\"");

        [Theory]
        [InlineData("fan_out_model: '{{model}}'", "'each' has a fan_out_model, but not is_fan_out: true")]
        [InlineData("fan_out_max_at_once: 5", "'each' has a fan_out_max_at_once, but not is_fan_out: true")]
        [InlineData("fan_out_model: '{{model}}'\n    fan_out_max_at_once: 5", "'each' has a fan_out_model and fan_out_max_at_once, but not is_fan_out: true")]
        public void ForgettingIsFanOut_IsAMistake_FoundBeforeAnythingRuns(string setting, string expected)
        {
            var result = RunYaml(Make("[ 1 ]") + Each(setting));

            result.IsSuccess.Should().BeFalse();
            result.Error.Replace("\r", "").Trim().Should().Be($"Mistakes in the recipe:\n  {expected}");
            result.Progress.Should().BeEmpty();
        }

        [Fact]
        public void FanOutModel_StraightAfterALoad_UsesItsVariable()
        {
            File.WriteAllText(Path.Combine(folder, "in.csv"), "name\na\nb\n");

            ShouldBe(RunYaml(@"
sequence:
  - name: load it
    load:
      csv: '{{args.folder}}/in.csv'
  - name: each
    is_fan_out: true
    fan_out_model: '{{csv}}'
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model.name}}'
"), "a", "b");
        }

        [Fact]
        public void FanOutModel_OnTheFirstStep_CanUseArgs()
        {
            var result = RunYaml("sequence:" + Each("is_fan_out: true\n    fan_out_model: '{{args.cities | string.split \",\"}}'"), "cities=Rome,Corinth");

            ShouldBe(result, "1=Rome", "2=Corinth");
            result.Progress.Should().Contain("[1 of 2] each - Started").And.Contain("[2 of 2] each - Success");
            result.Notation.Should().Contain("Fan out 1").And.Contain("Fan out 2").And.Contain("each->Result");
        }

        [Fact]
        public void FanOutModel_CanFanOutAgain()
            => ShouldBe(RunYaml(Make("[ { \"list\": [ 1, 2 ] } ]") + "\n  - name: outer\n    is_fan_out: true\n    transform:\n      new_model_template: '{ \"inner\": [ 3, 4 ] }'" + Each("is_fan_out: true\n    fan_out_model: '{{model.inner}}'") + @"
  - name: join
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model}} of {{prev_step.parent.name}}'
").Flatten(), "1=3 of outer", "2=4 of outer");

        #endregion

        #region several at once

        /// <summary>Counts how many requests it has at once. Item 1's reply waits for the request from item 3, so they have to overlap</summary>
        private class OverlappingApi : HttpMessageHandler, IHttpClientProvider
        {
            private readonly bool isWaiting;
            private readonly TaskCompletionSource thirdArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            private int current;

            public OverlappingApi(bool isWaiting)
            {
                this.isWaiting = isWaiting;
                Client = new HttpClient(this);
            }

            public HttpClient Client { get; }
            public CookieContainer CookieContainer { get; } = new CookieContainer();
            public int Most { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                lock (thirdArrived)
                    Most = Math.Max(Most, ++current);

                var item = request.RequestUri.Segments.Last();
                if (item == "3")
                    thirdArrived.SetResult();

                if (isWaiting && item == "1")
                    await thirdArrived.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
                else
                    await Task.Delay(20, cancellationToken);

                lock (thirdArrived)
                    current--;

                return new HttpResponseMessage(item == "2" ? HttpStatusCode.BadRequest : HttpStatusCode.OK) { Content = new StringContent(item) };
            }
        }

        /// <summary>Nobody gets a reply until enough requests are waiting for one, so it only works if they are all at the same time</summary>
        private class MeetingApi : HttpMessageHandler, IHttpClientProvider
        {
            private readonly int size;
            private TaskCompletionSource everyoneIsHere = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            private int waiting;

            public MeetingApi(int size)
            {
                this.size = size;
                Client = new HttpClient(this);
            }

            public HttpClient Client { get; }
            public CookieContainer CookieContainer { get; } = new CookieContainer();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Task meeting;
                lock (Client)
                {
                    meeting = everyoneIsHere.Task;
                    if (++waiting == size)
                    {
                        everyoneIsHere.SetResult();
                        everyoneIsHere = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        waiting = 0;
                    }
                }

                await meeting.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri.Segments.Last()) };
            }
        }

        [Fact]
        public void MaxAtOnce_InsideAnother_HasItsOwnLimitForEachOuterItem()
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, @"
sequence:
  - name: outer
    is_fan_out: true
    fan_out_model: '{{[10, 20]}}'
    fan_out_max_at_once: 2
    transform:
      new_model_template: '{{model}}'
  - name: inner
    is_fan_out: true
    fan_out_model: '{{[model + 1, model + 2]}}'
    fan_out_max_at_once: 2
    http:
      method: get
      url: http://canned/{{model}}
  - name: after
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model}} from {{prev_step.parent.action_result}}'
");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename }, new MeetingApi(4));

            ShouldBe(result.Flatten(), "11 from 10", "12 from 10", "21 from 20", "22 from 20");
        }

        /// <summary>Both items fail together, so one has to wait for the other's fail hole, which has a fan out of its own</summary>
        [Fact]
        public void MaxAtOnce_InTheFailHole_RunsForEachFail()
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, @"
fail_hole:
  is_silent_on_stderr: true
  is_fail_to_sequence: true
  sequence:
    - name: tell two people
      is_fan_out: true
      fan_out_model: '{{[model.model + 1, model.model + 2]}}'
      fan_out_max_at_once: 2
      http:
        method: get
        url: http://canned/{{model}}
        save:
          filename: '{{args.folder}}/told {{model}}.txt'
sequence:
  - name: fail
    is_fan_out: true
    fan_out_model: '{{[10, 20]}}'
    fan_out_max_at_once: 2
    check:
      pass_template: 'false'
");
            var options = new CommandLineOptions { YamlFile = filename, Args = new[] { $"folder={folder.Replace('\\', '/')}" } };

            RecipeRunner.Run(options, new MeetingApi(2)).IsSuccess.Should().BeFalse();

            Directory.GetFiles(folder, "told*").Select(Path.GetFileName).Should().BeEquivalentTo("told 11.txt", "told 12.txt", "told 21.txt", "told 22.txt");
        }

        private RecipeRunner.Result RunRequests(string setting, OverlappingApi api)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, $@"
is_output_after_failure: true
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: note
      save:
        filename: '{{{{args.folder}}}}/failed {{{{model.peer_index}}}}.txt'
        content_template: '{{{{model.step.fail_message}}}}'
sequence:
  - name: get
    is_fan_out: true
    fan_out_model: '{{{{1..4}}}}'
    {setting}
    http:
      method: get
      url: http://canned/{{{{model}}}}
  - name: after
    transform:
      is_new_model_plain_text: true
      new_model_template: 'got {{{{model}}}}'
");
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = new[] { $"folder={folder.Replace('\\', '/')}" } }, api);
        }

        [Fact]
        public void MaxAtOnce_ItemsOverlap_ButNoMoreThanThat_AndStayInOrder()
        {
            // With 2 at once, item 3 can only start if it takes item 2's place while item 1 is still running
            var api = new OverlappingApi(isWaiting: true);

            var result = RunRequests("fan_out_max_at_once: 2", api);

            api.Most.Should().Be(2);
            JArray.Parse(result.Output).Values<string>().Should().Equal("got 1", "got 3", "got 4");

            result.IsSuccess.Should().BeFalse("item 2's request fails");
            Directory.GetFiles(folder, "failed*").Select(Path.GetFileName).Should().Equal("failed 2.txt");
        }

        [Theory]
        [InlineData("")]
        [InlineData("fan_out_max_at_once:")]
        [InlineData("fan_out_max_at_once: 1")]
        public void MaxAtOnce_LeftOutOrBlank_IsOneAtATime(string setting)
        {
            var api = new OverlappingApi(isWaiting: false);

            var result = RunRequests(setting, api);

            api.Most.Should().Be(1);
            JArray.Parse(result.Output).Values<string>().Should().Equal("got 1", "got 3", "got 4");
        }

        [Fact]
        public void MaxAtOnce_CanBeMoreThanThereAre_OrThereCanBeNone()
        {
            ShouldBe(RunYaml(Make("[ \"a\", \"b\" ]") + Each("is_fan_out: true\n    fan_out_max_at_once: 50")), "1=a", "2=b");
            RunYaml(Make("[]") + Each("is_fan_out: true\n    fan_out_max_at_once: 50")).IsSuccess.Should().BeTrue();
        }

        [Theory]
        [InlineData("is_fan_out: true\n    fan_out_max_at_once: 0", "'each' has a fan_out_max_at_once of 0. It must be at least 1")]
        [InlineData("is_fan_out: true\n    fan_out_max_at_once: -2", "'each' has a fan_out_max_at_once of -2. It must be at least 1")]
        public void MaxAtOnce_Mistakes_AreFoundBeforeAnythingRuns(string setting, string expected)
        {
            var result = RunYaml(Make("[ 1 ]") + Each(setting));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Mistakes in the recipe").And.Contain(expected);
            result.Progress.Should().BeEmpty();
        }

        /// <summary>An item that has already started is left to finish, but no more are started</summary>
        [Fact]
        public void MaxAtOnce_WhatStopsTheRun_StopsMoreItemsFromStarting()
        {
            // Every item fails, and a mistake in the stderr_template stops the run
            Action run = () => RunYaml(@"
fail_hole:
  stderr_template: '{{nope.nope}}'
sequence:
  - name: note
    is_fan_out: true
    fan_out_model: '{{1..50}}'
    fan_out_max_at_once: 2
    save:
      filename: '{{args.folder}}/started {{model}}.txt'
  - name: fail
    check:
      pass_template: 'false'
");

            run.Should().Throw<Exception>();
            Directory.GetFiles(folder, "started*").Length.Should().BeInRange(1, 2);
        }

        #endregion

        #region nothing to fan out

        [Theory]
        [InlineData("is_fan_out: true", "there is no model")]
        [InlineData("is_fan_out: true\n    fan_out_model: '{{args.nope}}'", "fan_out_model gave null")]
        [InlineData("is_fan_out: true\n    fan_out_model: '{{nope.nope}}'", "nope.nope")]
        public void FirstStep_WithNothingToFanOut_FailsWithAClearError(string setting, string expected)
        {
            var result = RunYaml("sequence:" + Each(setting));

            result.IsSuccess.Should().BeFalse();
            result.Output.Should().BeEmpty();
            result.Error.Should().Contain("each").And.Contain(expected);
            result.Progress.Should().Contain("each - Started").And.Contain("each - Failed");
        }

        [Fact]
        public void FanOutModel_OfTheModelStraightAfterALoad_Fails_InsteadOfSkippingTheRest()
        {
            File.WriteAllText(Path.Combine(folder, "in.json"), "[1, 2]");

            var result = RunYaml("sequence:\n  - name: load it\n    load:\n      json: '{{args.folder}}/in.json'" + Each("is_fan_out: true"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("there is no model").And.Contain("fan_out_model");
        }

        [Fact]
        public void NothingToFanOut_ReachesTheFailHole_WithoutRetrying()
        {
            var result = RunYaml(@"
fail_hole:
  is_silent_on_stderr: true
  is_fail_to_sequence: true
  sequence:
    - name: note
      save:
        filename: '{{args.folder}}/fail.txt'
        content_template: '{{model.step.name}} {{model.step.action_execute_count}} {{model.step.fail_message}}'
sequence:" + Each("is_fan_out: true\n    max_retries: 3"));

            result.IsSuccess.Should().BeFalse();
            File.ReadAllText(Path.Combine(folder, "fail.txt")).Should().StartWith("each 0 ").And.Contain("there is no model");
        }

        [Fact]
        public void NothingToFanOut_CanContinueOnFailure()
        {
            var result = RunYaml(@"
is_output_after_failure: true
sequence:" + Each("is_fan_out: true\n    is_continue_on_failure: true") + @"
  - name: after
    transform:
      is_new_model_plain_text: true
      new_model_template: 'still ran'
");

            result.IsSuccess.Should().BeFalse();
            result.Output.Should().Contain("still ran");
        }

        [Theory]
        [InlineData("is_fan_out: true", "[]")]
        [InlineData("is_fan_out: true\n    fan_out_model: '{{model.list}}'", "{ \"list\": [] }")]
        public void EmptyList_IsNothingToDo(string setting, string json)
        {
            var result = RunYaml(Make(json) + Each(setting));

            result.IsSuccess.Should().BeTrue();
            result.Error.Should().BeEmpty();
            result.Output.Should().BeEmpty();
            result.Progress.Should().NotContain("each - ");
        }

        [Fact]
        public void EmptyList_OnTheFirstStep_IsNothingToDo()
        {
            var result = RunYaml("sequence:" + Each("is_fan_out: true\n    fan_out_model: '{{[]}}'"));

            result.IsSuccess.Should().BeTrue();
            result.Error.Should().BeEmpty();
        }

        [Theory]
        [InlineData("[ null, 1 ]", "1=", "2=1")]
        [InlineData("[ 1, null ]", "1=1", "2=")]
        public void NullInAList_IsAnItemLikeAnyOther(string json, params string[] expected)
            => ShouldBe(RunYaml(Make(json) + Each("is_fan_out: true")), expected);

        #endregion

        [Fact]
        public void FirstStepFansOut_ResultComesFromTheFurthestItem()
        {
            // The first item stops here, but the second one gets to the end
            var result = RunYaml(@"
is_output_after_failure: true
sequence:
  - name: check each
    is_fan_out: true
    fan_out_model: '{{[1, 2]}}'
    check:
      pass_template: '{{model == 2}}'
  - name: end
    transform:
      new_model_template: '{{model}}'
");

            result.Notation.Should().Contain("end-xResult");
        }
    }

    internal static class FanOutResultExtensions
    {
        /// <summary>A fan out inside another gives lists of lists. This makes it one list</summary>
        public static RecipeRunner.Result Flatten(this RecipeRunner.Result result)
        {
            result.Output = new JArray(JArray.Parse(result.Output).SelectMany(item => item)).ToString();
            return result;
        }
    }
}
