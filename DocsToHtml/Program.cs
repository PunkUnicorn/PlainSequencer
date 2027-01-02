using System;
using System.IO;

namespace DocsToHtml
{
    /// <summary>Makes the web page of the guides. Give it a filename to write somewhere other than docs/PlainSequencer.html</summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var folder = FindProjectFolder();
            if (folder is null)
            {
                Console.Error.WriteLine("Couldn't find PlainSequencer.sln. Run this from inside the project's folder");
                return 1;
            }

            var filename = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(folder, "docs", "PlainSequencer.html"));
            Directory.CreateDirectory(Path.GetDirectoryName(filename));
            File.WriteAllText(filename, DocsPage.Make(folder));
            Console.WriteLine($"Written to {filename}");
            return 0;
        }

        private static string FindProjectFolder()
        {
            var folder = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "PlainSequencer.sln")))
                folder = folder.Parent;
            return folder?.FullName;
        }
    }
}
