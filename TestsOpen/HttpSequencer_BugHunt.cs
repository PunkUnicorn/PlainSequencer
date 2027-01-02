using Autofac;
using FluentAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TestsShared;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceRecipeLoader;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.Stuff;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// One test per bug found in the bug hunt. These run whole recipes.
    /// </summary>
    public class HttpSequencer_BugHunt : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_BugHunt() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        #region Scaffolding

        private class RunResult
        {
            public bool IsSuccess;
            public string Output;
            public string Error;
            public string Notation;
            public object Model => JsonConvert.DeserializeObject(Output);
        }

        private static RunResult RunRecipe(CommandLineOptions options)
        {
            using var container = AutofacTestSession.ConfigureTestSession(options);
            var app = container.Resolve<IApplication>();

            // Task.Run keeps this off xUnit's own few threads. Waiting on one while needing another makes tests that run together hold each other up
            var isSuccess = Task.Run(() => app.RunAsync(null)).GetAwaiter().GetResult();
            var output = container.Resolve<ConsoleOutputterTest>();
            return new RunResult
            {
                IsSuccess = isSuccess,
                Output = output.Output,
                Error = output.Error,
                Notation = container.Resolve<ILogSequence>().GetSequenceDiagramNotation("test")
            };
        }

        private static RunResult RunRecipe(params SequenceItem[] items)
            => RunRecipe(new CommandLineOptions { Direct = new SequenceRecipe { sequence = items.ToList() } });

        private static SequenceItem Transform(string name, string template, bool isText = false, bool isArray = false)
            => new SequenceItem { name = name, is_fan_out = isArray, transform = new Transform { new_model_template = template, is_new_model_plain_text = isText } };

        private static Run Shell(string windows, string linux)
            => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? new Run { exec = "cmd.exe", args = $"/c \"{windows}\"" }
                : new Run { exec = "/bin/sh", args = $"-c \"{linux}\"" };

        private string WriteFile(string name, string contents)
        {
            var filename = Path.Combine(folder, name);
            File.WriteAllText(filename, contents);
            return filename;
        }

        private class Request
        {
            public string Method;
            public string Url;
            public string Accept;
            public string ContentType;
            public string Body;
            public string[] HeaderNames;
        }

        /// <summary>Answers each request with the next response, and repeats the last one</summary>
        private class TinyServer : IDisposable
        {
            private readonly HttpListener listener;
            public List<Request> Requests { get; } = new List<Request>();
            public string Url { get; }

            public TinyServer(params (int status, byte[] body)[] responses) : this(false, responses) { }

            public TinyServer(bool isChunked, params (int status, byte[] body)[] responses)
            {
                for (var port = new Random().Next(20000, 40000); listener == null; port++)
                {
                    var attempt = new HttpListener();
                    attempt.Prefixes.Add($"http://localhost:{port}/");
                    try { attempt.Start(); } catch (HttpListenerException) { continue; }
                    listener = attempt;
                    Url = $"http://localhost:{port}/";
                }

                Task.Run(async () =>
                {
                    while (listener.IsListening)
                    {
                        HttpListenerContext context;
                        try { context = await listener.GetContextAsync(); } catch { return; }

                        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                        Requests.Add(new Request
                        {
                            Method = context.Request.HttpMethod,
                            Url = context.Request.RawUrl,
                            Accept = context.Request.Headers["Accept"],
                            ContentType = context.Request.ContentType,
                            HeaderNames = context.Request.Headers.AllKeys,
                            Body = reader.ReadToEnd()
                        });

                        var (status, body) = responses[Math.Min(Requests.Count, responses.Length) - 1];
                        context.Response.StatusCode = status;
                        if (isChunked)
                            context.Response.SendChunked = true;
                        else
                            context.Response.ContentLength64 = body.Length;
                        context.Response.OutputStream.Write(body, 0, body.Length);
                        context.Response.Close();
                    }
                });
            }

            public void Dispose() => listener.Close();
        }

        private static (int, byte[]) Reply(int status, string body) => (status, Encoding.UTF8.GetBytes(body));

        #endregion

        #region run

        [Fact]
        public void Run_KeepsLineBreaksInOutput()
        {
            var result = RunRecipe(new SequenceItem { name = "two-lines", run = Shell("echo one&echo two", "echo one; echo two") });

            result.IsSuccess.Should().BeTrue();
            result.Model.ToString().Split('\n').Select(s => s.Trim()).Should().Equal("one", "two");
        }

        [Fact]
        public void Run_CommandThatIgnoresStdin_DoesntFail()
        {
            var bigFile = WriteFile("big.json", JsonConvert.SerializeObject(new { big = new string('x', 5_000_000) }));

            var result = RunRecipe(
                new SequenceItem { name = "load", load = new Load { json = bigFile } },
                Transform("big-model", "{{json.big}}", isText: true),
                new SequenceItem { name = "ignores-stdin", run = Shell("echo done", "echo done") });

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
        }

        #endregion

        #region big data

        /// <summary>Scriban has limits of its own, which would cut the text short without an error</summary>
        [Theory]
        [InlineData("{{json.big}}", 2_000_000)]
        [InlineData("{{json.big | string.upcase}}", 2_000_000)]
        [InlineData("{{json.big | string.literal}}", 2_000_002)]
        public void BigText_IsntCutShort(string template, int expectedLength)
        {
            var bigFile = WriteFile("big.json", JsonConvert.SerializeObject(new { big = new string('x', 2_000_000) }));

            var result = RunRecipe(
                new SequenceItem { name = "load", load = new Load { json = bigFile } },
                Transform("big-text", template, isText: true));

            result.IsSuccess.Should().BeTrue();
            JsonConvert.DeserializeObject<string>(result.Output).Length.Should().Be(expectedLength);
        }

        [Theory]
        [InlineData("{{count = 0; for item in json; count = count + 1; end; count}}")]
        [InlineData("{{json | array.map 'n' | array.size}}")]
        [InlineData("{{json | array.map 'n' | array.join ',' | string.split ',' | array.size}}")]
        [InlineData("{{(1..1500) | array.size}}")]
        public void LongLists_CanBeUsedInTemplates(string template)
        {
            var listFile = WriteFile("list.json", JsonConvert.SerializeObject(Enumerable.Range(1, 1500).Select(n => new { n })));

            var result = RunRecipe(
                new SequenceItem { name = "load", load = new Load { json = listFile } },
                Transform("long-list", template, isText: true));

            result.IsSuccess.Should().BeTrue();
            JsonConvert.DeserializeObject<string>(result.Output).Should().Be("1500");
        }

        [Fact]
        public void NewVariables_CanBeLongLists()
        {
            var transform = Transform("make-list", "{{json.size}}", isText: true);
            transform.new_variables = new NamedStringList { new KeyValuePair<string, string>("numbers", "{{json | array.map 'n'}}") };
            var listFile = WriteFile("list.json", JsonConvert.SerializeObject(Enumerable.Range(1, 1500).Select(n => new { n })));

            var result = RunRecipe(
                new SequenceItem { name = "load", load = new Load { json = listFile } },
                transform,
                Transform("use-list", "{{numbers.size}} up to {{numbers[1499]}}", isText: true));

            result.IsSuccess.Should().BeTrue();
            JsonConvert.DeserializeObject<string>(result.Output).Should().Be("1500 up to 1500");
        }

        #endregion

        #region load

        [Fact]
        public void LoadCsv_HeaderButNoRows_IsAnEmptyList()
        {
            var csv = WriteFile("header-only.csv", "a,b\n");

            var result = RunRecipe(
                new SequenceItem { name = "load", load = new Load { csv = csv } },
                Transform("count", "{{csv.size}}", isText: true));

            result.Error.Should().BeEmpty();
            result.Model.Should().Be("0");
        }

        [Fact]
        public void LoadText_FilenameIsATemplate()
        {
            WriteFile("note-dev.txt", "hello");

            var result = RunRecipe(new CommandLineOptions
            {
                Args = new[] { "env=dev" },
                Direct = new SequenceRecipe
                {
                    sequence = new List<SequenceItem>
                    {
                        new SequenceItem { name = "load", load = new Load { text = Path.Combine(folder, "note-{{args.env}}.txt") } },
                        Transform("show", "{{text}}", isText: true)
                    }
                }
            });

            result.Model.Should().Be("hello");
        }

        [Fact]
        public void LoadBinary_FilenameIsATemplate_AndBytesAreAvailable()
        {
            File.WriteAllBytes(Path.Combine(folder, "blob-dev.bin"), new byte[] { 0, 255, 7 });

            var result = RunRecipe(new CommandLineOptions
            {
                Args = new[] { "env=dev" },
                Direct = new SequenceRecipe
                {
                    sequence = new List<SequenceItem>
                    {
                        new SequenceItem { name = "load", load = new Load { binary = Path.Combine(folder, "blob-{{args.env}}.bin") } },
                        Transform("show", "{{binary | array.join ','}}", isText: true)
                    }
                }
            });

            result.Model.Should().Be("0,255,7");
        }

        [Fact]
        public void Load_BlankVariableName_UsesTheDefault()
        {
            var json = WriteFile("a.json", "{\"id\":\"seven\"}");

            var result = RunRecipe(
                new SequenceItem { name = "load", load = new Load { json = json, variable_name = "" } },
                Transform("show", "{{json.id}}", isText: true));

            result.Model.Should().Be("seven");
        }

        #endregion

        #region http

        private static SequenceItem Http(string url, string method = "GET", int? retries = null, Action<Http> with = null)
        {
            var http = new Http { method = method, url = url };
            with?.Invoke(http);
            return new SequenceItem { name = "call", max_retries = retries, http = http };
        }

        private static NamedStringList Pair(string key, string value)
            => new NamedStringList { new KeyValuePair<string, string>(key, value) };

        [Fact]
        public void Http_FailStatusIsRetried_AndEachRequestIsTheSame()
        {
            using var server = new TinyServer(Reply(503, "busy"), Reply(200, "{\"id\":\"a\"}"));

            var result = RunRecipe(Http(server.Url, "POST", retries: 1, with: h => { h.query = Pair("page", "1"); h.body = "hi"; }));

            server.Requests.Select(s => $"{s.Method} {s.Url} {s.Body}").Should().Equal("POST /?page=1 hi", "POST /?page=1 hi");
            result.IsSuccess.Should().BeTrue();
            result.Error.Should().BeEmpty();
        }

        [Fact]
        public void Http_FailStatusOnEveryRetry_Fails()
        {
            using var server = new TinyServer(Reply(503, "busy"));

            var result = RunRecipe(Http(server.Url, retries: 1));

            server.Requests.Should().HaveCount(2);
            result.IsSuccess.Should().BeFalse();
            result.Notation.Should().Contain("Http response status code: ServiceUnavailable");
        }

        [Fact]
        public void Http_RetryAfterConnectionFail_ReportsTheConnectionFail()
        {
            string closedUrl;
            using (var server = new TinyServer(Reply(200, "")))
                closedUrl = server.Url;

            var result = RunRecipe(Http(closedUrl, retries: 1));

            result.IsSuccess.Should().BeFalse();
            result.Notation.Should().NotContain("same request message");
        }

        [Fact]
        public void Http_PostWithoutABody_Works()
        {
            using var server = new TinyServer(Reply(200, "{}"));

            var result = RunRecipe(Http(server.Url, "POST"));

            result.IsSuccess.Should().BeTrue();
            server.Requests.Should().ContainSingle(s => s.Method == "POST" && s.Body == "");
        }

        [Theory]
        [InlineData("application/json")]
        [InlineData("application/json; charset=utf-8")]
        public void Http_ContentTypeDescribesTheBody_NotTheAcceptHeader(string contentType)
        {
            using var server = new TinyServer(Reply(200, "{}"));

            RunRecipe(Http(server.Url, "POST", with: h => { h.content_type = contentType; h.header = Pair("Accept", "text/csv"); h.body = "{}"; }));

            server.Requests.Single().ContentType.Should().Be("application/json; charset=utf-8");
            server.Requests.Single().Accept.Should().Be("text/csv");
        }

        [Fact]
        public void Http_AcceptHeaderWithQuality_IsSentAsWritten()
        {
            using var server = new TinyServer(Reply(200, "{}"));

            var result = RunRecipe(Http(server.Url, with: h => h.header = Pair("Accept", "text/html, application/json;q=0.9")));

            result.IsSuccess.Should().BeTrue();
            server.Requests.Single().Accept.Replace(" ", "").Should().Be("text/html,application/json;q=0.9");
            server.Requests.Single().HeaderNames.Should().NotContain("q");
        }

        [Fact]
        public void Http_ChunkedResponse_IsRead()
        {
            using var server = new TinyServer(true, Reply(200, "{\"id\":\"a\"}"));

            RunRecipe(Http(server.Url)).Output.Should().Contain("\"id\": \"a\"");
        }

        #endregion

        #region save, as part of another step

        [Fact]
        public void InlineSave_WritesTheResponse_IntoTheWorkingDirectory()
        {
            using var server = new TinyServer(Reply(200, "{\"id\":\"a\"}"));

            var result = RunRecipe(Http(server.Url, with: h =>
            {
                h.save = new Save { working_directory = Path.Combine(folder, "out"), filename = "{{response.status_code}}.json" };
                h.saves = new List<Save> { new Save { filename = Path.Combine(folder, "id.txt"), content_template = "id is {{response.content.id}}" } };
            }));

            result.IsSuccess.Should().BeTrue();
            JToken.DeepEquals(JToken.Parse(File.ReadAllText(Path.Combine(folder, "out", "OK.json"))), JToken.Parse("{\"id\":\"a\"}")).Should().BeTrue();
            File.ReadAllText(Path.Combine(folder, "id.txt")).Should().Be("id is a");
        }

        [Fact]
        public void InlineSave_Binary_WritesTheExactBytes()
        {
            var bytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            using var server = new TinyServer((200, bytes));
            var filename = Path.Combine(folder, "picture.bin");
            File.WriteAllBytes(filename, new byte[1000]); // longer than the new content

            var result = RunRecipe(Http(server.Url, with: h => h.save = new Save { filename = filename, is_content_binary = true }));

            result.IsSuccess.Should().BeTrue();
            File.ReadAllBytes(filename).Should().Equal(bytes);
        }

        [Fact]
        public void InlineSave_Transform_WritesTheNewModel()
        {
            var filename = Path.Combine(folder, "new.txt");
            var step = Transform("make-text", "fresh", isText: true);
            step.transform.save = new Save { filename = filename };

            RunRecipe(step).IsSuccess.Should().BeTrue();

            File.ReadAllText(filename).Should().Be("fresh");
        }

        #endregion

        #region check, transform and the general machinery

        /// <summary>The save's error used to replace the reason that the step failed. The saves clash, so item 2's fails as well</summary>
        [Theory]
        [InlineData("check:\n      pass_template: 'false'\n      fail_info_template: 'The price is {{model}}'", "Fail message: The price is 90")]
        [InlineData("http:\n      method: get\n      url: http://canned/{{model}}", "Http response status code: NotFound")]
        public void FailedStep_WhoseSaveFailsToo_KeepsBothErrors(string step, string expected)
        {
            var htmlFile = Path.Combine(folder, "run.html");
            var result = RecipeRunner.Run(new CommandLineOptions
            {
                YamlFile = WriteFile("both.yaml", $@"
working_directory: '{folder.Replace('\\', '/')}'
fail_hole:
  stderr_template: '<{{{{fan_out_no}}}}: {{{{step.fail_message}}}}>'
sequence:
  - name: fails twice
    is_fan_out: true
    fan_out_model: '{{{{[50, 90]}}}}'
    {step}
      save:
        filename: same.txt
"),
                HtmlFile = htmlFile
            }, new CannedApis());

            result.IsSuccess.Should().BeFalse();
            var second = result.Error.Substring(result.Error.IndexOf("<2: "));
            second.Should().MatchRegex($"(?s){Regex.Escape(expected)}\nIts save failed too: Item 1 of a fan out has already saved to");
            result.Notation.Should().Contain("Its save failed too");
            File.ReadAllText(htmlFile).Should().Contain("Its save failed too");
        }

        [Fact]
        public void Check_FailedCheckIsRetried()
        {
            var result = RunRecipe(new SequenceItem
            {
                name = "passes-second-time",
                max_retries = 1,
                check = new Check { pass_template = "{{step.action_execute_count > 1}}" }
            });

            result.IsSuccess.Should().BeTrue();
        }

        [Fact]
        public void TakeOnlyN_OnASingleObject_LeavesItAnObject()
        {
            var first = Transform("single", "{\"id\":\"a\"}");
            first.take_only_n = 5;

            RunRecipe(first, Transform("show", "{{model.id}}", isText: true)).Model.Should().Be("a");
        }

        [Theory]
        [InlineData("token=abc==", "{{args.token}}", "abc==")]
        [InlineData("verbose", "got[{{args.verbose}}]", "got[]")]
        public void Args_UnusualValues(string arg, string template, string expected)
        {
            var result = RunRecipe(new CommandLineOptions
            {
                Args = new[] { arg },
                Direct = new SequenceRecipe { sequence = new List<SequenceItem> { Transform("show", template, isText: true) } }
            });

            result.Model.Should().Be(expected);
        }

        [Fact]
        public void StepWithoutAName_DoesntCrash()
        {
            RunRecipe(Transform(null, "hi", isText: true)).Notation.Should().Contain("unnamed->Result:hi");
        }

        [Fact]
        public void SameNameTwice_StillDrawsTheResult()
        {
            var result = RunRecipe(Transform("same", "one", isText: true), Transform("same", "two", isText: true));

            result.Notation.Should().Contain("same->Result:two");
        }

        #endregion

        #region fail hole

        private static SequenceRecipe FailingFanOut(string list, params SequenceItem[] failSequence) => new SequenceRecipe
        {
            fail_hole = new SequenceRecipe.FailHole { is_fail_to_sequence = true, stderr_template = "oops", sequence = failSequence.ToList() },
            sequence = new List<SequenceItem>
            {
                Transform("list", list),
                new SequenceItem { name = "always-fails", is_fan_out = true, check = new Check { pass_template = "false" } }
            }
        };

        [Theory]
        [InlineData("[1]", 1)]
        [InlineData("[1,2]", 2)]
        public void FailHoleSequence_RunsForEachFail(string list, int expectedFails)
        {
            var result = RunRecipe(new CommandLineOptions { Direct = FailingFanOut(list, Transform("report", "fail report", isText: true)) });

            result.IsSuccess.Should().BeFalse();
            result.Error.Split('\n').Count(line => line.Trim() == "fail report").Should().Be(expectedFails);
        }

        [Fact]
        public void FailHoleSequence_DoesntDisturbTheResultArrow()
        {
            var recipe = FailingFanOut("[1]", Transform("report", "fail report", isText: true));
            recipe.is_output_after_failure = true;

            RunRecipe(new CommandLineOptions { Direct = recipe }).Notation.Should().Contain("always fails-xResult:");
        }

        [Fact]
        public void FailHoleSequence_VariablesReachLaterSteps()
        {
            var json = WriteFile("a.json", "{\"id\":\"seven\"}");

            var result = RunRecipe(new CommandLineOptions
            {
                Direct = FailingFanOut("[1]",
                    new SequenceItem { name = "load", load = new Load { json = json } },
                    Transform("show", "id is {{json.id}}", isText: true))
            });

            result.Error.Should().Contain("id is seven");
        }

        #endregion

        [Theory]
        [InlineData("is_silent_on_stderr: true", false)]
        [InlineData("is_silent_on_stderr: false", true)]
        [InlineData("is_fail_to_sequence: false", true)]
        public void FailHole_IsSilentOnStdErr_MissingIsFalse(string setting, bool isErrorExpected)
        {
            var recipe = LoadYaml($"fail_hole:\n  {setting}\nsequence:\n  - name: first\n    check:\n      pass_template: 'false'\n");

            var result = RunRecipe(new CommandLineOptions { Direct = recipe });

            result.IsSuccess.Should().BeFalse();
            (result.Error.Length > 0).Should().Be(isErrorExpected);
        }

        private const string HoleSteps = "  sequence:\n    - name: tell\n      transform: { new_model_template: told }\n";

        /// <summary>Its steps used to never run, without an error</summary>
        [Fact]
        public void FailHole_WithStepsButNoIsFailToSequence_IsAMistake_FoundBeforeAnythingRuns()
        {
            var result = RecipeRunner.Run(new CommandLineOptions { Direct = LoadYaml("fail_hole:\n" + HoleSteps + PassingRecipe) });

            result.IsSuccess.Should().BeFalse();
            result.Error.Replace("\r", "").Trim().Should().Be("Mistakes in the recipe:\n  The fail_hole has a sequence, but not is_fail_to_sequence: true");
            result.Progress.Should().BeEmpty();
        }

        /// <summary>False is a choice, and without any steps there is nothing to run</summary>
        [Theory]
        [InlineData("  is_fail_to_sequence: false\n" + HoleSteps)]
        [InlineData("  sequence: []\n")]
        [InlineData("  sequence:\n")]
        public void FailHole_ThatIsTurnedOffOrEmpty_IsFine(string hole)
        {
            var result = RecipeRunner.Run(new CommandLineOptions { Direct = LoadYaml("fail_hole:\n" + hole + FailingRecipe) });

            result.Error.Should().NotContain("Mistakes in the recipe");
            result.Progress.Should().Contain("first - Failed").And.NotContain("tell");
        }

        #region command line

        private const string PassingRecipe = "name: my journey\nrun_id: my run\nsequence:\n  - name: first\n    transform:\n      new_model_template: one\n  - name: second\n    transform:\n      new_model_template: two\n";
        private const string FailingRecipe = "sequence:\n  - name: first\n    check:\n      pass_template: 'false'\n";
        private const string CrashingRecipe = "fail_hole:\n  stderr_template: '{{nope.nope}}'\n" + FailingRecipe;

        private (int ExitCode, string StdOut, string StdErr) RunProgram(string yaml, string options = "")
        {
            var recipe = WriteFile("recipe.yml", yaml);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{recipe}\" {options}")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
            process.StandardInput.Close();
            var stdOut = process.StandardOutput.ReadToEndAsync();
            var stdErr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, stdOut.Result, stdErr);
        }

        [Fact]
        public void CommandLine_StdInThatIsLeftOpen_DoesntHangWithoutTheStdInOption()
        {
            var recipe = WriteFile("recipe.yml", PassingRecipe);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{recipe}\" --quiet")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();

            // It used to wait forever, so this is only long enough to tell that from being slow
            var isFinished = process.WaitForExit(30_000);
            if (!isFinished)
                process.Kill();

            isFinished.Should().BeTrue();
            stdOut.Result.Trim().Should().Be("\"two\"");
        }

        [Fact]
        public void CommandLine_StdInOption_ReadsTheRecipeFromStdIn()
        {
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" --stdin --quiet")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();
            process.StandardInput.Write(PassingRecipe);
            process.StandardInput.Close();
            process.WaitForExit();

            process.ExitCode.Should().Be(0);
            stdOut.Result.Trim().Should().Be("\"two\"");
        }

        // Two alphabets and an emoji, so that no single old code page has them all
        private const string NonEnglish = "\u03c0\u03b5\u03c1\u1f76 caf\u00e9 \ud83d\udc31";

        [Fact]
        public void Run_NonEnglishText_ReachesTheCommandAndComesBack()
        {
            // These copy stdin to stdout
            var result = RunRecipe(
                Transform("make", $"{{ \"text\": \"{NonEnglish}\" }}"),
                new SequenceItem { name = "copy", run = Shell("findstr /r .", "cat") });

            result.IsSuccess.Should().BeTrue();
            ((JObject)result.Model)["text"].Value<string>().Should().Be(NonEnglish);
        }

        [Fact]
        public void CommandLine_NonEnglishText_IsKeptOnStdOut()
            => RunProgram($"sequence:\n  - name: a\n    transform:\n      new_model_template: '{NonEnglish}'\n", "--quiet")
                .StdOut.Trim().Should().Be($"\"{NonEnglish}\"");

        /// <summary>This is started with dotnet, and so is the helper that changes the console on Windows. In other tests it's PlainSequencer.exe</summary>
        [Fact]
        public void CommandLine_NonEnglishText_IsKeptFromCommands()
        {
            var command = Shell($"echo {NonEnglish}", $"echo {NonEnglish}");

            RunProgram($"sequence:\n  - name: a\n    run:\n      exec: {command.exec}\n      args: '{command.args}'\n", "--quiet")
                .StdOut.Trim().Should().Be($"\"{NonEnglish}\"");
        }

        [Theory]
        [InlineData("--quiet", false)]
        [InlineData("--quiet --errors-to-stdout", true)]
        public void CommandLine_NonEnglishText_IsKeptInErrors(string options, bool isOnStdOut)
        {
            var (_, stdOut, stdErr) = RunProgram($"sequence:\n  - name: a\n    check:\n      pass_template: 'false'\n      fail_info_template: '{NonEnglish}'\n", options);

            (isOnStdOut ? stdOut : stdErr).Should().Contain(NonEnglish);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CommandLine_StdInOption_KeepsNonEnglishText(bool isByteOrderMark)
        {
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" --stdin --quiet")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();
            var recipe = Encoding.UTF8.GetBytes($"sequence:\n  - name: a\n    transform:\n      new_model_template: '{NonEnglish}'\n");
            if (isByteOrderMark)
                process.StandardInput.BaseStream.Write(Encoding.UTF8.GetPreamble());
            process.StandardInput.BaseStream.Write(recipe);
            process.StandardInput.Close();
            process.WaitForExit();

            stdOut.Result.Trim().Should().Be($"\"{NonEnglish}\"");
        }

        [Fact]
        public void CommandLine_Success_ShowsProgressThenDiagramThenResult()
        {
            var (exitCode, stdOut, stdErr) = RunProgram(PassingRecipe);

            exitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Should().MatchRegex(@"^PlainSequencer is process \d+\r?\nmy run - first").And.Contain("title my journey").And.Contain("first->second:one").And.Contain("second->Result:two");
            stdOut.TrimEnd().Should().EndWith("\"two\"");
        }

        [Fact]
        public void CommandLine_Quiet_StdOutOnlyHasTheResult()
        {
            var (exitCode, stdOut, stdErr) = RunProgram(PassingRecipe, "--quiet");

            exitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Trim().Should().Be("\"two\"");
        }

        [Fact]
        public void CommandLine_ProgressFile_StdOutOnlyHasTheResult()
        {
            var progressFile = Path.Combine(folder, "progress.txt");

            var (exitCode, stdOut, stdErr) = RunProgram(PassingRecipe, $"--progress-file \"{progressFile}\"");

            exitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Trim().Should().Be("\"two\"");
            File.ReadAllText(progressFile).Should().MatchRegex(@"^PlainSequencer is process \d+\r?\nmy run - first").And.Contain("second->Result:two");
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("--verbose", true)]
        [InlineData("-v", true)]
        public void CommandLine_DetailsNeedVerbose_ButTheDiagramAlwaysHasThem(string options, bool isDetailExpected)
        {
            var progressFile = Path.Combine(folder, "progress.txt");

            var toStdOut = RunProgram(PassingRecipe, options).StdOut.Replace("\r", "");
            var toFile = RunProgram(PassingRecipe, $"{options} --progress-file \"{progressFile}\"");

            toFile.StdOut.Trim().Should().Be("\"two\"");
            foreach (var progress in new[] { toStdOut, File.ReadAllText(progressFile).Replace("\r", "") })
            {
                var diagramStart = progress.IndexOf("title my journey");
                var lines = progress.Substring(0, diagramStart).Split('\n', StringSplitOptions.RemoveEmptyEntries);

                lines.Where(line => line.StartsWith("my run - ")).Should().Equal(
                    "my run - first - Started", "my run - first - Success", "my run - second - Started", "my run - second - Success");
                lines.Contains("Transforming model...").Should().Be(isDetailExpected);
                lines[0].Should().StartWith("PlainSequencer is process ");
                (lines.Length > 5).Should().Be(isDetailExpected);
                progress.Substring(diagramStart).Should().Contain("Transforming model...");
            }
        }

        [Fact]
        public void CommandLine_QuietWinsOverVerbose()
            => RunProgram(PassingRecipe, "--quiet --verbose").StdOut.Trim().Should().Be("\"two\"");

        [Theory]
        [InlineData("", false)]
        [InlineData("--verbose", true)]
        public void CommandLine_AFail_AlwaysShowsItsBreadcrumb_AndItsMessageOnStdErr(string options, bool isDetailExpected)
        {
            var (exitCode, stdOut, stdErr) = RunProgram(FailingRecipe, options);

            exitCode.Should().Be(1);
            stdOut.Should().Contain(" - first - Failed");
            stdOut.Contains("Failed check: 'first'").Should().Be(isDetailExpected);
            stdErr.Should().Contain("Failed check: 'first'");
        }

        [Theory]
        [InlineData(FailingRecipe, 1, "Failed check: 'first'")]
        [InlineData(CrashingRecipe, 2, "nope.nope")]
        public void CommandLine_Errors_GoToStdErr_OrToStdOutWhenAsked(string yaml, int expectedExitCode, string expectedError)
        {
            var byDefault = RunProgram(yaml, "--quiet");
            byDefault.ExitCode.Should().Be(expectedExitCode);
            byDefault.StdOut.Should().BeEmpty();
            byDefault.StdErr.Should().Contain(expectedError);

            var toStdOut = RunProgram(yaml, "--quiet --errors-to-stdout");
            toStdOut.ExitCode.Should().Be(expectedExitCode);
            toStdOut.StdErr.Should().BeEmpty();
            toStdOut.StdOut.Should().Contain(expectedError);
        }

        #endregion

        #region second hunt: data that was changed without an error

        /// <summary>Gives every request the same reply, and keeps the last request</summary>
        private class OneReply : HttpMessageHandler, IHttpClientProvider
        {
            private readonly byte[] body;
            private readonly string contentType;

            public OneReply(byte[] body, string contentType)
            {
                this.body = body;
                this.contentType = contentType;
                Client = new HttpClient(this);
            }

            public HttpClient Client { get; }
            public CookieContainer CookieContainer { get; } = new CookieContainer();
            public HttpRequestMessage Request { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Request = request;
                var reply = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
                reply.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
                return Task.FromResult(reply);
            }
        }

        private RecipeRunner.Result RunYaml(string yaml, IHttpClientProvider api = null)
            => RecipeRunner.Run(new CommandLineOptions { YamlFile = WriteFile("recipe.yml", yaml) }, api);

        private const string Event = "{ \"start\": \"2024-01-02T03:04:05Z\", \"end\": \"2024-01-02T03:04:05.120+05:00\" }";

        /// <param name="template">What to do with the event, which is the model</param>
        private RecipeRunner.Result RunWithEvent(string template)
            => RunYaml($"sequence:\n  - name: a\n    transform: {{ new_model_template: '{Event}' }}\n  - name: b\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{template}'\n");

        [Theory]
        [InlineData("{{model.start}} {{model.end}}", "2024-01-02T03:04:05Z 2024-01-02T03:04:05.120+05:00")]
        [InlineData("{{model.start | date.to_string \"%d/%m/%Y %H:%M\"}}", "02/01/2024 03:04")]
        [InlineData("{{model.start | date.add_days 1 | date.to_string \"%F\"}}", "2024-01-03")]
        [InlineData("{{model.start | date.parse | date.to_string \"%H:%M:%S\"}}", "03:04:05")]
        [InlineData("{{(model.start | date.parse) < date.now}}", "true")]
        public void DateInJson_StaysAsItCame_AndWorksWithDateFunctions(string template, string expected)
        {
            var result = RunWithEvent(template);

            result.Error.Should().BeEmpty();
            JsonConvert.DeserializeObject<string>(result.Output, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None }).Should().Be(expected);
        }

        [Fact]
        public void DateInJson_IsInTheResultAsItCame()
            => RunYaml($"sequence:\n  - name: a\n    transform: {{ new_model_template: '{Event}' }}\n").Output
                .Should().Contain("\"2024-01-02T03:04:05Z\"").And.Contain("\"2024-01-02T03:04:05.120+05:00\"");

        private const string Customer = "{ \"id\": 7, \"name\": \"Zoë \\\"Zo\\\" Ng\", \"place\": { \"city\": \"Rome\", \"tags\": [1, \"b\", null] }, \"none\": null }";

        /// <summary>It used to be Scriban's own way, such as [{key: "city", value: "Rome"}], which looks like json but isn't</summary>
        [Theory]
        [InlineData("{{model.place}}", "{\"city\":\"Rome\",\"tags\":[1,\"b\",null]}")]
        [InlineData("{{model.place.tags}}", "[1,\"b\",null]")]
        [InlineData("{{ { a: [1, { b: model.place.city }] } }}", "{\"a\":[1,{\"b\":\"Rome\"}]}")]
        [InlineData("{{1..3}} {{[]}}", "[1,2,3] []")]
        [InlineData("https://a.test/{{model.id}}?city={{model.place.city}}", "https://a.test/7?city=Rome")]
        [InlineData("{{model.place.tags | array.join \"-\"}} {{for tag in model.place.tags}}<{{tag}}>{{end}}", "1-b- <1><b><>")]
        [InlineData("[{{model.none}}] {{model.none | object.to_json}}", "[] null")]
        public void ObjectsAndLists_AreWrittenAsJson_AndNothingElseIs(string template, string expected)
        {
            var result = RunYaml($"sequence:\n  - name: a\n    transform: {{ new_model_template: '{Customer}' }}\n  - name: b\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{template}'\n");

            result.Error.Should().BeEmpty();
            JsonConvert.DeserializeObject<string>(result.Output).Should().Be(expected);
        }

        [Fact]
        public void DataPutIntoJson_ComesBackAsTheSameData()
        {
            var result = RunYaml($"sequence:\n  - name: a\n    transform: {{ new_model_template: '{Customer}' }}\n  - name: b\n    transform:\n      new_model_template: '{{ \"all\": {{{{model}}}}, \"name\": {{{{model.name | object.to_json}}}} }}'\n");

            result.Error.Should().BeEmpty();
            var output = JObject.Parse(result.Output);
            JToken.DeepEquals(output["all"], JObject.Parse(Customer)).Should().BeTrue();
            output["name"].Value<string>().Should().Be("Zoë \"Zo\" Ng");
        }

        [Fact]
        public void CsvInATransform_PassesOnItsRows()
        {
            WriteFile("people.csv", "name,age\nAnn,30\nBob,40\n");
            var result = RunYaml($"working_directory: '{folder}'\nsequence:\n  - name: a\n    load: {{ csv: people.csv, variable_name: rows }}\n  - name: b\n    transform: {{ new_model_template: '{{{{rows}}}}' }}\n  - name: c\n    is_fan_out: true\n    transform: {{ new_model_template: '{{{{model.name}}}}' }}\n");

            result.Error.Should().BeEmpty();
            JArray.Parse(result.Output).Values<string>().Should().Equal("Ann", "Bob");
        }

        /// <summary>Each value used to be an object with Scriban's own workings in it, such as { "Value": 1, "IsReadOnly": false }</summary>
        [Fact]
        public void ObjectMadeInATemplate_IsPassedOnWithoutScribansWorkings()
        {
            var result = RunYaml("sequence:\n  - name: a\n    is_fan_out: true\n    fan_out_model: '{{ [{ page: 1, more: [{ c: 2 }] }] }}'\n    check: { pass_template: 'true' }\n");

            result.Error.Should().BeEmpty();
            JToken.DeepEquals(JArray.Parse(result.Output), JArray.Parse("[{ \"page\": 1, \"more\": [{ \"c\": 2 }] }]")).Should().BeTrue();
        }

        /// <summary>An endless loop here would crash the whole program, which can't be caught</summary>
        [Theory]
        [InlineData("transform: { new_model_template: 'x{{ y = { a: 1 }; y.self = y; y }}' }")]
        [InlineData("is_fan_out: true\n    fan_out_model: '{{ y = [1]; y[0] = y; y }}'\n    transform: { new_model_template: '1' }")]
        public void ObjectInsideItself_FailsTheStep(string step)
            => RunYaml($"sequence:\n  - name: a\n    {step}\n").IsSuccess.Should().BeFalse();

        [Theory]
        [InlineData("007")]
        [InlineData("010")]
        [InlineData("-012")]
        [InlineData("0x1F")]
        [InlineData("NaN")]
        [InlineData("undefined")]
        [InlineData("// only a comment")]
        public void TextThatIsNearlyJson_StaysAsText(string text)
            => JToken.Parse(RunRecipe(Transform("a", text)).Output).Should().BeEquivalentTo(new JValue(text));

        [Theory]
        [InlineData("0", "0")]
        [InlineData("0.5", "0.5")]
        [InlineData("-3", "-3")]
        [InlineData("true", "true")]
        [InlineData("[1, 2,]", "[1,2]")]
        [InlineData("// heading\n{ a: 1 }", "{\"a\":1}")]
        public void LooseJson_IsStillData(string text, string expected)
            => JToken.Parse(RunRecipe(Transform("a", text)).Output).ToString(Formatting.None).Should().Be(expected);

        [Fact]
        public void SaveStep_WithoutATemplate_SavesDataAsJson()
        {
            var saveTo = Path.Combine(folder, "out.json");
            RunRecipe(Transform("a", "{ \"id\": 1, \"tags\": [\"x\"] }"), new SequenceItem { name = "b", save = new Save { filename = saveTo } }).IsSuccess.Should().BeTrue();

            JToken.Parse(File.ReadAllText(saveTo)).ToString(Formatting.None).Should().Be("{\"id\":1,\"tags\":[\"x\"]}");
        }

        [Fact]
        public void SaveStep_WithoutATemplate_SavesTextAsItIs()
        {
            var saveTo = Path.Combine(folder, "out.txt");
            RunRecipe(Transform("a", "one\ntwo \"three\"", isText: true), new SequenceItem { name = "b", save = new Save { filename = saveTo } }).IsSuccess.Should().BeTrue();

            File.ReadAllText(saveTo).Should().Be("one\ntwo \"three\"");
        }

        #endregion

        #region second hunt: http

        [Theory]
        [InlineData("text/plain; charset=utf8", "caf\u00c3\u00a9", "café")]
        [InlineData("text/plain; charset=nonsense", "caf\u00c3\u00a9", "café")]
        [InlineData("text/plain; charset=\"utf-8\"", "caf\u00c3\u00a9", "café")]
        [InlineData("text/plain; charset=windows-1252", "caf\u00e9 \u0093x\u0094", "café “x”")]
        [InlineData("text/plain; charset=iso-8859-1", "caf\u00e9", "café")]
        public void Http_ReplyIsRead_WhateverItsCharset(string contentType, string bytes, string expected)
        {
            var result = RunYaml("sequence:\n  - { name: a, http: { url: 'http://localhost/' } }\n", new OneReply(Encoding.Latin1.GetBytes(bytes), contentType));

            result.Error.Should().BeEmpty();
            JsonConvert.DeserializeObject<string>(result.Output).Should().Be(expected);
        }

        [Theory]
        [InlineData("Authorization", "my:key=1")]
        [InlineData("User-Agent", "tester (")]
        [InlineData("If-None-Match", "abc")]
        public void Http_HeaderIsSent_EvenIfDotnetThinksItsValueIsWrong(string name, string value)
        {
            var api = new OneReply(Encoding.UTF8.GetBytes("1"), "text/plain");
            var result = RunYaml($"sequence:\n  - name: a\n    http:\n      url: http://localhost/\n      header:\n        - {{ key: {name}, value: '{value}' }}\n", api);

            result.Error.Should().BeEmpty();
            api.Request.Headers.NonValidated[name].ToString().Should().Be(value);
        }

        [Fact]
        public void Http_HeaderWithANewLine_IsntSent_AsItWouldBeTwoHeaders()
        {
            var api = new OneReply(Encoding.UTF8.GetBytes("1"), "text/plain");
            var result = RunYaml("sequence:\n  - name: a\n    http:\n      url: http://localhost/\n      header:\n        - { key: X-City, value: \"Rome\\r\\nX-Other: 1\" }\n", api);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("The header 'X-City' has a new line in its value");
            api.Request.Should().BeNull();
        }

        [Fact]
        public void Http_ContentTypeAsAHeader_SaysWhatToUseInstead()
            => RunYaml("sequence:\n  - name: a\n    http:\n      url: http://localhost/\n      header:\n        - { key: Content-Type, value: text/xml }\n").Error
                .Should().Contain("Use the http's content_type instead");

        #endregion

        #region second hunt: mistakes that crashed, or had an error that didn't help

        [Theory]
        [InlineData("client_timeout_seconds: 0\nsequence:\n  - { name: a, transform: { new_model_template: '1' } }\n", "client_timeout_seconds of 0. It must be from 1 to")]
        [InlineData("client_timeout_seconds: 2147484\nsequence:\n  - { name: a, transform: { new_model_template: '1' } }\n", "client_timeout_seconds of 2147484. It must be from 1 to")]
        [InlineData("sequence:\n  - { name: a, max_retries: -1, transform: { new_model_template: '1' } }\n", "'a' has a max_retries of -1")]
        [InlineData("sequence:\n  - { name: a, take_only_n: -1, transform: { new_model_template: '1' } }\n", "'a' has a take_only_n of -1")]
        [InlineData("sequence:\n  - { name: a, http: { url: x, header: { accept: text/plain } } }\n", "sequence[0].http.header (in step 'a') has to be a list. In yaml each item starts with a dash, such as - { key: city, value: Rome }")]
        [InlineData("sequence: { name: a, transform: { new_model_template: '1' } }\n", "sequence has to be a list")]
        [InlineData("just text", "This isn't a recipe")]
        [InlineData("", "This isn't a recipe")]
        public void Mistake_IsFoundBeforeTheRecipeRuns(string yaml, string expected)
        {
            // Through stdin, as the error from loading a file goes straight to the console
            var original = Console.In;
            try
            {
                Console.SetIn(new StringReader(yaml));
                var result = RecipeRunner.Run(new CommandLineOptions { IsStdIn = true });

                result.IsSuccess.Should().BeFalse();
                result.Error.Should().Contain(expected);
                result.Progress.Should().BeEmpty();
            }
            finally { Console.SetIn(original); }
        }

        [Fact]
        public void Check_ThatIsntTrueOrFalse_SaysWhatItGave()
            => RunYaml("sequence:\n  - { name: a, check: { pass_template: '{{1 + 1}}' } }\n").Error.Should().Contain("has to give true or false, but gave '2'");

        #endregion

        #region second hunt: the diagram

        [Fact]
        public void Diagram_NamesCantBreakItsNotation()
        {
            var notation = RunRecipe(Transform("get: a -> b", "1"), Transform("x, y", "1"), Transform("two\nlines", "1")).Notation;

            notation.Should().Contain("\nget a b->x y:").And.Contain("\nx y->two lines:").And.Contain("\nnote over x y:");
        }

        [Theory]
        [InlineData("{ \"a\": [1, 2], \"b\": 1 }", "\"a\": 2 items")]
        [InlineData("{ \"a\": { \"x\": 1 } }", "\"a\": 1 field")]
        [InlineData("{ \"a\": null }", "\"a\": null")]
        [InlineData("{ \"a\": \"one \\\"two\\\" \\\\\" }", "\"a\": \"one \\\"two\\\" \\\\\"")]
        [InlineData("[{ \"a\": 1 }, { \"a\": 2 }]", "2 items")]
        [InlineData("[[1, 2], 3]", "2 items")]
        [InlineData("[]", "")]
        [InlineData("{}", "")]
        public void Snapshot_HasTheSameTitleAndLength_AsAllOfItsJson(string json, string title)
        {
            var data = SequenceItemStatic.GetResponseItems(null, null, json);
            var snapshot = DataSnapshot.Of(data);

            snapshot.Title.Should().Be(title);
            snapshot.JsonLength.Should().Be(JsonConvert.SerializeObject(data).Length);
        }

        #endregion

        #region loading recipes

        private SequenceRecipe LoadYaml(string yaml) => new LoadRecipe().LoadYamlFile(WriteFile("recipe.yml", yaml));

        [Theory]
        [InlineData("'00123'", "00123")]
        [InlineData("00123", "00123")]
        [InlineData("'1,2,3'", "1,2,3")]
        [InlineData("1,2,3", "1,2,3")]
        [InlineData("'true'", "true")]
        [InlineData("true", "true")]
        [InlineData("30", "30")]
        [InlineData("1.50", "1.50")]
        [InlineData("12345678901", "12345678901")]
        public void Yaml_TextIsKeptAsWritten(string written, string expected)
        {
            var recipe = LoadYaml($"sequence:\n  - name: a\n    http:\n      url: {written}\n");

            recipe.sequence.Single().http.url.Should().Be(expected);
        }

        [Fact]
        public void Yaml_NumbersAndBooleansStillLoad()
        {
            var recipe = LoadYaml("client_timeout_seconds: 5\nis_output_after_failure: true\nsequence:\n  - name: a\n    max_retries: 2\n    is_continue_on_failure: true\n");

            recipe.client_timeout_seconds.Should().Be(5);
            recipe.is_output_after_failure.Should().BeTrue();
            recipe.sequence.Single().max_retries.Should().Be(2);
            recipe.sequence.Single().is_continue_on_failure.Should().BeTrue();
        }

        [Fact]
        public void Yaml_KeyStartingWithUnderscore_DoesntCrash()
        {
            var recipe = LoadYaml("_comment: hello\nname: my recipe\n");

            recipe.Should().NotBeNull();
            recipe.name.Should().Be("my recipe");
        }

        [Theory]
        [InlineData("sequence:\n  - name: a\n    transform:\n      new_model_template: '{\"id\":\"a\"}'\n")]
        [InlineData("{\"sequence\":[{\"name\":\"a\",\"transform\":{\"new_model_template\":\"{\\\"id\\\":\\\"a\\\"}\"}}]}")]
        public void StdIn_RecipeIsRead_YamlOrJson(string contents)
        {
            var original = Console.In;
            try
            {
                Console.SetIn(new StringReader(contents));
                RunRecipe(new CommandLineOptions { IsStdIn = true }).Output.Should().Contain("\"id\": \"a\"");
            }
            finally { Console.SetIn(original); }
        }

        [Theory]
        [InlineData("a,b,a\n1,2,3\n", "more than one column called 'a'")]
        [InlineData("a,b\n1,2\n1,2,3\n", "Line 3 of")]
        [InlineData("a,b\n1,2\"3\n", "a quote in the wrong place")]
        public void Csv_ThatCantBeRight_SaysWhatIsWrong(string csv, string expected)
        {
            var result = RunRecipe(new SequenceItem { name = "a", load = new Load { csv = WriteFile("a.csv", csv) } });

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain(expected);
        }

        [Fact]
        public void Csv_WithBlankValuesPastItsLastColumn_StillLoads()
        {
            var result = RunRecipe(new SequenceItem { name = "a", load = new Load { csv = WriteFile("a.csv", "a,b\n1,2,,\n") } }, Transform("b", "{{csv[0].b}}"));

            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be("2");
        }

        [Fact]
        public void HttpFail_ShowsWhatTheApiSaid()
        {
            using var server = new TinyServer((400, Encoding.UTF8.GetBytes(@"{""reason"":""id is required""}")));

            var result = RunRecipe(new SequenceItem { name = "ask", http = new Http { url = server.Url } });

            result.Error.Should().Contain("BadRequest").And.Contain("id is required");
            result.Output.Should().BeEmpty("it's only for the error, and nothing else gets it");
        }

        #endregion
    }
}
