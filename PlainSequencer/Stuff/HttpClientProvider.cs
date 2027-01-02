using PlainSequencer.Stuff.Interfaces;
using System.Net;
using System.Net.Http;
namespace PlainSequencer.Stuff
{
    public class HttpClientProvider : IHttpClientProvider
    {
        private readonly HttpMessageHandler handler;

        public HttpClientProvider() : this(new HttpClientHandler()) { }

        private HttpClientProvider(HttpMessageHandler handler)
        {
            this.handler = handler;
            Client = new HttpClient(handler, disposeHandler: false);
            Client.DefaultRequestHeaders.Clear();
        }

        public HttpClient Client { get; }

        public CookieContainer CookieContainer { get; } = new CookieContainer();

        public IHttpClientProvider ForSideRun() => new HttpClientProvider(handler);
    }
}
