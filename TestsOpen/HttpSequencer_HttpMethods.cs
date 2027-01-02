using FluentAssertions;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The method, content type and body of an http step, for each method, and the names of its headers and queries. These read what is really sent, as dotnet treats some methods differently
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

        [Fact]
        public void AllOfARequest_CanComeFromTemplates()
        {
            var result = Run("method: '{{args.method}}'", "content_type: ' {{args.type}} '", "body: '{}'",
                "header: [ { key: 'x-{{args.suffix}}', value: '{{args.method}}' } ]",
                "query: [ { key: '{{args.type}}', value: 'a b' }, { key: 'plain', value: '1' } ]",
                "success_breadcrumb: 'used {{settings.http.method}} {{step.working_method}}'");

            result.Error.Should().BeEmpty();
            result.Progress.Should().Contain("used patch patch");
            var request = server.Requests.Should().ContainSingle().Subject;
            request.Method.Should().Be("PATCH");
            request.Target.Should().Be("/?application%2Fjson=a%20b&plain=1");
            request.Headers["Content-Type"].Should().Be("application/json; charset=utf-8");
            request.Headers["Accept"].Should().Be("application/json");
            request.Headers["x-Rome"].Should().Be("patch");
        }

        [Fact]
        public void AcceptHeader_StillWorks_WhenItsNameIsATemplate()
        {
            Run("header: [ { key: '{{\"accept\"}}', value: 'text/html, image/png' } ]").Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Headers["Accept"].Should().Be("text/html, image/png");
        }

        [Fact]
        public void BlankMethodFromATemplate_IsGet()
        {
            Run("method: ' {{args.not_given}} '").Error.Should().BeEmpty();

            server.Requests.Should().ContainSingle().Which.Method.Should().Be("GET");
        }

        [Theory]
        [InlineData("content_type: ''")]
        [InlineData("content_type: ' '")]
        [InlineData("content_type: '{{args.not_given}}'")]
        public void BlankContentType_IsTheSameAsNone(string contentType)
        {
            Run("method: post", contentType, "body: hello").Error.Should().BeEmpty();

            var request = server.Requests.Should().ContainSingle().Subject;
            request.Headers["Content-Type"].Should().Be("text/plain; charset=utf-8");
            request.Headers["Accept"].Should().Be("text/plain");
        }

        [Theory]
        [InlineData("method: '{{args.suffix}} it'", "'ask' has a method of 'Rome it', which isn't an http method")]
        [InlineData("method: '{{\"connect\"}}'", "'ask' has a method of connect")]
        [InlineData("query: [ { key: '{{args.not_given}}', value: a } ]", "query has an entry with a blank key")]
        [InlineData("header: [ { key: '{{args.not_given}}', value: a } ]", "header has an entry with a blank key")]
        public void TemplateThatGivesSomethingThatCantWork_FailsTheStep_WithoutARetry(string setting, string expected)
        {
            var result = Run(setting, "max_retries: 1", "fail_breadcrumb: 'tries {{step.action_execute_count}}'");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain(expected);
            result.Progress.Should().NotContain("tries 2").And.Contain("tries ");
            server.Requests.Should().BeEmpty();
        }

        [Theory]
        [InlineData("gzip")]
        [InlineData("deflate")]
        [InlineData("br")]
        public void CompressedReply_IsExpanded_WithoutAddingToTheRequest(string encoding)
        {
            server.Compression = encoding;

            var result = Run("method: get");

            result.Error.Should().BeEmpty();
            result.Output.Should().Contain("\"city\": \"Zoë\"");
            server.Requests.Should().ContainSingle().Which.Headers.Should().NotContainKey("Accept-Encoding");
        }

        [Fact]
        public void ReplyThatOnlySaysItIsCompressed_FailsTheStep_AndSaysWhy()
        {
            server.Compression = "gzip";
            server.IsCompressionALie = true;

            Run("method: get").Error.Should().Contain("says that it's compressed with gzip, but it can't be expanded");
        }

        [Theory]
        [InlineData("gzip")]
        [InlineData("deflate")]
        [InlineData("br")]
        public void CompressedReply_ThatIsCutShort_FailsTheStep_RatherThanLosingTheEnd(string encoding)
        {
            server.Compression = encoding;
            server.IsCompressionCutShort = true;

            Run("method: get").Error.Should().Contain($"says that it's compressed with {encoding}, but it can't be expanded");
        }

        [Fact]
        public void HeaderWithAnyLetters_CanBeSent()
        {
            Run("header: [ { key: x-name, value: '{{args.city}}' } ]").Error.Should().BeEmpty();

            // The server reads its bytes as letters, and ë is two of them
            server.Requests.Should().ContainSingle().Which.Headers["X-Name"].Should().Be("Zo\u00c3\u00ab");
        }

        [Theory]
        [InlineData("Zo\u00c3\u00ab")] // In utf-8
        [InlineData("Zo\u00eb")] // As older servers have it
        public void HeaderWithAnyLetters_CanBeRead(string bytes)
        {
            server.RawReply = Encoding.Latin1.GetBytes($"HTTP/1.1 200 OK\r\nX-Name: {bytes}\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}");

            Run("repeat_until: '{{response.headers[\"x-name\"] == \"Zoë\"}}'", "max_repeats: 1").Error.Should().BeEmpty();
        }

        [Fact]
        public void DroppedConnection_SaysWhatWentWrong()
        {
            server.RawReply = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 100\r\nConnection: close\r\n\r\nabc");

            Run("method: get").Error.Should().Contain("ended prematurely");
        }

        /// <summary>Settings of the step go beside http, and the rest inside it</summary>
        private RecipeRunner.Result Run(params string[] settings)
        {
            var isStepSetting = settings.ToLookup(setting => new[] { "max_retries", "repeat_until", "max_repeats", "success_breadcrumb", "fail_breadcrumb" }.Contains(setting.Split(':')[0]));
            var yaml = string.Join("\n", new[] { "sequence:", "  - name: ask" }
                .Concat(isStepSetting[true].Select(setting => $"    {setting}"))
                .Append("    http:")
                .Append($"      url: {server.Url}")
                .Concat(isStepSetting[false].Select(setting => $"      {setting}")));

            var filename = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}.yml");
            File.WriteAllText(filename, yaml);
            try
            {
                return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = new[] { "city=Zoë", "method=patch", "type=application/json", "suffix=Rome" } });
            }
            finally
            {
                File.Delete(filename);
            }
        }

        private class RawRequest
        {
            public string Method;
            public string Target;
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
            /// <summary>How to compress the reply, whatever was asked for, or null</summary>
            public string Compression { get; set; }
            public bool IsCompressionALie { get; set; }
            public bool IsCompressionCutShort { get; set; }
            /// <summary>Sent as it is, or null for the usual one</summary>
            public byte[] RawReply { get; set; }
            public RawRequest[] Requests { get { lock (requests) return requests.ToArray(); } }

            public RawServer()
            {
                // Any free port is fine here, as it's never let go of before it's used
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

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

                var lines = Encoding.Latin1.GetString(head.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                var request = new RawRequest
                {
                    Method = lines[0].Split(' ')[0],
                    Target = lines[0].Split(' ')[1],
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
                if (RawReply is not null)
                {
                    await stream.WriteAsync(RawReply);
                    return;
                }

                if (Compression is not null)
                {
                    const string city = "{\"city\":\"Zoë\"}";
                    var compressed = IsCompressionALie ? Encoding.UTF8.GetBytes(city) : Compress(city, Compression);
                    if (IsCompressionCutShort)
                        compressed = compressed[..^6];
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Encoding: {Compression}\r\nContent-Length: {compressed.Length}\r\nConnection: close\r\n\r\n"));
                    await stream.WriteAsync(compressed);
                    return;
                }

                var status = count <= FailFirst ? "500 Broken" : "200 OK";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{reply}"));
            }

            private static byte[] Compress(string text, string encoding)
            {
                var compressed = new MemoryStream();
                using (Stream compressor = encoding switch
                {
                    "gzip" => new GZipStream(compressed, CompressionMode.Compress),
                    "deflate" => new ZLibStream(compressed, CompressionMode.Compress),
                    _ => new BrotliStream(compressed, CompressionMode.Compress)
                })
                    compressor.Write(Encoding.UTF8.GetBytes(text));
                return compressed.ToArray();
            }

            public void Dispose() => listener.Stop();
        }
    }
}
