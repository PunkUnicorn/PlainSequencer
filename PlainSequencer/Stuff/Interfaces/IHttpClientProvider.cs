using System.Net;
using System.Net.Http;

namespace PlainSequencer.Stuff.Interfaces
{
    public interface IHttpClientProvider
    {
        HttpClient Client { get; }
        CookieContainer CookieContainer { get; }

        /// <summary>One with its own timeout, as that can't change once a client has been used. It shares the cookies, so that a recipe can be used for signing in</summary>
        IHttpClientProvider ForSideRun() => this;
    }
}