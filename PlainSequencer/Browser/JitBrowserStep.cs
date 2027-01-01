using PlainSequencer.Script;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;

namespace PlainSequencer.Browser
{
    /// <summary>
    /// Loads the browser step's other half just in time, the first time that it's needed. It is optional because it is over 100 MB, nearly all of it Playwright's.
    /// It also keeps what browser steps share during a run, which is the browser and any sessions
    /// </summary>
    public class JitBrowserStep
    {
        private const string FolderName = "jit_browser_step";
        private const string ProjectName = "PlainSequencer.JitBrowserStep";

        private readonly string folder;
        private readonly object browserLock = new object();
        private IBrowser browser;

        /// <param name="folder">Only for tests. It is always next to PlainSequencer, and a script can't change it, as it has code to run</param>
        public JitBrowserStep(string folder = null) => this.folder = folder ?? Path.Combine(AppContext.BaseDirectory, FolderName);

        /// <summary>From each step's save_session, by name. They are only ever kept in memory, and aren't in what templates can see</summary>
        public ConcurrentDictionary<string, string> Sessions { get; } = new ConcurrentDictionary<string, string>();

        private string AssemblyFile => Path.Combine(folder, $"{ProjectName}.dll");

        /// <returns>Why this script's browser steps can't run, or null if they can, or if it has none</returns>
        public string FindProblem(SequenceScript script)
        {
            var step = (script.sequence ?? new())
                .Concat(script.fail_hole?.sequence ?? new())
                .FirstOrDefault(item => item?.browser is not null);

            return step is null || File.Exists(AssemblyFile)
                ? null
                : $"'{step.name}' is a browser step, which needs an optional part of PlainSequencer that isn't here:\n{folder}\nTo make it, run: dotnet build {ProjectName}";
        }

        public IBrowser Get()
        {
            lock (browserLock)
                return browser ??= Load();
        }

        /// <summary>Closes the browser, if there is one</summary>
        public async Task CloseAsync()
        {
            if (browser is not null)
                await browser.DisposeAsync();
            browser = null;
        }

        private IBrowser Load()
        {
            try
            {
                var assembly = new LoadContext(AssemblyFile).LoadFromAssemblyPath(AssemblyFile);
                var browserClass = assembly.GetExportedTypes().Single(type => typeof(IBrowser).IsAssignableFrom(type));
                return (IBrowser)Activator.CreateInstance(browserClass);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Couldn't load the browser step from {folder}\nIf it was built with another version of PlainSequencer, run: dotnet build {ProjectName}\n{e.GetBaseException().Message}", e);
            }
        }

        /// <summary>Finds what it needs in its own folder, except for PlainSequencer, which has to be the one that is running</summary>
        private class LoadContext : AssemblyLoadContext
        {
            private readonly AssemblyDependencyResolver resolver;

            public LoadContext(string assemblyFile) : base(FolderName) => resolver = new AssemblyDependencyResolver(assemblyFile);

            protected override Assembly Load(AssemblyName name)
            {
                if (name.Name == typeof(IBrowser).Assembly.GetName().Name)
                    return null;

                var filename = resolver.ResolveAssemblyToPath(name);
                return filename is null ? null : LoadFromAssemblyPath(filename);
            }
        }
    }
}
