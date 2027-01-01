using Autofac;
using FluentAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TestsShared;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Script;
using PlainSequencer.SequenceScriptLoader;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// One test per bug found in the bug hunt. These run whole scripts.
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

        private static RunResult RunScript(CommandLineOptions options)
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

        private static RunResult RunScript(params SequenceItem[] items)
            => RunScript(new CommandLineOptions { Direct = new SequenceScript { sequence = items.ToList() } });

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
            var result = RunScript(new SequenceItem { name = "two-lines", run = Shell("echo one&echo two", "echo one; echo two") });

            result.IsSuccess.Should().BeTrue();
            result.Model.ToString().Split('\n').Select(s => s.Trim()).Should().Equal("one", "two");
        }

        [Fact]
        public void Run_CommandThatIgnoresStdin_DoesntFail()
        {
            var bigFile = WriteFile("big.json", JsonConvert.SerializeObject(new { big = new string('x', 5_000_000) }));

            var result = RunScript(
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

            var result = RunScript(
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

            var result = RunScript(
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

            var result = RunScript(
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

            var result = RunScript(
                new SequenceItem { name = "load", load = new Load { csv = csv } },
                Transform("count", "{{csv.size}}", isText: true));

            result.Error.Should().BeEmpty();
            result.Model.Should().Be("0");
        }

        [Fact]
        public void LoadText_FilenameIsATemplate()
        {
            WriteFile("note-dev.txt", "hello");

            var result = RunScript(new CommandLineOptions
            {
                Args = new[] { "env=dev" },
                Direct = new SequenceScript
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

            var result = RunScript(new CommandLineOptions
            {
                Args = new[] { "env=dev" },
                Direct = new SequenceScript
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

            var result = RunScript(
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

            var result = RunScript(Http(server.Url, "POST", retries: 1, with: h => { h.query = Pair("page", "1"); h.body = "hi"; }));

            server.Requests.Select(s => $"{s.Method} {s.Url} {s.Body}").Should().Equal("POST /?page=1 hi", "POST /?page=1 hi");
            result.IsSuccess.Should().BeTrue();
            result.Error.Should().BeEmpty();
        }

        [Fact]
        public void Http_FailStatusOnEveryRetry_Fails()
        {
            using var server = new TinyServer(Reply(503, "busy"));

            var result = RunScript(Http(server.Url, retries: 1));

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

            var result = RunScript(Http(closedUrl, retries: 1));

            result.IsSuccess.Should().BeFalse();
            result.Notation.Should().NotContain("same request message");
        }

        [Fact]
        public void Http_PostWithoutABody_Works()
        {
            using var server = new TinyServer(Reply(200, "{}"));

            var result = RunScript(Http(server.Url, "POST"));

            result.IsSuccess.Should().BeTrue();
            server.Requests.Should().ContainSingle(s => s.Method == "POST" && s.Body == "");
        }

        [Theory]
        [InlineData("application/json")]
        [InlineData("application/json; charset=utf-8")]
        public void Http_ContentTypeDescribesTheBody_NotTheAcceptHeader(string contentType)
        {
            using var server = new TinyServer(Reply(200, "{}"));

            RunScript(Http(server.Url, "POST", with: h => { h.content_type = contentType; h.header = Pair("Accept", "text/csv"); h.body = "{}"; }));

            server.Requests.Single().ContentType.Should().Be("application/json; charset=utf-8");
            server.Requests.Single().Accept.Should().Be("text/csv");
        }

        [Fact]
        public void Http_AcceptHeaderWithQuality_IsSentAsWritten()
        {
            using var server = new TinyServer(Reply(200, "{}"));

            var result = RunScript(Http(server.Url, with: h => h.header = Pair("Accept", "text/html, application/json;q=0.9")));

            result.IsSuccess.Should().BeTrue();
            server.Requests.Single().Accept.Replace(" ", "").Should().Be("text/html,application/json;q=0.9");
            server.Requests.Single().HeaderNames.Should().NotContain("q");
        }

        [Fact]
        public void Http_ChunkedResponse_IsRead()
        {
            using var server = new TinyServer(true, Reply(200, "{\"id\":\"a\"}"));

            RunScript(Http(server.Url)).Output.Should().Contain("\"id\": \"a\"");
        }

        #endregion

        #region save, as part of another step

        [Fact]
        public void InlineSave_WritesTheResponse_IntoTheWorkingDirectory()
        {
            using var server = new TinyServer(Reply(200, "{\"id\":\"a\"}"));

            var result = RunScript(Http(server.Url, with: h =>
            {
                h.save = new Save { working_directory = Path.Combine(folder, "out"), filename = "{{response.StatusCode}}.json" };
                h.saves = new List<Save> { new Save { filename = Path.Combine(folder, "id.txt"), content_template = "id is {{response.Content.id}}" } };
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

            var result = RunScript(Http(server.Url, with: h => h.save = new Save { filename = filename, is_content_binary = true }));

            result.IsSuccess.Should().BeTrue();
            File.ReadAllBytes(filename).Should().Equal(bytes);
        }

        [Fact]
        public void InlineSave_Transform_WritesTheNewModel()
        {
            var filename = Path.Combine(folder, "new.txt");
            var step = Transform("make-text", "fresh", isText: true);
            step.transform.save = new Save { filename = filename };

            RunScript(step).IsSuccess.Should().BeTrue();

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
            var result = ScriptRunner.Run(new CommandLineOptions
            {
                YamlFile = WriteFile("both.yaml", $@"
working_directory: '{folder.Replace('\\', '/')}'
fail_hole:
  stderr_template: '<{{{{fan_out_no}}}}: {{{{sequence_item_run.FailMessage}}}}>'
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
            var result = RunScript(new SequenceItem
            {
                name = "passes-second-time",
                max_retries = 1,
                check = new Check { pass_template = "{{sequence_item_run.ActionExecuteCount > 1}}" }
            });

            result.IsSuccess.Should().BeTrue();
        }

        [Fact]
        public void TakeOnlyN_OnASingleObject_LeavesItAnObject()
        {
            var first = Transform("single", "{\"id\":\"a\"}");
            first.take_only_n = 5;

            RunScript(first, Transform("show", "{{model.id}}", isText: true)).Model.Should().Be("a");
        }

        [Theory]
        [InlineData("token=abc==", "{{args.token}}", "abc==")]
        [InlineData("verbose", "got[{{args.verbose}}]", "got[]")]
        public void Args_UnusualValues(string arg, string template, string expected)
        {
            var result = RunScript(new CommandLineOptions
            {
                Args = new[] { arg },
                Direct = new SequenceScript { sequence = new List<SequenceItem> { Transform("show", template, isText: true) } }
            });

            result.Model.Should().Be(expected);
        }

        [Fact]
        public void StepWithoutAName_DoesntCrash()
        {
            RunScript(Transform(null, "hi", isText: true)).Notation.Should().Contain("unnamed->Result:hi");
        }

        [Fact]
        public void SameNameTwice_StillDrawsTheResult()
        {
            var result = RunScript(Transform("same", "one", isText: true), Transform("same", "two", isText: true));

            result.Notation.Should().Contain("same->Result:two");
        }

        #endregion

        #region fail hole

        private static SequenceScript FailingFanOut(string list, params SequenceItem[] failSequence) => new SequenceScript
        {
            fail_hole = new SequenceScript.FailHole { is_fail_to_sequence = true, stderr_template = "oops", sequence = failSequence.ToList() },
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
            var result = RunScript(new CommandLineOptions { Direct = FailingFanOut(list, Transform("report", "fail report", isText: true)) });

            result.IsSuccess.Should().BeFalse();
            result.Error.Split('\n').Count(line => line.Trim() == "fail report").Should().Be(expectedFails);
        }

        [Fact]
        public void FailHoleSequence_DoesntDisturbTheResultArrow()
        {
            var script = FailingFanOut("[1]", Transform("report", "fail report", isText: true));
            script.is_output_after_failure = true;

            RunScript(new CommandLineOptions { Direct = script }).Notation.Should().Contain("always fails-xResult:");
        }

        [Fact]
        public void FailHoleSequence_VariablesReachLaterSteps()
        {
            var json = WriteFile("a.json", "{\"id\":\"seven\"}");

            var result = RunScript(new CommandLineOptions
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
            var script = LoadYaml($"fail_hole:\n  {setting}\nsequence:\n  - name: first\n    check:\n      pass_template: 'false'\n");

            var result = RunScript(new CommandLineOptions { Direct = script });

            result.IsSuccess.Should().BeFalse();
            (result.Error.Length > 0).Should().Be(isErrorExpected);
        }

        #region command line

        private const string PassingScript = "name: my journey\nrun_id: my run\nsequence:\n  - name: first\n    transform:\n      new_model_template: one\n  - name: second\n    transform:\n      new_model_template: two\n";
        private const string FailingScript = "sequence:\n  - name: first\n    check:\n      pass_template: 'false'\n";
        private const string CrashingScript = "fail_hole:\n  stderr_template: '{{nope.nope}}'\n" + FailingScript;

        private (int ExitCode, string StdOut, string StdErr) RunProgram(string yaml, string options = "")
        {
            var script = WriteFile("script.yml", yaml);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{script}\" {options}")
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
            var script = WriteFile("script.yml", PassingScript);
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" -y \"{script}\" --quiet")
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
        public void CommandLine_StdInOption_ReadsTheScriptFromStdIn()
        {
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(Program).Assembly.Location}\" --stdin --quiet")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true
            });
            var stdOut = process.StandardOutput.ReadToEndAsync();
            process.StandardInput.Write(PassingScript);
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
            var result = RunScript(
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
            var script = Encoding.UTF8.GetBytes($"sequence:\n  - name: a\n    transform:\n      new_model_template: '{NonEnglish}'\n");
            if (isByteOrderMark)
                process.StandardInput.BaseStream.Write(Encoding.UTF8.GetPreamble());
            process.StandardInput.BaseStream.Write(script);
            process.StandardInput.Close();
            process.WaitForExit();

            stdOut.Result.Trim().Should().Be($"\"{NonEnglish}\"");
        }

        [Fact]
        public void CommandLine_Success_ShowsProgressThenDiagramThenResult()
        {
            var (exitCode, stdOut, stdErr) = RunProgram(PassingScript);

            exitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Should().StartWith("my run - first").And.Contain("title my journey").And.Contain("first->second:one").And.Contain("second->Result:two");
            stdOut.TrimEnd().Should().EndWith("\"two\"");
        }

        [Fact]
        public void CommandLine_Quiet_StdOutOnlyHasTheResult()
        {
            var (exitCode, stdOut, stdErr) = RunProgram(PassingScript, "--quiet");

            exitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Trim().Should().Be("\"two\"");
        }

        [Fact]
        public void CommandLine_ProgressFile_StdOutOnlyHasTheResult()
        {
            var progressFile = Path.Combine(folder, "progress.txt");

            var (exitCode, stdOut, stdErr) = RunProgram(PassingScript, $"--progress-file \"{progressFile}\"");

            exitCode.Should().Be(0);
            stdErr.Should().BeEmpty();
            stdOut.Trim().Should().Be("\"two\"");
            File.ReadAllText(progressFile).Should().StartWith("my run - first").And.Contain("second->Result:two");
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("--verbose", true)]
        [InlineData("-v", true)]
        public void CommandLine_DetailsNeedVerbose_ButTheDiagramAlwaysHasThem(string options, bool isDetailExpected)
        {
            var progressFile = Path.Combine(folder, "progress.txt");

            var toStdOut = RunProgram(PassingScript, options).StdOut.Replace("\r", "");
            var toFile = RunProgram(PassingScript, $"{options} --progress-file \"{progressFile}\"");

            toFile.StdOut.Trim().Should().Be("\"two\"");
            foreach (var progress in new[] { toStdOut, File.ReadAllText(progressFile).Replace("\r", "") })
            {
                var diagramStart = progress.IndexOf("title my journey");
                var lines = progress.Substring(0, diagramStart).Split('\n', StringSplitOptions.RemoveEmptyEntries);

                lines.Where(line => line.StartsWith("my run - ")).Should().Equal(
                    "my run - first - Started", "my run - first - Success", "my run - second - Started", "my run - second - Success");
                lines.Contains("Transforming model...").Should().Be(isDetailExpected);
                (lines.Length > 4).Should().Be(isDetailExpected);
                progress.Substring(diagramStart).Should().Contain("Transforming model...");
            }
        }

        [Fact]
        public void CommandLine_QuietWinsOverVerbose()
            => RunProgram(PassingScript, "--quiet --verbose").StdOut.Trim().Should().Be("\"two\"");

        [Theory]
        [InlineData("", false)]
        [InlineData("--verbose", true)]
        public void CommandLine_AFail_AlwaysShowsItsBreadcrumb_AndItsMessageOnStdErr(string options, bool isDetailExpected)
        {
            var (exitCode, stdOut, stdErr) = RunProgram(FailingScript, options);

            exitCode.Should().Be(1);
            stdOut.Should().Contain(" - first - Failed");
            stdOut.Contains("Failed check: 'first'").Should().Be(isDetailExpected);
            stdErr.Should().Contain("Failed check: 'first'");
        }

        [Theory]
        [InlineData(FailingScript, 1, "Failed check: 'first'")]
        [InlineData(CrashingScript, 2, "nope.nope")]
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

        #region loading scripts

        private SequenceScript LoadYaml(string yaml) => new LoadScript().LoadYamlFile(WriteFile("script.yml", yaml));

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
            var script = LoadYaml($"sequence:\n  - name: a\n    http:\n      url: {written}\n");

            script.sequence.Single().http.url.Should().Be(expected);
        }

        [Fact]
        public void Yaml_NumbersAndBooleansStillLoad()
        {
            var script = LoadYaml("client_timeout_seconds: 5\nis_output_after_failure: true\nsequence:\n  - name: a\n    max_retries: 2\n    is_continue_on_failure: true\n");

            script.client_timeout_seconds.Should().Be(5);
            script.is_output_after_failure.Should().BeTrue();
            script.sequence.Single().max_retries.Should().Be(2);
            script.sequence.Single().is_continue_on_failure.Should().BeTrue();
        }

        [Fact]
        public void Yaml_KeyStartingWithUnderscore_DoesntCrash()
        {
            var script = LoadYaml("_comment: hello\nname: my script\n");

            script.Should().NotBeNull();
            script.name.Should().Be("my script");
        }

        [Theory]
        [InlineData("sequence:\n  - name: a\n    transform:\n      new_model_template: '{\"id\":\"a\"}'\n")]
        [InlineData("{\"sequence\":[{\"name\":\"a\",\"transform\":{\"new_model_template\":\"{\\\"id\\\":\\\"a\\\"}\"}}]}")]
        public void StdIn_ScriptIsRead_YamlOrJson(string contents)
        {
            var original = Console.In;
            try
            {
                Console.SetIn(new StringReader(contents));
                RunScript(new CommandLineOptions { IsStdIn = true }).Output.Should().Contain("\"id\": \"a\"");
            }
            finally { Console.SetIn(original); }
        }

        #endregion
    }
}
