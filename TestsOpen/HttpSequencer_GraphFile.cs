using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// --graph-file. These run whole scripts. The images and the interactive page need Edge on Windows, or Chrome on Linux, but not Graphviz
    /// </summary>
    public class HttpSequencer_GraphFile : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_GraphFile() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string DotFile => Path.Combine(folder, "run.dot");

        private string HtmlFile => Path.Combine(folder, "run.html");

        private ScriptRunner.Result Run(string yaml, string[] args = null, string[] hide = null, bool isDot = true, bool isHtml = false)
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, yaml);
            return ScriptRunner.Run(new CommandLineOptions { YamlFile = filename, Args = args, GraphFiles = isDot ? new[] { DotFile } : null, HtmlFile = isHtml ? HtmlFile : null, Hide = hide });
        }

        /// <summary>Checks that every line is DOT that Graphviz can read, so that no data has got out of its quotes</summary>
        private string ReadDot()
        {
            const string value = @"(?:""(?:[^""\\]|\\.)*""|[a-z0-9.]+)";
            var attribute = $"[a-z]+={value}";
            var attributes = $@"\[{attribute}(?:, {attribute})*\]";
            var line = new Regex($@"^ *(?:|digraph run \{{|subgraph cluster_fail_hole \{{|\}}|(?:{attribute}; ?)+|(?:graph|node|edge|result|step\d+) {attributes};|step\d+ -> (?:result|step\d+) {attributes};)$");

            var dot = File.ReadAllText(DotFile);
            dot.Split('\n').Should().OnlyContain(text => line.IsMatch(text));
            dot.Count(letter => letter == '{').Should().BeGreaterThan(0);
            return dot;
        }

        private const string FansOut = @"
name: my run
sequence:
  - name: make
    transform:
      new_model_template: '[ ""one"", ""two"" ]'
  - name: each
    is_fan_out: true
    transform:
      is_new_model_plain_text: true
      new_model_template: 'got {{model}}'
