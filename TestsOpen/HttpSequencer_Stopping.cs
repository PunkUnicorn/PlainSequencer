using FluentAssertions;
using PlainSequencer;
using PlainSequencer.Options;
using PlainSequencer.Stuff;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// Stopping a run partway, such as with Ctrl+C, and what is left if PlainSequencer is killed. Most of these run whole recipes, and stop them as the program's own signals do
    /// </summary>
    public class HttpSequencer_Stopping : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");
        private readonly RunStopper stopper = new RunStopper();

        public HttpSequencer_Stopping() => Directory.CreateDirectory(folder);

        /// <summary>A program runs in this folder, and Windows won't delete it until that has gone, which can be a moment after it's told to. It's less than the minute that the program takes by itself, so this also checks that it was ended</summary>
        public void Dispose()
        {
            for (var left = Stopwatch.StartNew(); ; Thread.Sleep(50))
            {
                try
                {
                    Directory.Delete(folder, true);
                    return;
                }
                catch (IOException) when (left.Elapsed < TimeSpan.FromSeconds(30))
                {
                    // Try again
                }
            }
        }

        private string InFolder(string name) => Path.Combine(folder, name);
        private string Read(string name) => File.ReadAllText(InFolder(name));
        private string Write(string name, string yaml)
        {
            File.WriteAllText(InFolder(name), yaml);
            return InFolder(name);
        }

        private const string FailHole = @"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: hole
      transform: { new_model_template: '1' }
