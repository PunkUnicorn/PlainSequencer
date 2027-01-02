using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Stuff
{
    /// <summary>
    /// Expands compressed replies, as some APIs send them whether or not they're asked to, and they can't be read as text until then.
    /// Dotnet can do this itself, but it then adds to the request's accept-encoding, and a request should only have what the recipe says
    /// </summary>
    public class ExpandingHandler : DelegatingHandler
    {
        // Otherwise one that is cut short gives what there is of it, without an error. It's read once, before anything is expanded
        static ExpandingHandler() => AppContext.SetSwitch("System.IO.Compression.UseStrictValidation", true);

        // Otherwise a header's value can only have plain English letters, and the step fails
        public ExpandingHandler() : base(new SocketsHttpHandler { RequestHeaderEncodingSelector = (_, _) => Encoding.UTF8 }) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            var encodings = response.Content.Headers.ContentEncoding.ToArray();
            if (encodings.Length == 0)
                return response;

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            // Such as the reply to a head
            if (bytes.Length == 0)
                return response;

            // They're in the order that they were done in
            foreach (var encoding in encodings.Reverse())
            {
                if (await ExpandAsync(bytes, encoding, cancellationToken) is not byte[] expanded)
                    return response;
                bytes = expanded;
            }

            // Everything about the compressed content is out of date, apart from what type it is
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = response.Content.Headers.ContentType;
            response.Content = content;
            return response;
        }

        /// <returns>Null if it isn't a kind of compression that dotnet has</returns>
        private static async Task<byte[]> ExpandAsync(byte[] bytes, string encoding, CancellationToken cancellationToken)
        {
            var source = new MemoryStream(bytes);
            using Stream expander = encoding.ToLowerInvariant() switch
            {
                "gzip" or "x-gzip" => new GZipStream(source, CompressionMode.Decompress),
                // It's meant to have a zlib header, whose first byte has 8 in its lower half, but some servers leave that out
                "deflate" when (bytes[0] & 0xf) == 8 => new ZLibStream(source, CompressionMode.Decompress),
                "deflate" => new DeflateStream(source, CompressionMode.Decompress),
                "br" => new BrotliStream(source, CompressionMode.Decompress),
                _ => null
            };
            if (expander is null)
                return null;

            try
            {
                var expanded = new MemoryStream();
                await expander.CopyToAsync(expanded, cancellationToken);
                return expanded.ToArray();
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
            {
                throw new HttpRequestException($"The reply says that it's compressed with {encoding}, but it can't be expanded: {e.Message}", e);
            }
        }
    }
}
