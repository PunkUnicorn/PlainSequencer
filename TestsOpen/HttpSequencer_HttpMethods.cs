using FluentAssertions;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The method and body of an http step, for each method. These read what is really sent, as dotnet treats some methods differently
    /// </summary>
    public class HttpSequencer_HttpMethods : IDisposable
    {
        private readonly RawServer server = new RawServer();

        public void Dispose() => server.Dispose();

        [Theory]
        [InlineData("GET")]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        [InlineData("HEAD")]
        [InlineData("OPTIONS")]
        [InlineData("TRACE")]
        [InlineData("QUERY")]
        [InlineData("PROPFIND")]
        public void Body_IsSent_WithEveryMethod(string method)
        {
            var result = Run($"method: {method}", "content_type: application/json", "body: '{\"city\":\"{{args.city}}\"}'");

            result.Error.Should().BeEmpty();
            var request = server.Requests.Should().ContainSingle().Subject;
            request.Method.Should().Be(method);
            request.Body.Should().Be("{\"city\":\"Zoë\"}");
            request.Headers["Content-Type"].Should().Be("application/json; charset=utf-8");
            request.Headers["Content-Length"].Should().Be("15", "ë is two bytes");
        }

        [Theory]
        [InlineData("get")]
        [InlineData("post")]
        [InlineData("put")]
        [InlineData("patch")]
        [InlineData("delete")]
        [InlineData("head")]
        [InlineData("options")]
        [InlineData("trace")]
        [InlineData("query")]
        [InlineData("propfind")]
        [InlineData("' Patch '")]
        public void Method_IsSentInCapitals_HoweverItIsWritten(string method)
        {
            var result = Run($"method: {method}");

            result.Error.Should().BeEmpty();
            server.Requests.Should().ContainSingle().Which.Method.Should().Be(method.Trim('\'', ' ').ToUpperInvariant());
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("DELETE")]
        [InlineData("HEAD")]
        [InlineData("OPTIONS")]
        [InlineData("TRACE")]
        [InlineData("PROPFIND")]
        public void NoBody_HasNoContentType(string method)
        {
            // Some APIs refuse a DELETE that says it has JSON, but has nothing in it
            Run($"method: {method}", "content_type: application/json").Error.Should().BeEmpty();

            var request = server.Requests.Should().ContainSingle().Subject;
            request.Headers.Should().NotContainKey("Content-Type");
            request.Headers["Accept"].Should().Be("application/json");
            request.Body.Should().BeEmpty();
        }

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        public void NoBody_StillHasALength_WhenTheMethodUsuallyHasOne(string method)
        {
            Run($"method: {method}", "content_type: application/json").Error.Should().BeEmpty();

            var request = server.Requests.Should().ContainSingle().Subject;
            request.Headers["Content-Length"].Should().Be("0");
            request.Headers["Content-Type"].Should().Be("application/json; charset=utf-8");
        }

        [Theory]
        [InlineData("breadcrumb: no method at all")]
        [InlineData("method:")]
        [InlineData("method: ''")]
        [InlineData("method: ' '")]
        public void MissingMethod_IsGet(string setting)
        {
            var result = Run(setting, "success_breadcrumb: 'used {{settings.http.method}}'");

            result.Error.Should().BeEmpty();
            result.Progress.Should().Contain("used get");
            server.Requests.Should().ContainSingle().Which.Method.Should().Be("GET");
        }

        [Theory]
        [InlineData("body:")]
        [InlineData("body: ''")]
        [InlineData("body: '{{model}}'")]
        public void BlankBody_IsTheSameAsNone(string body)
        {
            Run("method: get", body).Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Headers.Should().NotContainKey("Content-Type");
        }

        [Fact]
        public void Body_IsSentAgain_WithEachRetry()
        {
            server.FailFirst = 1;

            Run("method: get", "body: hello", "max_retries: 1").Error.Should().BeEmpty();

            server.Requests.Select(request => request.Body).Should().Equal("hello", "hello");
        }

        [Fact]
        public void Head_GivesAnEmptyResult_ButItsSavesHaveTheReply()
        {
            var filename = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}.txt");
            try
            {
                var result = Run("method: head", $"save: {{ filename: '{filename}', content_template: '{{{{response.status_code}}}} {{{{response.content_length}}}} [{{{{this_model}}}}]' }}");

                result.Error.Should().BeEmpty();
                File.ReadAllText(filename).Should().Be("OK 2 []");
            }
            finally
            {
                File.Delete(filename);
            }
        }

        [Theory]
        [InlineData("method: 'get it'", "isn't an http method")]
        [InlineData("method: connect", "a method of connect")]
        public void MethodThatCantWork_IsAMistake(string setting, string expected)
        {
            var result = Run(setting);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Mistakes in the recipe").And.Contain("'ask' has").And.Contain(expected);
            server.Requests.Should().BeEmpty();
        }

        /// <summary>Settings of the step go beside http, and the rest inside it</summary>
        private RecipeRunner.Result Run(params string[] settings)
        {
            var isStepSetting = settings.ToLookup(setting => new[] { "max_retries", "success_breadcrumb" }.Contains(setting.Split(':')[0]));
            var yaml = string.Join("\n", new[] { "sequence:", "  - name: ask" }
                .Concat(isStepSetting[true].Select(setting => $"    {setting}"))
                .Append("    http:")
                .Append($"      url: {server.Url}")
                .Concat(isStepSetting[false].Select(setting => $"      {setting}")));

            var filename = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}.yml");
            File.WriteAllText(filename, yaml);
            try
            {
                return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = new[] { "city=Zoë" } });
            }
            finally
            {
                File.Delete(filename);
            }
        }

        private class RawRequest
        {
            public string Method;
            public Dictionary<string, string> Headers;
            public string Body;
        }

        /// <summary>Reads the request itself, so that nothing tidies it up before the tests see it</summary>
        private class RawServer : IDisposable
        {
            private readonly TcpListener listener;
            private readonly List<RawRequest> requests = new List<RawRequest>();

            public string Url { get; }
            public int FailFirst { get; set; }
            public RawRequest[] Requests { get { lock (requests) return requests.ToArray(); } }

            public RawServer()
            {
                var port = FreePort.Find();
                Url = $"http://127.0.0.1:{port}/";
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();

                // Keeps this off xUnit's own few threads
                Task.Run(async () =>
                {
                    while (true)
                    {
                        try
                        {
                            using var client = await listener.AcceptTcpClientAsync();
                            await ReplyAsync(client.GetStream());
                        }
                        catch (ObjectDisposedException) { return; }
                        catch (SocketException) { return; }
                        catch (IOException) { }
                    }
                });
            }

            private async Task ReplyAsync(Stream stream)
            {
                var head = new List<byte>();
                var next = new byte[1];
                while (!(head.Count >= 4 && head.TakeLast(4).SequenceEqual("\r\n\r\n"u8.ToArray())))
                {
                    await stream.ReadExactlyAsync(next);
                    head.Add(next[0]);
                }

                var lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                var request = new RawRequest
                {
                    Method = lines[0].Split(' ')[0],
                    Headers = lines.Skip(1).Select(line => line.Split(": ", 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase)
                };

                var body = new byte[int.Parse(request.Headers.GetValueOrDefault("Content-Length", "0"))];
                await stream.ReadExactlyAsync(body);
                request.Body = Encoding.UTF8.GetString(body);

                int count;
                lock (requests)
                {
                    requests.Add(request);
                    count = requests.Count;
                }

                var reply = request.Method == "HEAD" ? "" : "{}";
                var status = count <= FailFirst ? "500 Broken" : "200 OK";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{reply}"));
            }

            public void Dispose() => listener.Stop();
        }
    }
}
