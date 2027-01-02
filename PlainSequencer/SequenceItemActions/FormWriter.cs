using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// Writes a form just as a browser would send it. Dotnet's MultipartFormDataContent differs in ways that some APIs refuse, such as quotes around the boundary, and names that aren't plain English being encoded
    /// </summary>
    public class FormWriter
    {
        // Random, as it can't be anywhere in the files
        private readonly string boundary = $"PlainSequencer-{Guid.NewGuid():N}";
        private readonly MemoryStream written = new();

        /// <param name="filename">Null if it isn't a file</param>
        /// <param name="contentType">Null to not have one</param>
        public void Add(string name, string filename, string contentType, byte[] content)
        {
            Write($"--{boundary}\r\nContent-Disposition: form-data; name=\"{Escape(name)}\"");
            if (filename is not null)
                Write($"; filename=\"{Escape(filename)}\"");
            if (contentType is not null)
                Write($"\r\nContent-Type: {contentType}");
            Write("\r\n\r\n");
            written.Write(content);
            Write("\r\n");
        }

        /// <summary>Ends the form, so nothing can be added after this</summary>
        public HttpContent ToContent()
        {
            Write($"--{boundary}--\r\n");
            var retval = new ByteArrayContent(written.ToArray());
            retval.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={boundary}");
            return retval;
        }

        private void Write(string text) => written.Write(Encoding.UTF8.GetBytes(text));

        /// <summary>These are the only characters that browsers escape</summary>
        private static string Escape(string name) => name.Replace("\"", "%22").Replace("\r", "%0D").Replace("\n", "%0A");
    }
}
