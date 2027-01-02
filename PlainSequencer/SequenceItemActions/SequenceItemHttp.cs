using Microsoft.AspNetCore.WebUtilities;
using PlainSequencer.Autofac;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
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
        /// <summary>For the url, query and body, so that every retry sends the same request</summary>
        private object requestModel;

        public string WorkingMethod { get; private set; }
        public string WorkingUri { get; private set; }
        public string WorkingBody { get; private set; }

        [AutofacInjected]
        public IHttpClientProvider HttpClientProvider { get; set; }

        public SequenceItemHttp(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override void Prepare() => requestModel = MakeScribanModel();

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

            var contentLength = httpResponse.Content.Headers.ContentLength ?? 0;
            TextResponse = contentLength > 0
                ? await httpResponse.Content.ReadAsStringAsync()
                : string.Empty;
            BytesResponse = await httpResponse.Content.ReadAsByteArrayAsync();

            logProgress.DataInProgress(this, $" received {BytesResponse.Length} bytes...", SequenceProgressLogLevel.Diagnostic);
            ActionResult = GetResponseItems(logProgress, this, TextResponse);

            await SaveResponseAsync(httpResponse, contentLength);
        }

        private HttpRequestMessage MakeRequest()
        {
            var http = sequenceItem.http;

            WorkingUri = ScribanUtil.ScribanParse(http.url, requestModel);
            var request = MakeRequestWithHeaders();

            WorkingMethod = http.method;

            foreach (var query in http.query ?? new())
                WorkingUri = QueryHelpers.AddQueryString(WorkingUri, query.Key, ScribanUtil.ScribanParse(query.Value, requestModel));

            if (http.body != null)
                WorkingBody = ScribanUtil.ScribanParse(http.body, requestModel);

            var contentType = http.content_type ?? request.Headers.Accept.First().MediaType;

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

        private HttpRequestMessage MakeRequestWithHeaders()
        {
            var request = new HttpRequestMessage();
            var scribanModel = MakeScribanModel();

            foreach (var header in sequenceItem.http.header ?? new())
            {
                var value = ScribanUtil.ScribanParse(header.Value, scribanModel);
                if (header.Key.Equals("accept", StringComparison.InvariantCultureIgnoreCase))
                    request.Headers.Accept.ParseAdd(value);
                else
                    request.Headers.Add(header.Key, value);
            }

            if (request.Headers.Accept.Count == 0)
                request.Headers.Add("accept", MediaTypeHeaderValue.Parse(sequenceItem.http.content_type ?? "text/plain").MediaType);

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
