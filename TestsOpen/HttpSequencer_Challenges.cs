using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// challenge1.yaml to challenge7.yaml, which are for finding what PlainSequencer can't cope with, using APIs that are made for testing.
    /// Those APIs are needed for most of them, so only challenge4.yaml and challenge5.yaml have canned replies as well. The live tests are skipped, as in HttpSequencer_FreeApis
    /// </summary>
    public class HttpSequencer_Challenges : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public void Dispose()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        private RecipeRunner.Result Run(int challenge, IHttpClientProvider httpClientProvider = null)
            => RecipeRunner.Run(new CommandLineOptions
            {
                YamlFile = Path.Combine(AppContext.BaseDirectory, $"challenge{challenge}.yaml"),
                Args = new[] { $"output={folder}" }
            }, httpClientProvider);

        private static void ShouldPass(RecipeRunner.Result result)
        {
            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public void EveryChallenge_HasNoMistakesOrHints(int challenge)
        {
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = Path.Combine(AppContext.BaseDirectory, $"challenge{challenge}.yaml"), IsCheckRecipe = true, Args = Array.Empty<string>() });

            ShouldPass(result);
            result.Output.Should().StartWith("No mistakes found");
        }

        [Fact]
        public void Challenge4_WithACannedCrowd_PutsEveryCommentOnTheRightPost()
        {
            var crowd = new CannedCrowd();

            var result = Run(4, crowd);

            ShouldPass(result);
            crowd.RequestCount.Should().Be(1 + 10 + 100);
            JObject.Parse(result.Output)["comments"].Value<int>().Should().Be(500);
        }

        [Fact]
        public void Challenge5_WithACannedEcho_KeepsHoldOfTheBaton() => ShouldPass(Run(5, new Echo()));

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge1_WithTheRealApi_ClearsEveryObstacle()
        {
            var result = Run(1);

            ShouldPass(result);
            JArray.Parse(result.Output).Should().HaveCount(18);
        }

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge2_WithTheRealApi_GetsTheSameOrderEachWay()
        {
            var result = Run(2);

            ShouldPass(result);
            JArray.Parse(result.Output).Select(line => line.ToString().Split(' ')[0]).Should().Equal("GraphQL", "SOAP");
        }

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge3_WithTheRealApi_AddsUp() => ShouldPass(Run(3));

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge4_WithTheRealApi_PutsEveryCommentOnTheRightPost() => ShouldPass(Run(4));

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge5_WithTheRealApi_KeepsHoldOfTheBaton() => ShouldPass(Run(5));

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge6_WithTheRealApi_LeavesNobodyBehind() => ShouldPass(Run(6));

        [HttpSequencer_FreeApis.LiveFact]
        [Trait("Category", "Live")]
        public void Challenge7_WithTheRealApi_OpensEveryLock()
        {
            var result = Run(7);

            ShouldPass(result);
            JArray.Parse(result.Output).Should().HaveCount(13);
        }

        /// <summary>An API whose replies depend on the request</summary>
        private abstract class CannedApi : HttpMessageHandler, IHttpClientProvider
        {
            private int requestCount;

            protected CannedApi() => Client = new HttpClient(this);

            public HttpClient Client { get; }
            public CookieContainer CookieContainer { get; } = new CookieContainer();
            public int RequestCount => requestCount;

            protected abstract JToken Reply(string pathAndQuery, string body);

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref requestCount);
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Reply(request.RequestUri.PathAndQuery, body).ToString(), Encoding.UTF8, "application/json") };
            }
        }

        /// <summary>10 users with 10 posts each, that have 5 comments each</summary>
        private class CannedCrowd : CannedApi
        {
            protected override JToken Reply(string pathAndQuery, string body)
            {
                if (pathAndQuery == "/users")
                    return new JArray(Enumerable.Range(1, 10).Select(id => new JObject { ["id"] = id, ["username"] = $"user{id}" }));

                var of = int.Parse(Regex.Match(pathAndQuery, @"\d+").Value);
                return pathAndQuery.StartsWith("/posts?userId=")
                    ? new JArray(Enumerable.Range((of - 1) * 10 + 1, 10).Select(id => new JObject { ["userId"] = of, ["id"] = id }))
                    : new JArray(Enumerable.Range((of - 1) * 5 + 1, 5).Select(id => new JObject { ["postId"] = of, ["id"] = id }));
            }
        }

        private class Echo : CannedApi
        {
            protected override JToken Reply(string pathAndQuery, string body)
            {
                using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(body)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
                return new JObject { ["json"] = JToken.Load(reader) };
            }
        }
    }
}
