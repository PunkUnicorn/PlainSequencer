using Microsoft.AspNetCore.WebUtilities;
using PlainSequencer.Autofac;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    public class SequenceItemHttp : SequenceItemAbstract
    {
        /// <summary>For all but the values of headers, so that every retry sends the same request</summary>
        private object requestModel;

        public string WorkingMethod { get; private set; }
        public string WorkingUri { get; private set; }
        public string WorkingBody { get; private set; }

        internal override byte[] ResultBytes => BytesResponse;

        [AutofacInjected]
        public IHttpClientProvider HttpClientProvider { get; set; }

        public SequenceItemHttp(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override void Prepare()
        {
            requestModel = MakeScribanModel();

            var method = ScribanUtil.ScribanParse(sequenceItem.http.method, requestModel).Trim();
            WorkingMethod = method.Length == 0 ? "get" : method;

            // RecipeChecker finds the others before anything runs, but not a method that comes from a template
            if (FindMethodProblem(WorkingMethod) is string problem)
                throw new InvalidOperationException($"'{Name}' {problem}");
        }

        /// <returns>What is wrong with a method, without any template left in it, or null if it's fine</returns>
        internal static string FindMethodProblem(string method)
        {
            if (method.Equals("connect", StringComparison.OrdinalIgnoreCase))
                return "has a method of connect. That asks a proxy for a connection, instead of making a request, so a step can't use it";

            try
            {
                _ = new HttpMethod(method);
                return null;
            }
            catch (FormatException)
            {
                return $"has a method of '{method}', which isn't an http method. It must be one word, such as get or post";
            }
        }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            // Every attempt needs its own request, a HttpRequestMessage can only be sent once
            var httpResponse = await HttpClientProvider.Client.SendAsync(MakeRequest(), cancelToken);
            if (!httpResponse.IsSuccessStatusCode)
            {
                var failMessage = $"Http response status code: {httpResponse.StatusCode}";
                if (IsRetryLeft)
                    throw new HttpRequestException(failMessage);

                // Doesn't throw, so that the reply is still saved
                Fail(failMessage);
            }

            FixCharset(httpResponse.Content.Headers.ContentType);
            var contentLength = httpResponse.Content.Headers.ContentLength ?? 0;
            TextResponse = contentLength > 0
                ? await httpResponse.Content.ReadAsStringAsync()
                : string.Empty;
            BytesResponse = await httpResponse.Content.ReadAsByteArrayAsync();

            logProgress.DataInProgress(this, $" received {BytesResponse.Length} bytes...", SequenceProgressLogLevel.Diagnostic);
            ActionResult = GetResponseItems(logProgress, this, TextResponse);

            await SaveResponseAsync(httpResponse, contentLength);
        }

        /// <summary>Otherwise a reply with a charset that dotnet doesn't know fails the step, such as the common mistake of utf8 instead of utf-8</summary>
        private static void FixCharset(MediaTypeHeaderValue contentType)
        {
            if (string.IsNullOrWhiteSpace(contentType?.CharSet))
                return;

            try
            {
                _ = Encoding.GetEncoding(contentType.CharSet.Trim('"'));
            }
            catch (ArgumentException)
            {
                contentType.CharSet = Encoding.UTF8.WebName;
            }
        }

        // For older charsets that some websites still use, such as windows-1252
        static SequenceItemHttp() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        private HttpRequestMessage MakeRequest()
        {
            var http = sequenceItem.http;

            WorkingUri = ScribanUtil.ScribanParse(http.url, requestModel);
            // Blank is the same as leaving it out, such as from an --args that wasn't given
            var contentTypeSetting = ScribanUtil.ScribanParse(http.content_type ?? "", requestModel).Trim();
            var request = MakeRequestWithHeaders(contentTypeSetting);

            foreach (var query in http.query ?? new())
                WorkingUri = QueryHelpers.AddQueryString(WorkingUri, ParseName(query.Key, nameof(http.query)), ScribanUtil.ScribanParse(query.Value, requestModel));

            if (http.body != null)
                WorkingBody = ScribanUtil.ScribanParse(http.body, requestModel);

            var contentType = contentTypeSetting.Length > 0 ? contentTypeSetting : request.Headers.Accept.First().MediaType;

            // Methods are case sensitive, and dotnet only puts the common ones into capitals
            request.Method = new HttpMethod(WorkingMethod.ToUpperInvariant());
            request.RequestUri = new Uri(WorkingUri);

            // Without a body, most methods shouldn't say what type it is. Some APIs refuse a DELETE that says it has JSON, but has nothing in it
            if (!string.IsNullOrEmpty(WorkingBody) || UsuallyHasBody(request.Method))
            {
                var contentHeader = MediaTypeHeaderValue.Parse(contentType);
                contentHeader.CharSet ??= Encoding.UTF8.WebName;
                request.Content = new StringContent(WorkingBody ?? "", Encoding.UTF8);
                request.Content.Headers.ContentType = contentHeader;
            }

            var attemptDescription = ActionExecuteCount == 1
                ? ""
                : $" (retry {ActionExecuteCount - 1})";

            logProgress.DataOutProgress(this, $"HTTP {WorkingMethod} {WorkingUri}{attemptDescription}...", SequenceProgressLogLevel.Brief);
            if (http.body != null)
                logProgress.DataOutProgress(this, $" using content body \n'{WorkingBody}'\n...", SequenceProgressLogLevel.Diagnostic);

            return request;
        }

        private static bool UsuallyHasBody(HttpMethod method) => method == HttpMethod.Post || method == HttpMethod.Put || method == HttpMethod.Patch;

        /// <summary>The name of a query or header. A blank one would be sent as an odd request, or give an error that doesn't say why</summary>
        private string ParseName(string template, string setting)
        {
            var name = ScribanUtil.ScribanParse(template ?? "", requestModel).Trim();
            return name.Length > 0 ? name : throw new NoRetryException($"{setting} has an entry with a blank key");
        }

        private HttpRequestMessage MakeRequestWithHeaders(string contentType)
        {
            var request = new HttpRequestMessage();
            var scribanModel = MakeScribanModel();

            foreach (var header in sequenceItem.http.header ?? new())
            {
                var name = ParseName(header.Key, nameof(Http.header));
                var value = ScribanUtil.ScribanParse(header.Value, scribanModel);
                if (name.Equals("accept", StringComparison.InvariantCultureIgnoreCase))
                    request.Headers.Accept.ParseAdd(value);
                // It would start another header, which could come from an API's data
                else if (value.AsSpan().ContainsAny('\r', '\n'))
                    throw new NoRetryException($"The header '{name}' has a new line in its value, which can't be sent");
                // Without validation, because dotnet refuses values that an API can want, such as an authorization of key:123
                else if (!request.Headers.TryAddWithoutValidation(name, value))
                    throw new NoRetryException($"'{name}' can't be one of the request's headers. {(name.Equals("content-type", StringComparison.OrdinalIgnoreCase) ? "Use the http's content_type instead" : "It isn't a valid name, or is for the content instead of the request")}");
            }

            if (request.Headers.Accept.Count == 0)
                request.Headers.Add("accept", MediaTypeHeaderValue.Parse(contentType.Length > 0 ? contentType : "text/plain").MediaType);

            return request;
        }

        private async Task SaveResponseAsync(HttpResponseMessage httpResponse, long contentLength)
        {
            var saveModel = MakeScribanModel();
            saveModel.Add("response", new
            {
                httpResponse.StatusCode,
                httpResponse.Headers,
                httpResponse.ReasonPhrase,
                httpResponse.IsSuccessStatusCode,
                httpResponse.RequestMessage,
                ContentLength = contentLength,
                Content = ActionResult
            });

            await DoInlineSavesAsync(sequenceItem.http, TextResponse, BytesResponse, saveModel);
        }
    }
}
