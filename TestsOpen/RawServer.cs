using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace TestsOpen
{
    internal class RawRequest
    {
        public string Method;
        public string Target;
        public Dictionary<string, string> Headers;
        public string Body;
        public byte[] BodyBytes;
    }

    /// <summary>Reads the request itself, so that nothing tidies it up before the tests see it</summary>
    internal class RawServer : IDisposable
    {
        private readonly TcpListener listener;
        private readonly List<RawRequest> requests = new List<RawRequest>();

        public string Url { get; }
        public int FailFirst { get; set; }
        /// <summary>How to compress the reply, whatever was asked for, or null</summary>
        public string Compression { get; set; }
        public bool IsCompressionALie { get; set; }
        public bool IsCompressionCutShort { get; set; }
        /// <summary>Sent as it is, or null for the usual one</summary>
        public byte[] RawReply { get; set; }
        public RawRequest[] Requests { get { lock (requests) return requests.ToArray(); } }

        public RawServer()
        {
            // Any free port is fine here, as it's never let go of before it's used
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

            // Keeps this off xUnit's own few threads
            Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        using var client = await listener.AcceptTcpClientAsync();
                        await ReplyAsync(client.GetStream());
                    }
                    catch (ObjectDisposedException) { return; }
                    catch (SocketException) { return; }
                    catch (IOException) { }
                }
            });
        }

        private async Task ReplyAsync(Stream stream)
        {
            var head = new List<byte>();
            var next = new byte[1];
            while (!(head.Count >= 4 && head.TakeLast(4).SequenceEqual("\r\n\r\n"u8.ToArray())))
            {
                await stream.ReadExactlyAsync(next);
                head.Add(next[0]);
            }

            var lines = Encoding.Latin1.GetString(head.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            var request = new RawRequest
            {
                Method = lines[0].Split(' ')[0],
                Target = lines[0].Split(' ')[1],
                Headers = lines.Skip(1).Select(line => line.Split(": ", 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase)
            };

            var body = new byte[int.Parse(request.Headers.GetValueOrDefault("Content-Length", "0"))];
            await stream.ReadExactlyAsync(body);
            request.Body = Encoding.UTF8.GetString(body);
            request.BodyBytes = body;

            int count;
            lock (requests)
            {
                requests.Add(request);
                count = requests.Count;
            }

            var reply = request.Method == "HEAD" ? "" : "{}";
            if (RawReply is not null)
            {
                await stream.WriteAsync(RawReply);
                return;
            }

            if (Compression is not null)
            {
                const string city = "{\"city\":\"Zoë\"}";
                var compressed = IsCompressionALie ? Encoding.UTF8.GetBytes(city) : Compress(city, Compression);
                if (IsCompressionCutShort)
                    compressed = compressed[..^6];
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Encoding: {Compression}\r\nContent-Length: {compressed.Length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(compressed);
                return;
            }

            var status = count <= FailFirst ? "500 Broken" : "200 OK";
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{reply}"));
        }

        private static byte[] Compress(string text, string encoding)
        {
            var compressed = new MemoryStream();
            using (Stream compressor = encoding switch
            {
                "gzip" => new GZipStream(compressed, CompressionMode.Compress),
                "deflate" => new ZLibStream(compressed, CompressionMode.Compress),
                _ => new BrotliStream(compressed, CompressionMode.Compress)
            })
                compressor.Write(Encoding.UTF8.GetBytes(text));
            return compressed.ToArray();
        }

        public void Dispose() => listener.Stop();
    }
}
