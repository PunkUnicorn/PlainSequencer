using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace PlainSequencer.Graphs
{
    /// <summary>Draws with Graphviz's own dot program</summary>
    public class InstalledGraphviz : IGraphviz
    {
        private readonly string program;

        public InstalledGraphviz(string program) => this.program = program;

        /// <summary>Null if it isn't in the path</summary>
        public static InstalledGraphviz Find() => GraphDrawer.FindInPath("dot") is string program ? new InstalledGraphviz(program) : null;

        public Task<IReadOnlyDictionary<string, byte[]>> DrawAsync(string dot, IReadOnlyCollection<string> formats) => Task.Run(() => Draw(dot, formats));

        private IReadOnlyDictionary<string, byte[]> Draw(string dot, IReadOnlyCollection<string> formats)
        {
            var folder = GraphDrawer.MakeTempFolder();
            try
            {
                var images = new Dictionary<string, byte[]>();
                foreach (var format in formats)
                {
                    // Through a file, as a png isn't text
                    var filename = $"graph.{format}";
                    var startInfo = new ProcessStartInfo(program);
                    startInfo.ArgumentList.Add($"-T{format}");
                    startInfo.ArgumentList.Add("-o");
                    startInfo.ArgumentList.Add(filename);

                    var result = ProcessRunner.Execute(startInfo, dot, folder);

                    // It also has warnings in stderr, such as for a missing font, when it has drawn the image
                    var path = Path.Combine(folder, filename);
                    if (result.ExitCode != 0 || !File.Exists(path))
                        throw new InvalidOperationException($"{program} failed with exit code {result.ExitCode}\n{result.Error}".Trim());

                    images[format] = File.ReadAllBytes(path);
                }
                return images;
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
