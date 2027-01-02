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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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

        /// <summary>Null for any that is a success</summary>
        private ExpectedStatus expectedStatus;

        /// <summary>What templates have as response. Null until there is a reply</summary>
        private HttpReply response;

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

            expectedStatus = ExpectedStatus.Parse((sequenceItem.http.expect_status ?? new()).SelectMany(ParseExpectStatus));
        }

        /// <summary>One expression can give a list</summary>
        private IEnumerable<string> ParseExpectStatus(string template)
        {
            var answer = ScribanUtil.ScribanEvaluate(template ?? "", requestModel);
            return (answer as IEnumerable<object> ?? new[] { answer }).Select(status => Convert.ToString(status, CultureInfo.InvariantCulture));
        }

        /// <summary>Also adds response, for the same templates as this_model</summary>
        protected override Dictionary<string, object> WithThisModel(IDictionary<string, object> scribanModel)
        {
            var retval = base.WithThisModel(scribanModel);
            if (response is not null)
                retval["response"] = response;
            return retval;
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
            // Otherwise an attempt with no reply would look as if it had the last one's
            response = null;

            // Every attempt needs its own request, a HttpRequestMessage can only be sent once
            var httpResponse = await SendAsync(await MakeRequestAsync(cancelToken), cancelToken);
            if (FindStatusProblem(httpResponse) is string failMessage)
            {
                if (IsRetryLeft)
                    throw new HttpRequestException(failMessage);

                // Doesn't throw, so that the reply is still saved
                Fail(failMessage);
            }
            // Otherwise a 404 that is a success could look like a mistake in the pictures
            else if (expectedStatus is not null)
                logProgress.DataInProgress(this, $"The status was {Describe(httpResponse)}, as expected", SequenceProgressLogLevel.Brief);

            FixCharset(httpResponse.Content.Headers.ContentType);
            var contentLength = httpResponse.Content.Headers.ContentLength ?? 0;
            TextResponse = contentLength > 0
                ? await httpResponse.Content.ReadAsStringAsync()
                : string.Empty;
            BytesResponse = await httpResponse.Content.ReadAsByteArrayAsync();

            logProgress.DataInProgress(this, $" received {BytesResponse.Length} bytes...", SequenceProgressLogLevel.Diagnostic);
            ActionResult = GetResponseItems(logProgress, this, TextResponse);

            response = MakeResponse(httpResponse, contentLength);
            await DoInlineSavesAsync(sequenceItem.http, TextResponse, BytesResponse, MakeScribanModel());
        }

        /// <summary>Dotnet often only says that there was an error while sending the request, and has the reason inside that</summary>
        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancelToken)
        {
            try
            {
                return await HttpClientProvider.Client.SendAsync(request, cancelToken);
            }
            catch (HttpRequestException e) when (e.InnerException is not null && !e.Message.Contains(e.InnerException.Message))
            {
                throw new HttpRequestException($"{e.Message} {e.InnerException.Message}", e);
            }
        }

        /// <returns>Why the reply's status fails the step, or null if it doesn't</returns>
        private string FindStatusProblem(HttpResponseMessage httpResponse)
        {
            if (expectedStatus is null)
                return httpResponse.IsSuccessStatusCode ? null : $"Http response status code: {httpResponse.StatusCode}";

            return expectedStatus.Has((int)httpResponse.StatusCode) ? null : $"Expected a status of {expectedStatus}, but it was {Describe(httpResponse)}";
        }

        /// <summary>Such as 404 NotFound, or only the number if dotnet has no name for it</summary>
        private static string Describe(HttpResponseMessage httpResponse)
            => Enum.IsDefined(httpResponse.StatusCode) ? $"{(int)httpResponse.StatusCode} {httpResponse.StatusCode}" : $"{(int)httpResponse.StatusCode}";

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

        private async Task<HttpRequestMessage> MakeRequestAsync(CancellationToken cancelToken)
        {
            var http = sequenceItem.http;

            WorkingUri = ScribanUtil.ScribanParse(http.url, requestModel);
            // Blank is the same as leaving it out, such as from an --args that wasn't given
            var contentTypeSetting = ScribanUtil.ScribanParse(http.content_type ?? "", requestModel).Trim();
            var request = MakeRequestWithHeaders(contentTypeSetting);

            foreach (var query in http.query ?? new())
                WorkingUri = QueryHelpers.AddQueryString(WorkingUri, ParseName(query.Key, nameof(http.query)), ScribanUtil.ScribanParse(query.Value, requestModel));

            var upload = await MakeUploadAsync(contentTypeSetting, cancelToken);
            if (upload is null && http.body != null)
                WorkingBody = ScribanUtil.ScribanParse(http.body, requestModel);

            var contentType = contentTypeSetting.Length > 0 ? contentTypeSetting : request.Headers.Accept.First().MediaType;

            // Methods are case sensitive, and dotnet only puts the common ones into capitals
            request.Method = new HttpMethod(WorkingMethod.ToUpperInvariant());
            request.RequestUri = new Uri(WorkingUri);

            // Without a body, most methods shouldn't say what type it is. Some APIs refuse a DELETE that says it has JSON, but has nothing in it
            if (upload is not null)
                request.Content = upload;
            else if (!string.IsNullOrEmpty(WorkingBody) || UsuallyHasBody(request.Method))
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
            foreach (var note in uploadNotes)
                logProgress.DataOutProgress(this, note, SequenceProgressLogLevel.Brief);
            if (WorkingBody != null)
                logProgress.DataOutProgress(this, $" using content body \n'{WorkingBody}'\n...", SequenceProgressLogLevel.Diagnostic);

            return request;
        }

        /// <summary>What an attempt sends from files, and how big they are</summary>
        private readonly List<string> uploadNotes = new();

        /// <returns>The body_file or form, or null if there isn't one</returns>
        private async Task<HttpContent> MakeUploadAsync(string contentTypeSetting, CancellationToken cancelToken)
        {
            uploadNotes.Clear();
            var http = sequenceItem.http;

            if (HasBodyFile(http))
            {
                var (filename, bytes) = await ReadUploadAsync(http.body_file, nameof(http.body_file), cancelToken);
                var type = contentTypeSetting.Length > 0 ? contentTypeSetting : FileTypes.Of(filename);
                uploadNotes.Add($" sending {bytes.Length} bytes from '{filename}' as {type}...");

                var content = new ByteArrayContent(bytes);
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
                return content;
            }

            if (!HasForm(http))
                return null;

            var form = new FormWriter();
            foreach (var entry in http.form)
            {
                var key = ParseName(entry.key, nameof(http.form));
                var type = ScribanUtil.ScribanParse(entry.content_type ?? "", requestModel).Trim();
                // It would start another header, which could come from an API's data
                if (type.AsSpan().ContainsAny('\r', '\n'))
                    throw new NoRetryException($"The form's '{key}' has a new line in its content_type, which can't be sent");

                if (string.IsNullOrWhiteSpace(entry.file))
                {
                    form.Add(key, filename: null, type.Length > 0 ? type : null, Encoding.UTF8.GetBytes(ScribanUtil.ScribanParse(entry.value, requestModel)));
                    continue;
                }

                var (filename, bytes) = await ReadUploadAsync(entry.file, $"form's '{key}'", cancelToken);
                var sentAs = ScribanUtil.ScribanParse(entry.filename ?? "", requestModel).Trim();
                if (type.Length == 0)
                    type = FileTypes.Of(filename);
                uploadNotes.Add($" sending {bytes.Length} bytes from '{filename}' as {type}, in the form's '{key}'...");
                form.Add(key, sentAs.Length > 0 ? sentAs : Path.GetFileName(filename), type, bytes);
            }
            return form.ToContent();
        }

        /// <summary>It's read for each attempt, as it could still be on its way. All at once, so that it isn't left open</summary>
        private async Task<(string Filename, byte[] Bytes)> ReadUploadAsync(string template, string setting, CancellationToken cancelToken)
        {
            var filename = ScribanUtil.ScribanParse(template, requestModel).Trim();
            if (filename.Length == 0)
                throw new NoRetryException($"The {setting} gave a blank filename, so there is nothing to send");

            return (filename, await File.ReadAllBytesAsync(InWorkingDirectory(filename), cancelToken));
        }

        internal static bool HasBodyFile(Http http) => !string.IsNullOrWhiteSpace(http.body_file);

        internal static bool HasForm(Http http) => http.form is { Count: > 0 };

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

            if (request.Headers.Accept.Count == 0 && (HasBodyFile(sequenceItem.http) || HasForm(sequenceItem.http)))
                // The reply to a picture is hardly ever a picture
                request.Headers.Add("accept", "*/*");
            else if (request.Headers.Accept.Count == 0)
                request.Headers.Add("accept", MediaTypeHeaderValue.Parse(contentType.Length > 0 ? contentType : "text/plain").MediaType);

            return request;
        }

        private HttpReply MakeResponse(HttpResponseMessage httpResponse, long contentLength) => new()
        {
            Status = (int)httpResponse.StatusCode,
            StatusCode = httpResponse.StatusCode,
            Headers = MakeHeaders(httpResponse),
            ReasonPhrase = httpResponse.ReasonPhrase,
            IsSuccessStatusCode = httpResponse.IsSuccessStatusCode,
            RequestMessage = httpResponse.RequestMessage,
            ContentLength = contentLength,
            Content = ActionResult
        };

        /// <summary>In lower case, as servers differ, and a copy of it in a variable wouldn't ignore the case</summary>
        private static Dictionary<string, object> MakeHeaders(HttpResponseMessage httpResponse)
        {
            var headers = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in httpResponse.Headers.Concat(httpResponse.Content.Headers))
                headers[header.Key.ToLowerInvariant()] = string.Join(", ", header.Value.Select(FixEncoding));
            return headers;
        }

        private static readonly Encoding strictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);

        /// <summary>Dotnet reads each byte of a header as a letter, so an ë in utf-8 would be two of them. It's left alone if it isn't utf-8</summary>
        private static string FixEncoding(string value)
        {
            if (value.All(char.IsAscii) || value.Any(letter => letter > 255))
                return value;

            try
            {
                return strictUtf8.GetString(Encoding.Latin1.GetBytes(value));
            }
            catch (DecoderFallbackException)
            {
                return value;
            }
        }
    }
}
