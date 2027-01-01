using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// fan_out_no, and what happens when items of a fan out save to the same file, with and without is_append. These run whole scripts.
    /// </summary>
    public class HttpSequencer_SavedFiles : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_SavedFiles() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string InFolder(string filename) => Path.Combine(folder, filename);

        private string Saved(string filename = "same.txt") => File.ReadAllText(InFolder(filename)).Replace("\r", "");

        private ScriptRunner.Result Run(string yaml, IHttpClientProvider api = null)
        {
            File.WriteAllText(InFolder("script.yaml"), $"working_directory: '{folder.Replace('\\', '/')}'\n{yaml}");
            return ScriptRunner.Run(new CommandLineOptions { YamlFile = InFolder("script.yaml") }, api);
        }

        private ScriptRunner.Result RunWell(string yaml, IHttpClientProvider api = null)
        {
            var result = Run(yaml, api);
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            return result;
        }

        #region fan_out_no

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void FanOutNo_HasANumberForEachFanOut_AndLaterStepsKeepIt(int atOnce)
        {
            var result = RunWell($@"
sequence:
  - name: start
    transform:
      is_new_model_plain_text: true
      new_model_template: '[{{{{fan_out_no}}}}]'
  - name: country
    is_fan_out: true
    fan_out_model: '{{{{1..2}}}}'
    fan_out_max_at_once: {atOnce}
    transform:
      new_model_template: '{{{{model}}}}'
  - name: between
    transform:
      new_model_template: '{{{{model}}}}'
  - name: city
    is_fan_out: true
    fan_out_model: '{{{{[fan_out_no + ""a"", fan_out_no + ""b""]}}}}'
    fan_out_max_at_once: {atOnce}
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{{{model}}}}'
  - name: shop
    is_fan_out: true
    fan_out_model: '{{{{[1, 2]}}}}'
    fan_out_max_at_once: {atOnce}
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{{{prev_sequence_item_run.Model}}}}'
  - name: last
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{{{model}}}} {{{{fan_out_no}}}} {{{{fan_out_no | object.typeof}}}}'
");
            JToken.Parse(result.Output).SelectTokens("$..*").OfType<JValue>().Select(value => (string)value).Should().Equal(
                "1a 1-1-1 string", "1a 1-1-2 string", "1b 1-2-1 string", "1b 1-2-2 string",
                "2a 2-1-1 string", "2a 2-1-2 string", "2b 2-2-1 string", "2b 2-2-2 string");
        }

        [Fact]
        public void FanOutNo_IsBlankWithoutAFanOut()
            => RunWell("sequence:\n  - name: only\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '[{{fan_out_no}}]'").Output.Should().Contain("[]");

        [Fact]
        public void FanOutNo_InTheFailHole_IsTheFailedSteps()
        {
            Run(@"
fail_hole:
  is_silent_on_stderr: true
  is_fail_to_sequence: true
  sequence:
    - name: first
      save:
        filename: 'first {{fan_out_no}}.txt'
    - name: each
      is_fan_out: true
      fan_out_model: '{{[7, 8]}}'
      save:
        filename: 'each {{fan_out_no}}.txt'
sequence:
  - name: start
    is_fan_out: true
    fan_out_model: '{{1..3}}'
    transform:
      new_model_template: '{{model}}'
  - name: odd fails
    check:
      pass_template: '{{model == 2}}'
").IsSuccess.Should().BeFalse();

            Directory.GetFiles(folder, "*.txt").Select(Path.GetFileName).Should().BeEquivalentTo(
                "first 1.txt", "each 1-1.txt", "each 1-2.txt", "first 3.txt", "each 3-1.txt", "each 3-2.txt");
        }

        #endregion

        #region clashes

        private static string SaveEach(string setting, string filename = "same.txt") => $@"
sequence:
  - name: start
    is_fan_out: true
    fan_out_model: '{{{{1..5}}}}'
    {setting}
    transform:
      new_model_template: '{{{{model}}}}'
  - name: write
    save:
      filename: '{filename}'
      content_template: 'item {{{{model}}}}'
";

        [Theory]
        [InlineData("fan_out_max_at_once: 1")]
        [InlineData("fan_out_max_at_once: 5")]
        public void Clash_OnlyOneItemSaves_AndTheOthersFail_SayingWhatToDo(string setting)
        {
            var result = Run("is_output_after_failure: true\n" + SaveEach(setting));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("has already saved to").And.Contain("{{fan_out_no}}").And.Contain("is_append: true");
            Saved().Should().Be($"item {(string)JArray.Parse(result.Output).Single(item => item.Type != JTokenType.Null)}");
        }

        [Fact]
        public void Clash_FirstItemsFileIsKept()
        {
            Run(SaveEach("")).Error.Should().Contain("Item 1 of a fan out").And.Contain("which item 5 would replace");
            Saved().Should().Be("item 1");
        }

        [Fact]
        public void FanOutNo_InTheFilename_GivesAFileEach()
        {
            RunWell(SaveEach("fan_out_max_at_once: 5", "item {{fan_out_no}}.txt"));
            Directory.GetFiles(folder, "item *.txt").Should().HaveCount(5);
        }

        /// <summary>A save, a later step of the same item, a retry, then a fail hole</summary>
        [Fact]
        public void SameItem_CanReplaceItsOwnFile()
        {
            var result = Run(@"
fail_hole:
  is_silent_on_stderr: true
  is_fail_to_sequence: true
  sequence:
    - name: failed
      save:
        filename: 'item {{fan_out_no}}.txt'
        content_template: '{{model.sequence_item_run.TextResponse}} failed'
sequence:
  - name: before
    save:
      filename: 'item 1.txt'
      content_template: before
  - name: start
    is_fan_out: true
    fan_out_model: '{{1..2}}'
    transform:
      new_model_template: '{{model}}'
      save:
        filename: 'item {{fan_out_no}}.txt'
  - name: later
    max_retries: 1
    retry_type: fast-backoff
    check:
      pass_template: '{{model == 1 && sequence_item_run.ActionExecuteCount == 2}}'
      saves:
        - filename: 'item {{fan_out_no}}.txt'
          content_template: 'later {{sequence_item_run.ActionExecuteCount}}'
");
            result.IsSuccess.Should().BeFalse("item 2 fails on purpose");
            Saved("item 1.txt").Should().Be("later 2");
            Saved("item 2.txt").Should().Be("False failed");
        }

        /// <summary>Trying again can't help, and would send the request again. Item 2's first request fails, which is still worth a retry</summary>
        [Theory]
        [InlineData(false, "/1", "/2")]
        [InlineData(true, "/1", "/2", "/2")]
        public void Clash_IsNotRetried_ButOtherFailsAre(bool isFirstRequestFailing, params string[] expectedRequests)
        {
            var requests = new List<string>();
            var result = Run(AppendReplies.Replace("is_append: true", "is_append: false").Replace("    http:", "    max_retries: 3\n    retry_type: fast-backoff\n    http:").Replace("1..3", "1..2"),
                new WatchingApi(path =>
                {
                    requests.Add(path);
                    return Task.FromResult(!isFirstRequestFailing || path == "/1" || requests.Count > 2);
                }));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("has already saved to");
            requests.Should().Equal(expectedRequests);
        }

        #endregion

        #region is_append

        [Fact]
        public void Append_StartsAfreshEachRun_AndCanFollowAnOrdinarySave()
        {
            const string title = @"
  - name: title
    save:
      filename: same.txt
      content_template: |
        Title
", each = @"
  - name: each
    is_fan_out: true
    fan_out_model: '{{1..12}}'
    save:
      filename: same.txt
      is_append: true
      content_template: '{{fan_out_no}},'
";
            RunWell($"sequence:{title}{each}");
            RunWell($"sequence:{title}{each}");
            Saved().Should().Be("Title\n1,2,3,4,5,6,7,8,9,10,11,12,");

            RunWell($"sequence:{each}");
            Saved().Should().Be("1,2,3,4,5,6,7,8,9,10,11,12,");
        }

        private const string AppendReplies = @"
sequence:
  - name: get
    is_fan_out: true
    fan_out_model: '{{1..3}}'
    fan_out_max_at_once: 1
    http:
      method: get
      url: http://canned/{{model}}
      save:
        filename: same.txt
        is_append: true
        content_template: |
          item {{fan_out_no}} έ
";

        /// <summary>Item 3 saves first, then 2, then 1</summary>
        [Fact]
        public void Append_IsInTheListsOrder_WhicheverFinishesFirst()
        {
            async Task<bool> ReplyAsync(string path)
            {
                var waitFor = path switch { "/1" => "item 2", "/2" => "item 3", _ => null };
                for (var i = 0; waitFor is not null && !Read().Contains(waitFor); i++)
                {
                    if (i > 1500)
                        throw new TimeoutException($"Never saw {waitFor}");
                    await Task.Delay(20);
                }
                return true;
            }

            string Read()
            {
                if (!File.Exists(InFolder("same.txt")))
                    return "";
                try
                {
                    using var reader = new StreamReader(new FileStream(InFolder("same.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                    return reader.ReadToEnd();
                }
                catch (IOException)
                {
                    return "";
                }
            }

            RunWell(AppendReplies.Replace("at_once: 1", "at_once: 3"), new WatchingApi(ReplyAsync));
            Saved().Should().Be("item 1 έ\nitem 2 έ\nitem 3 έ\n");
        }

        /// <summary>The second save fails the first attempt, after the first save has already added to the file</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void Append_ARetryReplacesItsOwnPiece(int atOnce)
        {
            RunWell($@"
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{{{1..3}}}}'
    fan_out_max_at_once: {atOnce}
    max_retries: 1
    retry_type: fast-backoff
    transform:
      new_model_template: '{{{{model}}}}'
      saves:
        - filename: same.txt
          is_append: true
          content_template: '{{{{fan_out_no}}}}{{{{if sequence_item_run.ActionExecuteCount == 1}}}} is much longer at first{{{{end}}}},'
        - filename: same.txt
          is_append: true
          content_template: '{{{{if sequence_item_run.ActionExecuteCount == 1; this_model.nothing.here; end}}}}second;'
");
            Saved().Should().Be("1,second;2,second;3,second;");
        }

        [Fact]
        public void Append_Binary_JoinsTheExactBytes()
        {
            byte[] first = { 0xFF, 0xFB, 0, 13, 10 }, second = { 0xEF, 0xBB, 0xBF, 0x80, 0 };
            File.WriteAllBytes(InFolder("a.mp3"), first);
            File.WriteAllBytes(InFolder("b.mp3"), second);

            RunWell(@"
sequence:
  - name: join
    is_fan_out: true
    fan_out_model: '{{[""a"", ""b""]}}'
    load:
      binary: '{{model}}.mp3'
      save:
        filename: both.mp3
        is_content_binary: true
        is_append: true
");
            File.ReadAllBytes(InFolder("both.mp3")).Should().Equal(first.Concat(second));
        }

        [Fact]
        public void Append_InTheFailHole_HasEveryFail()
        {
            Run(@"
fail_hole:
  is_silent_on_stderr: true
  is_fail_to_sequence: true
  sequence:
    - name: note
      save:
        filename: same.txt
        is_append: true
        content_template: 'failed {{fan_out_no}},'
sequence:
  - name: start
    is_fan_out: true
    fan_out_model: '{{1..4}}'
    fan_out_max_at_once: 4
    check:
      pass_template: '{{model == 2}}'
").IsSuccess.Should().BeFalse();

            Saved().Should().Be("failed 1,failed 3,failed 4,");
        }

        [Fact]
        public void Append_FileThatSomethingElseChanged_Fails_AndIsLeftAlone()
        {
            var requests = new List<string>();
            var result = Run(AppendReplies.Replace("    http:", "    max_retries: 3\n    retry_type: fast-backoff\n    http:").Replace("1..3", "1..2"), new WatchingApi(path =>
            {
                requests.Add(path);
                if (path == "/2")
                    File.AppendAllText(InFolder("same.txt"), "not ours");
                return Task.FromResult(true);
            }));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("something else has changed it");
            requests.Should().Equal(new[] { "/1", "/2" }, "a retry can't put it right");
            Saved().Should().Be("item 1 έ\nnot ours");
        }

        [Fact]
        public void Append_FileThatSomethingElseTookAway_StartsAgain()
        {
            RunWell(AppendReplies, new WatchingApi(path =>
            {
                if (path == "/2")
                    File.Delete(InFolder("same.txt"));
                return Task.FromResult(true);
            }));

            File.ReadAllText(InFolder("same.txt"), new UTF8Encoding(false)).Replace("\r", "").Should().Be("item 2 έ\nitem 3 έ\n");
        }

        #endregion
    }
}
