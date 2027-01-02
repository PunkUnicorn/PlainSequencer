using System;
using System.Collections.Generic;
using System.IO;

namespace PlainSequencer.Stuff
{
    /// <summary>What type an uploaded file says it is, when the recipe doesn't say. It goes by the name, as browsers do, as dotnet has no list of its own without ASP.NET</summary>
    public static class FileTypes
    {
        private const string Unknown = "application/octet-stream";

        private static readonly Dictionary<string, string> byExtension = new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".bmp"] = "image/bmp",
            [".svg"] = "image/svg+xml",
            [".pdf"] = "application/pdf",
            [".zip"] = "application/zip",
            [".json"] = "application/json",
            [".xml"] = "text/xml",
            [".csv"] = "text/csv",
            [".txt"] = "text/plain",
            [".html"] = "text/html",
            [".mp3"] = "audio/mpeg",
            [".wav"] = "audio/wav",
            [".mp4"] = "video/mp4",
            [".webm"] = "video/webm",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        };

        public static string Of(string filename) => byExtension.GetValueOrDefault(Path.GetExtension(filename), Unknown);
    }
}