";

        /// <summary>Requests to /stop wait until the run is stopped, and the others succeed unless they're to /fail</summary>
        private RecipeRunner.Result Run(string steps, Typist typist = null)
        {
            var result = RecipeRunner.Run(
                new CommandLineOptions { YamlFile = Write("main.yaml", $"name: my run\nrun_id: r1\nsequence:\n{steps}{FailHole}"), HtmlFile = InFolder("run.html"), GraphFiles = new[] { InFolder("run.dot"), InFolder("graph.html") } },
                new WatchingApi(async path =>
                {
                    if (path == "/stop")
                    {
                        stopper.TryStop().Should().BeTrue();
                        await Task.Delay(Timeout.Infinite, stopper.Token);
                    }
                    return path != "/fail";
                }),
                keyboard: typist, typingLine: typist?.Line, stopper: stopper);

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().NotContain("hole").And.NotContain("Failed");
            return result;
        }

        private async Task StopOnceAsync(Func<bool> isReady)
        {
            while (!isReady())
                await Task.Delay(5);
            stopper.TryStop().Should().BeTrue();
        }

        private async Task StopLaterAsync(int milliseconds)
        {
            await Task.Delay(milliseconds);
            stopper.TryStop();
        }

        [Fact]
        public void Stopped_StartsNothingElse_AndThePicturesHaveWhatHappenedSoFar()
        {
            var result = Run(@"
  - name: first
    transform: { new_model_template: '1' }
  - name: waits
    max_retries: 3
    http: { method: get, url: 'https://api.test/stop' }
  - name: never
    transform: { new_model_template: '1' }
");
            result.Error.Trim().Should().Be("Stopped before the recipe finished. The pictures have what happened so far");
            result.Output.Should().BeEmpty();
            result.Progress.Should().Contain("waits https://api.test/stop - Stopped").And.NotContain("never");

            Read("run.html").Should().Contain("Stopped partway, after").And.Contain("2 steps started").And.Contain("class=\"stop stopped\"")
                .And.Contain("The run was stopped while this was partway through").And.Contain("because the run was stopped partway").And.NotContain("class=\"stop failed").And.NotContain("never");
            Read("run.dot").Should().Contain("my run\\nStopped partway, after").And.MatchRegex(@"waits\\nhttp, stopped after .*class=stopped");
            Read("graph.html").Should().Contain("Stopped partway, after").And.Contain("http, stopped after");
        }

        [Fact]
        public void AFailBeforeIt_IsStillAFail()
        {
            var steps = @"
  - name: fails
    is_continue_on_failure: true
    http: { method: get, url: 'https://api.test/fail' }
  - name: waits
    http: { method: get, url: 'https://api.test/stop' }
";
            var result = RecipeRunner.Run(
                new CommandLineOptions { YamlFile = Write("main.yaml", $"sequence:\n{steps}"), HtmlFile = InFolder("run.html") },
                new WatchingApi(async path =>
                {
                    if (path == "/fail")
                        return false;
                    stopper.TryStop();
                    await Task.Delay(Timeout.Infinite, stopper.Token);
                    return true;
                }), stopper: stopper);

            result.IsSuccess.Should().BeFalse();
            Read("run.html").Should().Contain("2 steps started, 1 failed").And.Contain("class=\"stop failed\"").And.Contain("class=\"stop stopped\"");
        }

        [Fact]
        public void AWaitToRetry_IsCutShort_AndSaysWhyItWasWaiting()
        {
            var requests = 0;
            var result = RecipeRunner.Run(
                new CommandLineOptions { YamlFile = Write("main.yaml", "sequence:\n  - name: retries\n    max_retries: 20\n    retry_type: slow-backoff\n    http: { method: get, url: 'https://api.test/' }\n"), HtmlFile = InFolder("run.html") },
                new WatchingApi(path =>
                {
                    Interlocked.Increment(ref requests);
                    // The wait is a second or more
                    _ = StopLaterAsync(200);
                    return Task.FromResult(false);
                }), stopper: stopper);

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().Contain("Stopped").And.NotContain("Failed");
            requests.Should().Be(1);
            Read("run.html").Should().Contain("Http response status code: InternalServerError");
        }

        [Fact]
        public void AWaitToRepeat_IsCutShort()
        {
            Run(@"
  - name: repeats
    repeat_until: '{{repeat_no == 2}}'
    repeat_wait_seconds: 100000
    transform: { new_model_template: '{{if repeat_no == 1}}1{{end}}' }
", new Typist(), () => File.Exists(InFolder("run.dot")), 200).Progress.Should().Contain("repeats - Stopped");
        }

        private RecipeRunner.Result Run(string steps, Typist typist, Func<bool> isReady, int extraWait = 0)
        {
            var isEnded = false;
            _ = Task.Run(async () =>
            {
                while (!isReady())
                    await Task.Delay(5);
                await Task.Delay(extraWait);
                // It may not have got as far as its first step yet
                while (!Volatile.Read(ref isEnded) && !stopper.TryStop())
                    await Task.Delay(5);
            });
            var result = Run(steps, typist);
            Volatile.Write(ref isEnded, true);
            return result;
        }

        [Fact]
        public void AQuestion_IsPutAway()
        {
            var typist = new Typist();
            var result = Run("  - name: look\n    ask: { question: 'Is it right?' }\n", typist, () => typist.Shown.Length > 0);

            result.Progress.Should().Contain("The run was stopped").And.Contain("look - Stopped");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void AFanOut_DoesntStartItsOtherItems(int atOnce)
        {
            var steps = $@"
  - name: each
    is_fan_out: true
    fan_out_model: '{{{{1..50}}}}'
    fan_out_max_at_once: {atOnce}
    http: {{ method: get, url: 'https://api.test/{{{{model}}}}' }}
";
            var result = RecipeRunner.Run(
                new CommandLineOptions { YamlFile = Write("main.yaml", $"sequence:\n{steps}"), HtmlFile = InFolder("run.html") },
                new WatchingApi(async _ =>
                {
                    stopper.TryStop();
                    await Task.Delay(Timeout.Infinite, stopper.Token);
                    return true;
                }), stopper: stopper);

            result.IsSuccess.Should().BeFalse();
            Regex.Matches(Read("run.html"), "class=\"stop stopped\"").Count.Should().BeInRange(1, atOnce);
        }

        [Fact]
        public void ASideRun_StopsToo()
        {
            Write("side.yaml", "sequence:\n  - name: inside\n    http: { method: get, url: 'https://api.test/stop' }\n  - name: never\n    transform: { new_model_template: '1' }\n");
            var result = Run("  - name: aside\n    is_continue_on_failure: true\n    recipe: { file: side.yaml }\n  - name: after\n    transform: { new_model_template: '1' }\n");

            result.Progress.Should().Contain("inside https://api.test/stop - Stopped").And.MatchRegex("aside .*- Stopped").And.NotContain("never").And.NotContain("after");
            // The side run's page is inside the main one's
            Regex.Matches(Read("run.html"), "Stopped partway, after").Count.Should().Be(2);
        }

        /// <summary>A program that says it has started, then goes on for a minute</summary>
        private string SlowProgram => OperatingSystem.IsWindows()
            ? "exec: cmd\n      args: '/c echo a> started.txt & ping -n 60 127.0.0.1 > nul'"
            : "exec: sh\n      args: '-c \"echo a > started.txt; sleep 60; echo b\"'";

        private string SlowRecipe => $"run_id: r1\ncommand_directory: '{folder}'\nsequence:\n  - name: slow\n    run:\n      {SlowProgram}\n  - name: never\n    transform: {{ new_model_template: '1' }}\n";

        private bool HasStarted => File.Exists(InFolder("started.txt"));

        private static int FindProcess(string progress) => int.Parse(Regex.Match(progress, @"r1 - slow - Running (cmd|sh) as process (\d+)").Groups[2].Value);

        private static bool IsProcessThere(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Windows can take a moment to end a program after it has been told to</summary>
        private static bool IsProcessGone(int id) => SpinWait.SpinUntil(() => !IsProcessThere(id), TimeSpan.FromSeconds(30));

        [Fact]
        public void AProgram_IsEnded()
        {
            _ = StopOnceAsync(() => HasStarted);
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = Write("main.yaml", SlowRecipe) }, stopper: stopper);

            result.IsSuccess.Should().BeFalse();
            result.Error.Trim().Should().Be("Stopped before the recipe finished");
            result.Progress.Should().Contain("Stopped").And.NotContain("never");
            IsProcessGone(FindProcess(result.Progress)).Should().BeTrue();
        }

        [Fact]
        public void ThereIsNothingToStop_BeforeOrAfterTheSteps()
        {
            stopper.TryStop().Should().BeFalse();

            RecipeRunner.Run(new CommandLineOptions { YamlFile = Write("main.yaml", "sequence:\n  - name: a\n    transform: { new_model_template: '1' }\n") }, stopper: stopper).IsSuccess.Should().BeTrue();

            stopper.TryStop().Should().BeFalse();
            stopper.IsStopped.Should().BeFalse();
        }

        private Process StartProgram()
            => Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" --yaml \"{Write("main.yaml", SlowRecipe)}\" --html-file \"{InFolder("run.html")}\" --graph-file \"{InFolder("graph.html")}\" \"{InFolder("run.dot")}\" --progress-file \"{InFolder("progress.txt")}\"")
            {
                RedirectStandardError = true
            });

        private string ReadProgress()
        {
            // The program still has it open
            using var file = new StreamReader(new FileStream(InFolder("progress.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return file.ReadToEnd();
        }

        /// <summary>On Windows only the keyboard, or closing the window, can do this, so it isn't tested there</summary>
        [Theory]
        [InlineData("INT")]
        [InlineData("TERM")]
        [InlineData("HUP")]
        public async Task CommandLine_ASignal_StopsTheRun(string signal)
        {
            if (OperatingSystem.IsWindows())
                return;

            using var process = StartProgram();
            while (!HasStarted)
                await Task.Delay(10);

            Process.Start("kill", $"-{signal} {process.Id}").WaitForExit();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            process.ExitCode.Should().Be(130);
            error.Trim().Should().Be("Stopped before the recipe finished. The pictures have what happened so far");
            Read("run.html").Should().Contain("Stopped partway");
            Read("progress.txt").Should().StartWith($"PlainSequencer is process {process.Id}").And.Contain("slow sh - Stopped");
            IsProcessGone(FindProcess(Read("progress.txt"))).Should().BeTrue();
        }

        [Fact]
        public async Task CommandLine_Killed_LeavesPagesThatSaySo()
        {
            using var process = StartProgram();
            while (!HasStarted || !ReadProgress().Contains("slow - Running"))
                await Task.Delay(10);

            // Before it's over, as it's what anyone who opens them then sees too
            foreach (var page in new[] { "run.html", "graph.html", "run.dot" })
                Read(page).Should().Contain("This run didn't finish");

            process.Kill();
            await process.WaitForExitAsync();

            var program = FindProcess(ReadProgress());
            if (OperatingSystem.IsWindows())
                IsProcessGone(program).Should().BeTrue();
            else
                Process.GetProcessById(program).Kill(entireProcessTree: true);
        }

        /// <summary>Such as a server that the rest of the recipe, or whatever runs it, is going to use</summary>
        [Fact]
        public void WhatAProgramLeavesRunning_IsLeftAlone()
        {
            // Without the step's own output, as the step waits until nothing has that open
            var run = OperatingSystem.IsWindows()
                ? "exec: powershell\n      args: '-NoProfile -Command \"(Start-Process ping -ArgumentList ''-n 60 127.0.0.1'' -WindowStyle Hidden -PassThru).Id\"'"
                : "exec: sh\n      args: '-c \"sleep 60 > /dev/null 2>&1 < /dev/null & echo $!\"'";
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = Write("main.yaml", $"sequence:\n  - name: server\n    run:\n      {run}\n") }, stopper: stopper);

            var id = int.Parse(result.Output);
            IsProcessThere(id).Should().BeTrue();
            Process.GetProcessById(id).Kill();
        }
    }
}
