using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace PlainSequencer.Graphs
{
    /// <summary>
    /// Writes the --graph-file files, where a filename's ending is its format. Images need Graphviz, or a browser to run the copy of it that is in here. A web page has its own copy, so writing one needs neither
    /// </summary>
    public class GraphDrawer
    {
        private static readonly string[] textFormats = { "dot", "gv" };
        private const string pageFormat = "html";
        private static readonly string[] imageFormats = { "svg", "png" };

        private readonly Lazy<IGraphviz> graphviz;

        /// <param name="find">Finds what to draw images with, or returns null if there is nothing. Only used if there are images to draw</param>
        public GraphDrawer(Func<IGraphviz> find = null)
            => graphviz = new Lazy<IGraphviz>(find ?? (() => InstalledGraphviz.Find() ?? (IGraphviz)BrowserGraphviz.Find()));

        /// <summary>What would stop these files from being written, or null</summary>
        public string FindProblem(IEnumerable<string> filenames)
        {
            var unknown = filenames.Where(filename => !textFormats.Concat(imageFormats).Append(pageFormat).Contains(Format(filename))).ToArray();
            if (unknown.Any())
                return $"--graph-file can't write {string.Join(", ", unknown)}. The end of the filename is its format, which can be .dot, .gv, .html, .svg or .png";

            var images = filenames.Where(IsImage).ToArray();
            return images.Any() && graphviz.Value is null
                ? $"--graph-file can't draw {string.Join(", ", images)}, because it needs Graphviz, Edge or Chrome. Install one of them, or use a filename ending in .html or .dot"
                : null;
        }

        /// <summary>The text files are written first, so that they are there even if the images can't be drawn</summary>
        /// <param name="writePage">Makes the web page from the notation. Only used if one is wanted, as it is big</param>
        public async Task WriteAsync(string dot, Func<string, string> writePage, IReadOnlyCollection<string> filenames)
        {
            foreach (var filename in filenames.Where(filename => !IsImage(filename)))
                File.WriteAllText(filename, IsPage(filename) ? writePage(dot) : dot);

            var images = filenames.Where(IsImage).ToArray();
            if (!images.Any())
                return;

            try
            {
                var drawn = await graphviz.Value.DrawAsync(dot, images.Select(Format).Distinct().ToArray());
                foreach (var image in images)
                    File.WriteAllBytes(image, drawn[Format(image)]);
            }
            catch
            {
                // Rather than leaving files that look like images, but are empty
                foreach (var image in images)
                    File.Delete(image);
                throw;
            }
        }

        /// <summary>The first of these programs that is in the path, or null</summary>
        internal static string FindInPath(params string[] names)
        {
            var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var ending = OperatingSystem.IsWindows() ? ".exe" : "";

            return names.SelectMany(name => folders.Select(folder => Path.Combine(folder.Trim('"'), name + ending))).FirstOrDefault(File.Exists);
        }

        /// <summary>A new folder for one drawing</summary>
        internal static string MakeTempFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-graph-{Guid.NewGuid():N}");
            Directory.CreateDirectory(folder);
            return folder;
        }

        /// <summary>Whether it is the interactive web page, which shows the most about each step</summary>
        internal static bool IsPage(string filename) => Format(filename) == pageFormat;

        /// <summary>Whether it is DOT notation</summary>
        internal static bool IsNotation(string filename) => textFormats.Contains(Format(filename));

        private static bool IsImage(string filename) => imageFormats.Contains(Format(filename));

        private static string Format(string filename) => Path.GetExtension(filename).TrimStart('.').ToLowerInvariant();
    }
}
