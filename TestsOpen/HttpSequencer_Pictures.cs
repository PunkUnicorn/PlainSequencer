using Autofac;
using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TestsShared;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// What a script can change in its sequence diagram, web page and graph: display_icon, display_title, display_model_title and is_display_off. These run whole scripts.
    /// They check the text that is written, and not how an emoji looks, as that differs between computers
    /// </summary>
    public class HttpSequencer_Pictures : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Pictures() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private class Pictures
        {
            public bool IsSuccess;
            public string Dot;
            public string GraphPage;
            public string Railway;
            /// <summary>With its groups, or what the script's fails wrote</summary>
            public string Diagram;
            public string Error;
        }

        private CommandLineOptions MakeOptions(string yaml)
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, yaml);
            return new CommandLineOptions { YamlFile = filename };
        }

        private Pictures Draw(string yaml, string[] args = null, bool isNoExpandable = false)
        {
            string InFolder(string name) => Path.Combine(folder, name);

            var options = MakeOptions(yaml);
            options.Args = args;
            options.IsNoExpandable = isNoExpandable;
            options.HtmlFile = InFolder("railway.html");
            options.GraphFiles = new[] { InFolder("run.dot"), InFolder("run.html") };
            var result = ScriptRunner.Run(options);

            var pictures = new Pictures
            {
                IsSuccess = result.IsSuccess,
                Dot = File.ReadAllText(InFolder("run.dot")),
                GraphPage = File.ReadAllText(InFolder("run.html")),
                Railway = File.ReadAllText(InFolder("railway.html")),
                Diagram = result.Progress.Replace("\r", ""),
                Error = result.Error.Replace("\r", "")
            };

            // The page looks each one up when it draws the graph, and stops if one is missing
            static string[] Find(string text, string pattern) => Regex.Matches(text, pattern, RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
            Find(pictures.GraphPage, "<section id=\"about-(\\w+)\"").Should().BeEquivalentTo(Find(pictures.Dot, @"^ *(step\d+|result) \["));
            return pictures;
        }

        private static string Encode(string text) => WebUtility.HtmlEncode(text);

        private const string Cities = @"
sequence:
  - name: list
    transform:
      new_model_template: '[ { ""id"": 1, ""city"": ""Rome"" }, { ""id"": 2, ""city"": ""Corinth"" } ]'
  - name: get-weather
    display_icon: 🌍
    display_title: 'weather in {{model.city}}'
    display_model_title: 'city of {{model.city}}'
    is_fan_out: true
    transform:
      new_model_template: '{{peer_index}}'
  - name: last
    transform:
      new_model_template: '{{model}}'
";

        [Fact]
        public void Graph_HasEachItemsTitles_AndItsIcon()
        {
            var pictures = Draw(Cities);

            pictures.IsSuccess.Should().BeTrue(pictures.Error);
            pictures.Dot.Should().ContainAll("step2 [label=\"🌍 weather in Rome\\n1 of 2, transform, ", "[label=\"🌍 weather in Corinth\\n2 of 2, transform, ",
                "step1 -> step2 [label=\" city of Rome\"]", "[label=\" city of Corinth\"]", "step3 [label=\"last\\n");
        }

        [Fact]
        public void Pages_HaveEachItemsTitles_AndTheNameToFindItBy()
        {
            var pictures = Draw(Cities);

            pictures.Railway.Should().ContainAll("<b>1 of 2</b><span>city of Rome</span>", "<b>2 of 2</b><span>city of Corinth</span>",
                $"<b>{Encode("🌍 weather in Rome")}</b><span>get-weather, transform</span>", "<b>last</b><span>transform</span>");
            pictures.GraphPage.Should().ContainAll($"{Encode("🌍 weather in Corinth")}</h2><p class=\"when\">get-weather, 2 of 2, transform, ", "last</h2><p class=\"when\">transform, ");
        }

        [Fact]
        public void Diagram_HasTheTitlesInItsGroups_AndArrowsStillUseTheName()
        {
            var diagram = Draw(Cities).Diagram;

            diagram.Should().ContainAll("list->get weather:city of Rome\nexpandable+ city of Rome\n", "list->get weather:city of Corinth\n",
                "expandable+ Fan out 1 - weather in Rome\n", "expandable+ Fan out 2 - weather in Corinth\n", "note over get weather://Fan out 1//\\nweather in Rome\\n");
            diagram.Should().Contain("participant list\nparticipant \"🌍 get weather\" as get weather\nparticipant last\nparticipant Result\n", "they stay in the order that they ran");
        }

        [Fact]
        public void NoExpandable_KeepsAllTheData_AndStillHasTheTitle()
        {
            var diagram = Draw(Cities, isNoExpandable: true).Diagram;

            diagram.Should().Contain("list->get weather:{\\n  \"id\": 1,").And.Contain("//Fan out 1//\\nweather in Rome").And.NotContain("city of");
        }

        [Fact]
        public void WithoutAnyOfThem_OnlyTheFirstStepIsAParticipant()
        {
            var diagram = Draw(@"
sequence:
  - name: one
    display_icon: ' '
    display_title: ''
    display_model_title:
    transform: { new_model_template: '1' }
  - name: two
    transform: { new_model_template: '2' }
").Diagram;

            Regex.Matches(diagram, "^participant .*$", RegexOptions.Multiline).Select(match => match.Value).Should().Equal("participant one");
        }

        [Theory]
        [InlineData("{{model.nope.nope}}")]
        [InlineData("{{ 1 + }}")]
        [InlineData("{{model.nope}}")]
        [InlineData("{{this_model}}")]
        public void TitleWithAMistake_OrNothingInIt_GivesTheDefault_AndDoesntFailTheStep(string template)
        {
            var pictures = Draw($@"
sequence:
  - name: first
    transform: {{ new_model_template: '{{ ""id"": 7 }}' }}
  - name: second
    display_title: '{template}'
    display_model_title: '{template}'
    transform: {{ new_model_template: '2' }}
");

            pictures.IsSuccess.Should().BeTrue(pictures.Error);
            pictures.Dot.Should().Contain("step2 [label=\"second\\ntransform").And.Contain("step1 -> step2 [label=\" \\\"id\\\": 7\"]");
            pictures.Diagram.Should().Contain("first->second:\"id\": 7\n");
            pictures.Railway.Should().Contain("<b>second</b><span>transform</span>");
        }

        [Fact]
        public void Title_CanUseFilledInSettings_LikeABreadcrumb()
        {
            Draw(@"
sequence:
  - name: save it
    display_title: 'to {{sequence_item.save.filename}}'
    save: { working_directory: '" + folder.Replace('\\', '/') + @"', filename: 'file {{unique_no}}.txt', content_template: hi }
").Dot.Should().Contain("label=\"to file 1.txt\\nsave");
        }

        [Fact]
        public void SecretsInThem_AreHidden_EvenWhenCutShort_OrWithOddSpaces()
        {
            var fill = new string('x', 50);
            var pictures = Draw($@"
sequence:
  - name: first
    transform: {{ new_model_template: '1' }}
  - name: cut
    display_title: '{fill} {{{{args.api_key}}}}'
    display_model_title: '{fill} {{{{args.api_key}}}}'
    transform: {{ new_model_template: '2' }}
  - name: spaces
    display_title: '{{{{args.api_key}}}}'
    transform: {{ new_model_template: '3' }}
", new[] { "api_key=s3cret  value" });

            // The bundled scripts after the data have the same letters in them by chance
            var graphPageData = pictures.GraphPage[..pictures.GraphPage.IndexOf("<script")];
            foreach (var picture in new[] { pictures.Dot, pictures.Railway, graphPageData })
                picture.Should().Contain("(hidden)").And.NotContain("s3c");
        }

        [Fact]
        public void TextThatAnOutputWouldReadAsItsOwn_IsEscaped()
        {
            var pictures = Draw(@"
sequence:
  - name: first
    transform: { new_model_template: '{ ""id"": 1 }' }
  - name: second
    display_icon: '<i>'
    display_title: '#1 ""a"" \N <script>'
    display_model_title: |
      #red ""b""
      <b>
    transform: { new_model_template: '2' }
");

            pictures.Dot.Should().Contain(@"label=""<i> #1 \""a\"" \\N <script>\n").And.Contain(@"label="" #red \""b\"" <b>""");
            pictures.Diagram.Should().ContainAll("first->second:\"#red \"b\" <b>\"\n", "expandable+ \"#red \"b\" <b>\"\n", "expandable+ \"#1 \"a\"");
            foreach (var page in new[] { pictures.Railway, pictures.GraphPage })
                page.Should().Contain(Encode("<i> #1 \"a\" \\N <script>")).And.NotContain("<i> #1");
        }

        [Theory]
        [InlineData("🌍")]
        [InlineData("👩‍🚀")]
        [InlineData("🏛️")]
        [InlineData("🇬🇷")]
        public void TextCutShort_NeverHasPartOfAnEmoji(string emoji)
        {
            for (var before = 50; before <= 60; before++)
            {
                var start = new string('x', before);
                var title = DataSnapshot.Shorten(start + emoji + new string('y', 20));

                title.Length.Should().BeLessOrEqualTo(60);
                title.Should().EndWith("...");
                var kept = title[..^3].TrimEnd('y');
                new[] { start, start + emoji, start[..Math.Min(before, 57)] }.Should().Contain(kept);
            }
        }

        [Fact]
        public void Fail_IsStillRed_AndSaysWhy()
        {
            var pictures = Draw(@"
sequence:
  - name: first
    display_icon: 📖
    transform: { new_model_template: '{ ""id"": 1 }' }
  - name: never
    display_icon: ✅
    display_title: 'check {{model.id}}'
    display_model_title: short
    check: { pass_template: 'false' }
");

            pictures.IsSuccess.Should().BeFalse();
            pictures.Dot.Split('\n').Single(line => line.StartsWith("  step2 [")).Should().ContainAll("✅ check 1\\ncheck, ", "With pass template: 'false'", "#c4122f");
            pictures.Railway.Should().Contain($"<li class=\"stop failed\"><details><summary><span class=\"name\"><b>{Encode("✅ check 1")}</b><span>never, check</span><span class=\"fail-text\">");
            pictures.GraphPage.Should().Contain($"class=\"failed\" hidden><h2 tabindex=\"-1\">{Encode("✅ check 1")}</h2>");
            pictures.Error.Should().ContainAll("participant \"📖 first\" as first\nparticipant \"✅ never\" as never\n", "first-xnever:{\\n", "note over never:check 1\\n");
        }

        [Fact]
        public void StepsWithTheSameName_ShareTheFirstIcon()
        {
            var diagram = Draw(@"
sequence:
  - name: same
    transform: { new_model_template: '1' }
  - name: same
    display_icon: 🔍
    transform: { new_model_template: '2' }
  - name: same
    display_icon: 🏺
    transform: { new_model_template: '3' }
").Diagram;

            Regex.Matches(diagram, "^participant .*$", RegexOptions.Multiline).Select(match => match.Value)
                .Should().Equal("participant \"🔍 same\" as same", "participant Result");
        }

        [Fact]
        public void LiveUpdate_HasThem_WhileTheStepIsRunning()
        {
            var options = MakeOptions(@"
sequence:
  - name: first
    transform: { new_model_template: '{ ""city"": ""Rome"" }' }
  - name: get
    display_icon: 🌍
    display_title: 'weather in {{model.city}}'
    display_model_title: '{{model.city}}'
    http: { method: get, url: 'https://api.test/get' }
");
            ILogSequence log = null;
            GraphPageWriter.Update update = null;
            using var container = AutofacTestSession.ConfigureTestSession(options, new WatchingApi(_ =>
            {
                update = log.Read(run => GraphPageWriter.WriteUpdate(run, new SecretHider(options), -1));
                return Task.FromResult(true);
            }));
            log = container.Resolve<ILogSequence>();
            Task.Run(() => container.Resolve<IApplication>().RunAsync(null)).GetAwaiter().GetResult().Should().BeTrue();

            update.Dot.Should().Contain("label=\"🌍 weather in Rome\\nhttp, running\"").And.Contain("step1 -> step2 [label=\" Rome\"]");
            update.Details["step2"].Should().Contain($"{Encode("🌍 weather in Rome")}</h2><p class=\"when\">get, http, running</p>");
        }

        /// <summary>A script of steps that are each named after their result. Those with a dash after them aren't drawn</summary>
        private static string Steps(string names, string indent = "  ") => string.Concat(names.Split(' ').Select(name
            => $"{indent}- name: {name.TrimEnd('-')}\n{indent}  is_display_off: {(name.EndsWith('-') ? "true" : "false")}\n{indent}  transform: {{ is_new_model_plain_text: true, new_model_template: from {name.TrimEnd('-')} }}\n"));

        /// <summary>The graph's arrows, as the names they go between and their text</summary>
        private static string[] Arrows(string dot)
        {
            var names = Regex.Matches(dot, @"^ *(\w+) \[label=""([^\\""]*)", RegexOptions.Multiline).ToDictionary(node => node.Groups[1].Value, node => node.Groups[2].Value);
            return Regex.Matches(dot, @"^ *(\w+) -> (\w+) \[(?:label="" ([^""]*)""|style=(dashed))", RegexOptions.Multiline)
                .Select(arrow => $"{names[arrow.Groups[1].Value]} -> {names[arrow.Groups[2].Value]}: {arrow.Groups[3].Value}{arrow.Groups[4].Value}").ToArray();
        }

        private static string[] DiagramArrows(string diagram) => Regex.Matches(diagram, @"^\w[\w ]*-[>x]\w[\w ]*:.*$", RegexOptions.Multiline).Select(arrow => arrow.Value).ToArray();

        private static string[] Stops(string railway) => Regex.Matches(railway, @"<li class=""stop[^>]*><details[^>]*><summary><span class=""name""><b>([^<]*)</b>").Select(stop => stop.Groups[1].Value).ToArray();

        [Theory]
        [InlineData("a b- c", "a -> c: from b|c -> Result: from c", 1)]
        [InlineData("a b- c- d", "a -> d: from c|d -> Result: from d", 2)]
        [InlineData("a- b c", "b -> c: from b|c -> Result: from c", 1)]
        [InlineData("a b c-", "a -> b: from a|b -> Result: from c", 1)]
        [InlineData("a- b-", "", 2)]
        public void DisplayOff_JoinsTheArrowsAroundIt_AndIsStillCounted(string names, string expectedArrows, int leftOut)
        {
            var pictures = Draw("sequence:\n" + Steps(names));

            pictures.IsSuccess.Should().BeTrue(pictures.Error);
            var arrows = expectedArrows.Split('|', StringSplitOptions.RemoveEmptyEntries);
            Arrows(pictures.Dot).Should().Equal(arrows);
            DiagramArrows(pictures.Diagram).Should().Equal(arrows.Select(arrow => arrow.Replace(" -> ", "->").Replace(": ", ":")));

            var drawn = names.Split(' ').Where(name => !name.EndsWith('-')).ToArray();
            Stops(pictures.Railway).Should().Equal(drawn.Append("Result"));

            var count = $"after {names.Split(' ').Length} steps, {leftOut} not drawn";
            pictures.Dot.Should().Contain(count);
            pictures.Railway.Should().Contain(count);
            pictures.GraphPage.Should().Contain(count);
            pictures.Diagram.Should().NotContain("participant \n").And.NotContain("over b-");
        }

        [Fact]
        public void DisplayOff_False_ChangesNothing()
        {
            var pictures = Draw("sequence:\n" + Steps("a b"));

            pictures.Dot.Should().Contain("after 2 steps\"").And.NotContain("not drawn");
        }

        [Fact]
        public void DisplayOff_BesideFanOuts_KeepsEachItemsLine()
        {
            var pictures = Draw(@"
sequence:
  - name: list
    transform: { new_model_template: '[ ""one"", ""two"" ]' }
  - name: before
    is_display_off: true
    transform: { new_model_template: '{{model | object.to_json}}' }
  - name: each
    is_fan_out: true
    transform: { is_new_model_plain_text: true, new_model_template: 'got {{model}}' }
  - name: inside
    is_display_off: true
    transform: { is_new_model_plain_text: true, new_model_template: 'then {{model}}' }
  - name: last
    transform: { is_new_model_plain_text: true, new_model_template: 'last {{model}}' }
");

            pictures.IsSuccess.Should().BeTrue(pictures.Error);
            Arrows(pictures.Dot).Should().BeEquivalentTo("list -> each: one", "each -> last: then got one", "list -> each: two", "each -> last: then got two",
                "last -> Result: last then got one", "last -> Result: last then got two");
            DiagramArrows(pictures.Diagram).Should().Equal("list->each:one", "each->last:then got one", "list->each:two", "each->last:then got two", "last->Result:2 items");
            Stops(pictures.Railway).Should().Equal("list", "each", "last", "each", "last", "Result");
            pictures.Railway.Should().Contain("Once for each of 2 items").And.Contain("after 8 steps, 3 not drawn");
        }

        [Theory]
        [InlineData("x- y", "b -> y: dashed")]
        [InlineData("x y-", "b -> x: dashed")]
        [InlineData("x y- z", "x -> z: from y|b -> x: dashed")]
        [InlineData("x- y-", "")]
        public void DisplayOff_InTheFailHole_StillLeadsFromTheFail(string holeNames, string expectedHoleArrows)
        {
            var pictures = Draw("fail_hole:\n  is_fail_to_sequence: true\n  sequence:\n" + Steps(holeNames, "    ")
                + "sequence:\n" + Steps("a") + "  - name: b\n    check: { pass_template: 'false' }\n");

            pictures.IsSuccess.Should().BeFalse();
            Arrows(pictures.Dot).Should().Equal(new[] { "a -> b: from a" }.Concat(expectedHoleArrows.Split('|', StringSplitOptions.RemoveEmptyEntries)));
            Stops(pictures.Railway).Should().Equal(new[] { "a", "b", "Result" }.Concat(holeNames.Split(' ').Where(name => !name.EndsWith('-'))));
            pictures.Railway.Contains("<h2>Fail hole</h2>").Should().Be(holeNames != "x- y-");
            pictures.Dot.Contains("cluster_fail_hole").Should().Be(holeNames != "x- y-");
        }

        [Fact]
        public void DisplayOff_ThatFails_IsDrawnAnyway()
        {
            var pictures = Draw("is_output_after_failure: true\nsequence:\n" + Steps("a b-")
                + "  - name: breaks\n    is_display_off: true\n    is_continue_on_failure: true\n    check: { pass_template: 'false' }\n" + Steps("c- d"));

            pictures.IsSuccess.Should().BeFalse();
            Arrows(pictures.Dot).Should().Equal("a -> breaks: from b", "breaks -> d: from c", "d -> Result: from d");
            pictures.Dot.Should().Contain("1 of 5 steps failed, 2 not drawn").And.Contain("#c4122f");
            Stops(pictures.Railway).Should().Equal("a", "breaks", "d", "Result");
            pictures.Error.Should().Contain("a-xbreaks:from b").And.NotContain("->b");
        }

        [Fact]
        public void DisplayOff_WithFanOut_IsAnError_BeforeAnythingRuns()
        {
            var result = ScriptRunner.Run(MakeOptions(@"
sequence:
  - name: each
    is_fan_out: true
    is_display_off: true
    transform: { new_model_template: '1' }
"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("'each' has is_fan_out and is_display_off");
            result.Progress.Should().BeEmpty();
        }

        [Fact]
        public void DisplayOff_OnLive_IsOnlySent_OnceItFails()
        {
            var options = MakeOptions(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tell someone
      http: { method: get, url: 'https://api.test/tell' }
sequence:
  - name: first
    transform: { new_model_template: '1' }
  - name: quiet
    is_display_off: true
    http: { method: get, url: 'https://api.test/quiet' }
");
            ILogSequence log = null;
            GraphPageWriter.Update running = null, failed = null;
            GraphPageWriter.Update Update(int version) => log.Read(run => GraphPageWriter.WriteUpdate(run, new SecretHider(options), version));
            using var container = AutofacTestSession.ConfigureTestSession(options, new WatchingApi(path =>
            {
                if (path == "/tell")
                    failed = Update(running.Version);
                else
                    running = Update(-1);
                return Task.FromResult(path == "/tell");
            }));
            log = container.Resolve<ILogSequence>();
            Task.Run(() => container.Resolve<IApplication>().RunAsync(null)).GetAwaiter().GetResult().Should().BeFalse();

            running.Heading.Should().Contain("Running. 2 steps so far, 1 not drawn");
            running.Details.Keys.Should().Equal("step1");
            running.Dot.Should().NotContain("step2").And.NotContain("quiet");

            failed.Heading.Should().Contain("Running. 2 steps so far, 1 failed<");
            failed.Details.Keys.Should().Equal("step2", "step3");
            Arrows(failed.Dot).Should().Equal("first -> quiet: 1", "quiet -> tell someone: dashed");
        }
    }
}
