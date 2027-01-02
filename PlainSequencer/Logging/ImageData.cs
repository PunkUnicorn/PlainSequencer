using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlainSequencer.Logging
{
    /// <summary>An image that a step got or made, for the web pages to show. It's recognised by its bytes, as a filename or content type can be wrong</summary>
    /// <param name="Format">Such as png. Its media type is image/ then this</param>
    /// <param name="Bytes">Null if it's too big to show</param>
    /// <param name="Length">How many bytes it is, even if they weren't kept</param>
    public record ImageData(string Format, byte[] Bytes, long Length)
    {
        /// <summary>An image is in the page itself, and a third bigger there, so a few that are larger than this would make it too slow to open</summary>
        internal const int MostBytes = 5_000_000;

        private const string Svg = "svg+xml";
        private const int MostCharactersBeforeSvg = 4000;

        /// <summary>It's text, so unlike the others it can have secrets in it that can be found</summary>
        public bool IsSvg => Format == Svg;

        /// <summary>The start of an svg, which can have a declaration, comments and a doctype before its first tag</summary>
        private static readonly Regex svgStart = new Regex(@"^\uFEFF?\s*(<\?xml[^>]*>\s*)?((<!--.*?-->|<!DOCTYPE\s[^>\[]*(\[[^\]]*\]\s*)?>)\s*)*<svg[\s>]", RegexOptions.Singleline | RegexOptions.NonBacktracking);

        /// <returns>Null if they aren't an image that browsers can show</returns>
        public static ImageData Find(byte[] bytes)
        {
            if (bytes is null)
                return null;

            var format = FindFormat(bytes);
            if (format is not null)
                return Make(format, bytes);

            return IsSvgText(Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, MostCharactersBeforeSvg))) ? Make(Svg, bytes) : null;
        }

        /// <returns>Null if it isn't an svg, which is the only kind of image that is text</returns>
        public static ImageData Find(string text) => text is not null && IsSvgText(text) ? Make(Svg, Encoding.UTF8.GetBytes(text)) : null;

        /// <returns>Null if the file isn't an image that browsers can show</returns>
        public static ImageData Load(string filename)
        {
            // It could still be open in the program that made it
            using var file = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // The start of a big one is enough to say what it is
            var length = file.Length;
            var bytes = new byte[length > MostBytes ? MostCharactersBeforeSvg : length];
            file.ReadExactly(bytes);

            var found = Find(bytes);
            return found is null || length <= MostBytes ? found : found with { Bytes = null, Length = length };
        }

        private static ImageData Make(string format, byte[] bytes) => new ImageData(format, bytes.Length > MostBytes ? null : bytes, bytes.Length);

        private static bool IsSvgText(string text) => svgStart.IsMatch(text.Length > MostCharactersBeforeSvg ? text[..MostCharactersBeforeSvg] : text);

        private static string FindFormat(byte[] bytes)
        {
            bool Has(int start, string expected) => bytes.Length >= start + expected.Length && expected.Select((character, index) => bytes[start + index] == character).All(isSame => isSame);

            if (Has(0, "\u0089PNG\r\n\u001a\n"))
                return "png";
            if (Has(0, "\u00ff\u00d8\u00ff"))
                return "jpeg";
            if (Has(0, "GIF87a") || Has(0, "GIF89a"))
                return "gif";
            if (Has(0, "RIFF") && Has(8, "WEBP"))
                return "webp";
            if (Has(4, "ftypavif") || Has(4, "ftypavis"))
                return "avif";
            // Text can start with BM too, but not have these zeros, which are in every bmp
            if (Has(0, "BM") && Has(6, "\0\0\0\0"))
                return "bmp";

            return null;
        }
    }
}
