using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>expect_status, for an API that should refuse something, and where a step's response can be used</summary>
    public class HttpSequencer_ExpectStatus : IDisposable
    {
        private readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}")).FullName;
        private readonly StatusApi api = new StatusApi();

        public void Dispose() => Directory.Delete(folder, true);

        private RecipeRunner.Result Run(string recipe, params string[] args)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, recipe);
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, Args = args, HtmlFile = Path.Combine(folder, "run.html") }, api);
        }

        private RecipeRunner.Result RunExpecting(string expectStatus, int status, string more = "") => Run($@"
sequence:
  - name: ask
    http:
      url: http://canned/{status}
      expect_status: {expectStatus}
{more}");

        [Theory]
        [InlineData("404", 404)]
        [InlineData("'404'", 404)]
        [InlineData("4xx", 429)]
        [InlineData("4XX", 400)]
        [InlineData("[ 401, 403 ]", 403)]
        [InlineData("[ 2xx, 404 ]", 204)]
        [InlineData("'400, 422'", 422)]
        [InlineData("any", 200)]
        [InlineData("any", 500)]
        [InlineData("'{{400 + 4}}'", 404)]
        [InlineData("'{{[401, 403]}}'", 403)]
        [InlineData("", 200)]
        [InlineData("'{{args.none}}'", 200)]
        [InlineData("[]", 200)]
        public void ExpectedStatus_IsASuccess(string expectStatus, int status)
        {
            var result = RunExpecting(expectStatus, status);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            result.Output.Should().Contain($"said {status}", "the reply is the step's result, whatever its status");
        }

        [Theory]
        [InlineData("404", 200, "Expected a status of 404, but it was 200 OK")]
        [InlineData("404", 500, "Expected a status of 404, but it was 500 InternalServerError")]
        [InlineData("[ 4xx, 500 ]", 503, "Expected a status of 4xx or 500, but it was 503 ServiceUnavailable")]
        [InlineData("200", 201, "Expected a status of 200, but it was 201 Created")]
        [InlineData("404", 299, "Expected a status of 404, but it was 299\n")]
        [InlineData("'{{args.none}}'", 404, "Http response status code: NotFound")]
        public void OtherStatuses_Fail_AndSayWhatWasExpected(string expectStatus, int status, string message)
        {
            var result = RunExpecting(expectStatus, status);

            result.IsSuccess.Should().BeFalse();
            result.Error.ReplaceLineEndings("\n").Should().Contain(message).And.Contain($"said {status}");
        }

        [Fact]
        public void ThePictures_SayWhatTheStatusWas()
        {
            const string Note = "The status was 404 NotFound, as expected";

            RunExpecting("404", 404).Notation.Should().Contain(Note);

            File.ReadAllText(Path.Combine(folder, "run.html")).Should().Contain(Note);
        }

        [Theory]
        [InlineData("404s")]
        [InlineData("[ 200, 4x ]")]
        [InlineData("999")]
        [InlineData("none")]
        public void Nonsense_IsAMistake_BeforeAnythingRuns(string expectStatus)
        {
            var result = RunExpecting(expectStatus, 200);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Mistakes in the recipe").And.Contain("'ask' has an expect_status of").And.NotContain("200,");
            api.Requests.Should().BeEmpty();
        }

        [Fact]
        public void NonsenseFromATemplate_FailsTheStep_BeforeItIsSent()
        {
            var result = RunExpecting("'{{\"no\" + \"ne\"}}'", 200, "    max_retries: 3");

            result.Error.Should().Contain("has an expect_status of none");
            api.Requests.Should().BeEmpty();
        }

        [Fact]
        public void Retries_AreForStatusesThatAreNotExpected()
        {
            api.First.Enqueue(200);
            api.First.Enqueue(503);

            var result = RunExpecting("404", 404, "    max_retries: 5\n    retry_type: fast-backoff");

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            api.Requests.Should().HaveCount(3);
        }

        [Fact]
        public void EachItem_CanExpectItsOwn()
        {
            var result = Run(@"
sequence:
  - name: cases
    transform: { new_model_template: '[ { ""ask"": 200 }, { ""ask"": 404, ""expect"": 404 }, { ""ask"": 422, ""expect"": [400, 422] }, { ""ask"": 401, ""expect"": ""401 403"" } ]' }
  - name: try
    is_fan_out: true
    http: { url: 'http://canned/{{model.ask}}', expect_status: '{{model.expect}}' }
");

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            JArray.Parse(result.Output).Should().HaveCount(4);
        }

        [Fact]
        public void Response_IsInNewVariables_ForLaterSteps()
        {
            var result = Run(@"
sequence:
  - name: ask
    http: { url: 'http://canned/429', expect_status: any }
    new_variables:
      - { key: status, value: '{{response.status}}' }
      - { key: headers, value: '{{response.headers}}' }
      - { key: wait, value: '{{response.headers[""Retry-After""]}}' }
  - name: tell
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{status + 1}} {{status == 429}} {{wait}} {{headers[""retry-after""]}} {{headers.location}} {{headers[""content-type""]}} {{headers[""x-two""]}} [{{headers.none}}]'
");

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            result.Output.Should().Contain("430 true 7 7 http://canned/new text/plain; charset=utf-8 a, b []");
        }

        [Fact]
        public void Response_IsInRepeats()
        {
            api.First.Enqueue(200);
            api.First.Enqueue(200);

            var result = Run(@"
sequence:
  - name: wait until it has gone
    repeat_until: '{{response.status == 404}}'
    repeat_model: '{{response.headers.location}}'
    http: { url: '{{model ?? ""http://canned/404""}}', expect_status: [ 200, 404 ] }
    new_variables: [ { key: goes, value: '{{repeat_no}}' } ]
  - name: goes
    transform: { new_model_template: '{{goes}}' }
");

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            result.Output.Trim().Should().EndWith("3");
            api.Requests.Should().Equal("http://canned/404", "http://canned/new", "http://canned/new");
        }

        [Fact]
        public void WholeResponse_CanBeAVariable()
        {
            var result = Run(@"
sequence:
  - name: ask
    http: { url: 'http://canned/404', expect_status: 404 }
    new_variables: [ { key: reply, value: '{{response}}' } ]
  - name: tell
    transform: { is_new_model_plain_text: true, new_model_template: '{{reply.status}} {{reply.status_code}} {{reply.is_success_status_code}} {{reply.headers.location}} {{reply.content}}' }
");

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            result.Output.Should().Contain("404 NotFound false http://canned/new said 404");
        }

        [Fact]
        public void WholeResponse_IsWrittenAsJson()
        {
            var result = Run(@"
sequence:
  - name: ask
    http: { url: 'http://canned/404', expect_status: 404 }
    new_variables: [ { key: reply, value: '{{response}}' } ]
  - name: tell
    transform: { new_model_template: '{{reply}}' }
");

            result.Error.Should().BeEmpty();
            result.Output.Should().Contain("\"status\": 404").And.Contain("\"status_code\": \"NotFound\"").And.NotContain("HttpReply");
        }

        /// <summary>Replies with the status that the url ends with, or 404, apart from any in First</summary>
        private class StatusApi : HttpMessageHandler, IHttpClientProvider
        {
            public StatusApi() => Client = new HttpClient(this);

            public HttpClient Client { get; }
            public CookieContainer CookieContainer { get; } = new CookieContainer();
            public Queue<int> First { get; } = new Queue<int>();
            public List<string> Requests { get; } = new List<string>();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request.RequestUri.AbsoluteUri);
                var status = First.Count > 0 ? First.Dequeue() : int.TryParse(request.RequestUri.Segments[^1], out var asked) ? asked : 404;
                var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent($"said {status}") };
                response.Headers.Add("Location", "http://canned/new");
                response.Headers.Add("Retry-After", "7");
                response.Headers.Add("X-Two", new[] { "a", "b" });
                return Task.FromResult(response);
            }
        }
    }
}
