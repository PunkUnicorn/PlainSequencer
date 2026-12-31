using FluentAssertions;
using Newtonsoft.Json;
using PlainSequencer.Stuff.Interfaces;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace PactTests_Shared
{
    /// <summary>
    /// Stands in for an API, and checks that it was sent exactly the requests it expects. Any other request gets a 500.
    /// Nothing goes over the network, so there is no server or port
    /// </summary>
    public class ExpectedRequests : HttpMessageHandler, IHttpClientProvider
    {
        public const string Url = "http://some-api.test";

        private class Reply
        {
            public int Status;
            public string ContentType;
            public string Body;
        }

        /// <summary>A null reply means that the server can't be reached</summary>
        private readonly Dictionary<string, Reply> replies = new Dictionary<string, Reply>();
        private readonly List<string> actualRequests = new List<string>();

        public ExpectedRequests() => Client = new HttpClient(this);

        public HttpClient Client { get; }
        public CookieContainer CookieContainer { get; } = new CookieContainer();

        public ExpectedRequests ExpectGet(string path, string accept, string reply, string contentType, int status = 200)
        {
            replies.Add(Describe("GET", Url + path, $"Accept: {accept}", ""), new Reply { Status = status, ContentType = contentType, Body = reply });
            return this;
        }

        public ExpectedRequests ExpectGetJson(string path, object reply)
            => ExpectGet(path, "application/json", JsonConvert.SerializeObject(reply), "application/json; charset=utf-8");

        public ExpectedRequests ExpectGetFromMissingServer(string url, string accept)
        {
            replies.Add(Describe("GET", url, $"Accept: {accept}", ""), null);
            return this;
        }

        /// <summary>Checks that each expected request was sent once, in any order, and that nothing else was sent</summary>
        public void Verify() => actualRequests.Should().BeEquivalentTo(replies.Keys);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>());
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var actual = Describe(request.Method.Method, request.RequestUri.AbsoluteUri, string.Join("\n", headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")), body);
            actualRequests.Add(actual);

            if (!replies.TryGetValue(actual, out var reply))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("Unexpected request") };

            if (reply == null)
                throw new HttpRequestException("No such server");

            var content = new StringContent(reply.Body);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(reply.ContentType);
            return new HttpResponseMessage((HttpStatusCode)reply.Status) { Content = content };
        }

        private static string Describe(string method, string url, string headers, string body) => $"{method} {url}\n{headers}\n\n{body}";
    }
}
