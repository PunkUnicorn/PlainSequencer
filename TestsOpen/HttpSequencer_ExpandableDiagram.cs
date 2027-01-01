using FluentAssertions;
using PlainSequencer.Options;
using PlainSequencer.Script;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The expandable groups in the sequence diagrams, and --no-expandable. These run whole scripts.
    /// </summary>
    public class HttpSequencer_ExpandableDiagram
    {
        private static SequenceItem Transform(string name, string template, bool isText = false)
            => new SequenceItem { name = name, transform = new Transform { new_model_template = template, is_new_model_plain_text = isText } };

        private static SequenceItem Check(string name, string template, bool isArray = false)
            => new SequenceItem { name = name, fan_out_model = isArray ? "{{model}}" : null, check = new Check { pass_template = template } };

        private static ScriptRunner.Result Run(bool isNoExpandable, params SequenceItem[] items)
            => ScriptRunner.Run(new CommandLineOptions
            {
                IsNoExpandable = isNoExpandable,
                Direct = new SequenceScript { name = "diagram", sequence = items.ToList() }
            });

        /// <summary>The diagram, as it was written out. It comes after the progress messages</summary>
        private static string[] Diagram(ScriptRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            var progress = result.Progress.Replace("\r", "");
            return progress.Substring(progress.IndexOf("title diagram")).TrimEnd().Split('\n');
        }

        private static readonly SequenceItem[] FanOut =
        {
            Transform("list", @"[ { ""letter"": ""Romans"", ""book"": 45 }, { ""letter"": ""Corinthians"", ""book"": 46 } ]"),
            Check("has-a-book", "{{model.book > 0}}", isArray: true)
        };

        [Fact]
        public void Success_KeepsArrowsInView_AndCollapsesTheRest()
        {
            var diagram = string.Join("\n", Diagram(Run(false, FanOut)));

            const string data = @"{\n  ""letter"": ""Corinthians"",\n  ""book"": 46\n}";
            diagram.Should().Contain(string.Join("\n",
                @"list->has a book:""letter"": ""Corinthians""",
                @"expandable+ ""letter"": ""Corinthians""",
                $"note over has a book:{data}",
                "end",
                "expandable+ Fan out 2 - Passed",
                @$"note over has a book://Fan out 2//\nPassed.\nWith template:\n{{{{model.book > 0}}}}\nWith model:\n{data}",
                "end"));
            diagram.Should().Contain("has a book->Result:2 items\nexpandable+ 2 items\n");
        }

        [Fact]
        public void Success_WithNoExpandable_HasNoGroups()
        {
            var diagram = Diagram(Run(true, FanOut));

            diagram.Should().NotContain(line => line.StartsWith("expandable") || line == "end");
            diagram.Should().Contain(@"list->has a book:{\n  ""letter"": ""Corinthians"",\n  ""book"": 46\n}");
        }

        [Theory]
        [InlineData(@"{ ""results"": [ 1 ], ""id"": 2 }", @"""results"": 1 item")]
        [InlineData(@"{ ""place"": { ""a"": 1, ""b"": 2 } }", @"""place"": 2 fields")]
        [InlineData(@"{ ""gone"": null }", @"""gone"": null")]
        [InlineData("[ 1, 2, 3 ]", "3 items")]
        [InlineData("[]", "empty")]
        [InlineData("{}", "empty")]
        public void DataTitle_SumsUpTheModel(string model, string expectedTitle)
        {
            var diagram = Diagram(Run(false, Transform("make", model), Check("check", "true")));

            diagram.Should().ContainInOrder($"make->check:{expectedTitle}", $"expandable+ {expectedTitle}");
        }

        [Fact]
        public void DataTitle_OfText_IsItsFirstLineCutShort()
        {
            var longLine = new string('x', 100);

            var diagram = Diagram(Run(false, Transform("make", $"\n{longLine}\nmore", isText: true), Check("check", "true")));

            diagram.Should().Contain($"make->check:{new string('x', 57)}...");
        }

        [Fact]
        public void DataTitle_OfTextThatLooksLikeAColour_IsQuoted()
        {
            var diagram = Diagram(Run(false, Transform("make", "#red alert", isText: true)));

            diagram.Should().Contain("expandable+ \"#red alert\"");
        }

        [Fact]
        public void DataNoLongerThanItsTitle_HasNoGroup()
        {
            var diagram = Diagram(Run(false, Transform("make", "hi", isText: true)));

            diagram.Last().Should().Be("make->Result:hi");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Fail_FollowsTheSameOption(bool isNoExpandable)
        {
            var result = Run(isNoExpandable, Transform("make", "hi", isText: true), Check("never", "false"));

            result.IsSuccess.Should().BeFalse();
            var error = result.Error.Replace("\r", "").TrimEnd().Split('\n');
            error.Should().Contain("make-xnever:hi");
            error.Count(line => line.StartsWith("expandable")).Should().Be(isNoExpandable ? 0 : 1);
            error.Count(line => line == "end").Should().Be(isNoExpandable ? 0 : 1);
            if (!isNoExpandable)
                error.First().Should().StartWith("expandable+ never");
        }

        [Fact]
        public void Fail_WithItsOwnTemplate_IsLeftAlone()
        {
            var result = ScriptRunner.Run(new CommandLineOptions
            {
                IsNoExpandable = true,
                Direct = new SequenceScript
                {
                    fail_hole = new SequenceScript.FailHole { stderr_template = "expandable+ mine\nend" },
                    sequence = new List<SequenceItem> { Check("never", "false") }
                }
            });

            result.Error.Replace("\r", "").Should().Be("expandable+ mine\nend\n");
        }
    }
}