";

        [Fact]
        public void FanOut_HasAStepForEachItem_AndTheyAllEndAtTheResult()
        {
            Run(FansOut).IsSuccess.Should().BeTrue();

            var dot = ReadDot();
            dot.Should().ContainAll("label=\"my run\\nSucceeded in", "after 3 steps", "step1 [label=\"make\\ntransform, ", "step2 [label=\"each\\n1 of 2, transform, ", "step3 [label=\"each\\n2 of 2, transform, ",
                "step1 -> step2 [label=\" one\"]", "step1 -> step3 [label=\" two\"]", "step2 -> result [label=\" got one\"]", "step3 -> result [label=\" got two\"]", "Result\\n2 items");
            dot.Should().NotContain("step1 -> result").And.NotContain("Fail");
        }

        [Fact]
        public void OtherOutput_IsTheSame()
        {
            var with = Run(FansOut);
            var without = Run(FansOut, isDot: false);

            with.Output.Should().Be(without.Output);
            with.Error.Should().Be(without.Error);
            File.ReadAllBytes(DotFile).First().Should().Be((byte)'d', "there is no byte order mark");
        }

        [Fact]
        public void WebPage_CanBeWrittenToo()
        {
            Run(FansOut, isHtml: true);

            ReadDot().Should().StartWith("digraph");
            File.ReadAllText(HtmlFile).Should().StartWith("<!DOCTYPE html>");
        }

        [Fact]
        public void Fail_IsShown_AndLeadsToItsOwnFailHole()
        {
            Run(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tidy up
      transform:
        new_model_template: '1'
    - name: tidy more
      transform:
        new_model_template: '2'
sequence:
  - name: each
    is_fan_out: true
    fan_out_model: '{{1..3}}'
    max_retries: 1
    retry_type: fast-backoff
    check:
      pass_template: '{{model == 2}}'
      fail_info_template: 'not {{model}}'
").IsSuccess.Should().BeFalse();

            // The fail hole runs straight after each fail, so the steps are: 1, its fail hole, 2, 3, then its fail hole
            var dot = ReadDot();
            dot.Should().ContainAll("2 of 3 steps failed", "1 of 3, check, 2 tries, ", "Fail message: not 1", "Fail message: not 3", "subgraph cluster_fail_hole",
                "step1 -> step2 [style=dashed", "step2 -> step3 [label=\" 1\"]", "step5 -> step6 [style=dashed", "step6 -> step7 [label=\" 1\"]");
            dot.Should().NotContain("result", "there isn't one without is_output_after_failure");
        }

        [Fact]
        public void WholeRunStopping_IsStillWritten()
        {
            Action run = () => Run("fail_hole:\n  stderr_template: '{{nope.nope}}'\nsequence:\n  - name: fails\n    check:\n      pass_template: 'false'\n");

            run.Should().Throw<InvalidOperationException>();
            ReadDot().Should().ContainAll("Failed after", "nope.nope", "fails");
        }

        [Fact]
        public void TextThatDotWouldReadAsItsOwn_IsEscaped()
        {
            Run(@"
name: 'a ""b"" \N &lt; {c} [d]; é'
sequence:
  - name: 'x"" -> y'
    transform:
      new_model_template: '{ ""path"": ""c:\\new"" }'
  - name: next
    transform:
      new_model_template: '1'
");

            ReadDot().Should().Contain(@"a \""b\"" \\N &amp;lt; {c} [d]; é\n").And.Contain(@"x\"" -> y\n").And.Contain(@"[label="" \""path\"": \""c:\\\\new\""""]");
        }

        [Fact]
        public void SecretArgs_AreHidden_EvenWhenCutShort()
        {
            // Long enough that the title is cut in the middle of the secret
            Run(@"
sequence:
  - name: use
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{args.other}} 12345678901234567890123456789012345678901234567890 {{args.api_key}}'
", new[] { "api_key=s3cretvalue", "other=plain" }, hide: new[] { "other" });

            ReadDot().Should().Contain("(hidden) 1234").And.NotContain("s3c").And.NotContain("plain");
        }

        private string SvgFile => Path.Combine(folder, "run.svg");

        private string PngFile => Path.Combine(folder, "run.png");

        private ScriptRunner.Result RunWithFiles(string[] files, IGraphviz graphviz)
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, FansOut);
            return ScriptRunner.Run(new CommandLineOptions { YamlFile = filename, GraphFiles = files }, graphDrawer: new GraphDrawer(() => graphviz));
        }

        private static void CheckImages(IReadOnlyDictionary<string, byte[]> images)
        {
            Encoding.UTF8.GetString(images["svg"]).Should().StartWith("<?xml").And.Contain("<svg").And.Contain("café &amp; bar");

            var png = images["png"];
            png.Take(4).Should().Equal(0x89, (byte)'P', (byte)'N', (byte)'G');
            // The width and height, so that it isn't an empty picture
            png[18..20].Concat(png[22..24]).Should().Contain(size => size > 0);
            png.Length.Should().BeGreaterThan(1000);
        }

        private const string SmallGraph = "digraph { a [label=\"café &amp; bar\"]; a -> b }";

        [Fact]
        public async Task Browser_DrawsBothKindsOfImage()
        {
            var browser = BrowserGraphviz.Find();
            browser.Should().NotBeNull("the browser tests need Edge or Chrome too");

            CheckImages(await browser.DrawAsync(SmallGraph, new[] { "svg", "png" }));
        }

        [Fact]
        public async Task Browser_DotThatIsWrong_SaysWhy()
        {
            Func<Task> draw = () => BrowserGraphviz.Find().DrawAsync("digraph { a -> ", new[] { "svg" });

            (await draw.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*syntax error*");
        }

        private class NeedsGraphvizFactAttribute : FactAttribute
        {
            public NeedsGraphvizFactAttribute()
            {
                if (InstalledGraphviz.Find() is null)
                    Skip = "Graphviz isn't installed";
            }
        }

        [NeedsGraphvizFact]
        public async Task InstalledGraphviz_DrawsBothKindsOfImage()
            => CheckImages(await InstalledGraphviz.Find().DrawAsync(SmallGraph, new[] { "svg", "png" }));

        /// <summary>Stands in for Graphviz, as it may not be installed</summary>
        private string WriteProgram(string windows, string linux)
        {
            var filename = Path.Combine(folder, OperatingSystem.IsWindows() ? "dot.cmd" : "dot");
            File.WriteAllText(filename, OperatingSystem.IsWindows() ? $"@echo off\r\n{windows}\r\n" : $"#!/bin/sh\n{linux}\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(filename, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return filename;
        }

        [Fact]
        public async Task InstalledGraphviz_IsGivenTheGraph_AndEachFormat()
        {
            var program = WriteProgram("(echo %1& findstr .) > %3", "(echo $1; cat) > $3");

            var images = await new InstalledGraphviz(program).DrawAsync("digraph {}\n", new[] { "svg", "png" });

            string Lines(string format) => Encoding.UTF8.GetString(images[format]).Replace("\r", "").Trim();
            Lines("svg").Should().Be("-Tsvg\ndigraph {}");
            Lines("png").Should().Be("-Tpng\ndigraph {}");
        }

        [Fact]
        public async Task InstalledGraphviz_ThatFails_SaysWhy()
        {
            var program = WriteProgram("echo no such font 1>&2\r\nexit 3", "echo no such font >&2\nexit 3");

            Func<Task> draw = () => new InstalledGraphviz(program).DrawAsync("digraph {}", new[] { "svg" });

            (await draw.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*exit code 3*no such font*");
        }

        [Fact]
        public void SeveralFiles_AreEachWritten_FromTheRealProgram()
        {
            var script = Path.Combine(folder, "script.yml");
            File.WriteAllText(script, FansOut);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{script}\" --graph-file \"{DotFile}\" \"{SvgFile}\" \"{PngFile}\" --quiet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();
            var stdErr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            process.ExitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Result.Should().StartWith("[").And.Contain("got two");
            ReadDot().Should().Contain("my run");
            File.ReadAllText(SvgFile).Should().Contain("<svg").And.Contain("my run").And.Contain("got two");
            File.ReadAllBytes(PngFile).Length.Should().BeGreaterThan(1000);
        }

        [Fact]
        public void UnknownFormat_IsAnError_BeforeAnythingRuns()
        {
            var result = RunWithFiles(new[] { DotFile, Path.Combine(folder, "run.jpg") }, null);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("run.jpg").And.Contain(".svg").And.NotContain("run.dot");
            result.Progress.Should().BeNullOrEmpty();
            File.Exists(DotFile).Should().BeFalse();
        }

        [Fact]
        public void ImageWithNothingToDrawIt_IsAnError_ButDotDoesntNeedAnything()
        {
            var result = RunWithFiles(new[] { SvgFile }, null);
            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("run.svg").And.Contain("Graphviz, Edge or Chrome");
            result.Progress.Should().BeNullOrEmpty();

            RunWithFiles(new[] { DotFile }, null).IsSuccess.Should().BeTrue();
        }

        private string PageFile => Path.Combine(folder, "page.html");

        /// <summary>Data that would break out of a script, or an attribute, if it wasn't encoded</summary>
        private const string FailsWithNastyData = @"
name: 'my </script><b>run</b>'
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: tidy up
      transform:
        new_model_template: '{ ""why"": {{model.sequence_item_run.FailMessage | string.literal}} }'
sequence:
  - name: 'make </script>'
    transform:
      new_model_template: '[ ""</script><script>alert(1)</script>"", ""<!--<script>"" ]'
  - name: each
    is_fan_out: true
    max_retries: 1
    retry_type: fast-backoff
    check:
      pass_template: '{{model | string.starts_with ""<!""}}'
      fail_info_template: 'no {{args.api_key}} ""><img src=x onerror=alert(1)>'
";

        /// <summary>There is nothing to draw images with, as writing the page shouldn't need it</summary>
        private string WritePage(string yaml, bool isSuccess)
        {
            var filename = Path.Combine(folder, "script.yaml");
            File.WriteAllText(filename, yaml);
            var options = new CommandLineOptions { YamlFile = filename, GraphFiles = new[] { PageFile }, Args = new[] { "api_key=s3cretvalue" } };
            ScriptRunner.Run(options, graphDrawer: new GraphDrawer(() => null)).IsSuccess.Should().Be(isSuccess);
            return File.ReadAllText(PageFile);
        }

        /// <summary>Opens the page in a real browser, and gives what it read</summary>
        private string ReadPage(string actions)
        {
            var filename = Path.Combine(folder, "read.yaml");
            File.WriteAllText(filename, $"sequence:\n  - name: look\n    browser:\n      url: '{new Uri(PageFile).AbsoluteUri}'\n      actions:\n{actions}");
            var result = ScriptRunner.Run(new CommandLineOptions { YamlFile = filename }, jitBrowserStep: new JitBrowserStep(HttpSequencer_Browser.BuiltFolder));
            result.IsSuccess.Should().BeTrue(result.Error);
            return result.Output;
        }

        [Fact]
        public void InteractivePage_OnlyHasItsOwnScripts_WhateverIsInTheData()
        {
            var empty = WritePage(FansOut, true);
            var page = WritePage(FailsWithNastyData, false);

            static int Count(string text, string part) => text.Split(part).Length - 1;
            foreach (var part in new[] { "<script", "</script", "<!--", "<img", "<b>" })
                Count(page, part).Should().Be(Count(empty, part), $"{part} should be encoded in the data");
            page.Should().StartWith("<!DOCTYPE html>").And.Contain("&lt;/script&gt;").And.NotContain("alert(1)</script>");
        }

        [Fact]
        public void InteractivePage_HidesSecrets()
            => WritePage(FailsWithNastyData.Replace("my <", "{0} my <").Replace("{0}", "s3cretvalue"), false).Should().Contain("(hidden)").And.NotContain("s3cretvalue");

        [Fact]
        public void InteractivePage_HasItsLicences_AndCantLoadAnything()
            => WritePage(FansOut, true).Should().ContainAll("default-src 'none'", "Magnus Jacobsson", "Mike Bostock", "Eclipse Public License");

        [Fact]
        public void InteractivePage_Fail_ShowsWhy_AndItsFailHole()
        {
            WritePage(FailsWithNastyData, false);

            ReadPage(@"
        - click: '#fail'
        - read: { selector: '#about section:visible', name: failed }
        - click: 'g.node:has-text(""tidy up"")'
        - read: { selector: '#about section:visible', name: hole }
        - press: { selector: 'body', key: Escape }
        - read: { selector: 'g.node.failed', name: node }
        - read_all: { selector: 'g.node', name: nodes }
").Should().ContainAll("1 of 2, check, 2 tries", "Why it failed", "no (hidden)", "in the fail hole", "\"why\\", "make </script>");
        }

        [Fact]
        public void InteractivePage_Success_ShowsWhatAStepWasGiven_AndTheResult()
        {
            WritePage(FansOut, true);

            // With the keyboard too
            ReadPage(@"
        - click: 'g.node:has-text(""2 of 2"")'
        - read: { selector: '#about section:visible', name: step }
        - press: { selector: 'g.node:has-text(""Result"")', key: Enter }
        - read: { selector: '#about section:visible', name: result }
").Should().ContainAll("Given", "What it did", "got two", "got one");
        }

        private class BrokenGraphviz : IGraphviz
        {
            public Task<IReadOnlyDictionary<string, byte[]>> DrawAsync(string dot, IReadOnlyCollection<string> formats) => throw new InvalidOperationException("out of ink");
        }

        [Fact]
        public void ImageThatCantBeDrawn_KeepsEverythingElse_ButFails()
        {
            var result = RunWithFiles(new[] { PngFile, DotFile }, new BrokenGraphviz());

            result.IsSuccess.Should().BeFalse("it was asked for a file that isn't there");
            result.Error.Should().Contain("out of ink");
            result.Output.Should().Contain("got two");
            ReadDot().Should().Contain("my run");
            File.Exists(PngFile).Should().BeFalse("an empty one would look like a picture");
        }
    }
}
