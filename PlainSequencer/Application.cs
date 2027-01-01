using Newtonsoft.Json;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceScriptLoader;
using PlainSequencer.Stuff;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer
{
    public class Application : IApplication, ISequenceSession
    {
        private readonly ICommandLineOptions commandLineOptions;
        private readonly ILoadScript scriptLoader;
        private readonly ISequenceItemActionBuilderFactory itemActionBuilderFactory;
        private readonly IHttpClientProvider httpClientProvider;
        private readonly IConsoleOutputter outputter;
        private readonly ILogSequence logSequence;
        private readonly JitBrowserStep jitBrowserStep;
        private readonly GraphDrawer graphDrawer;
        private readonly LivePage livePage;
        private SequenceScript script;

        public Application(ICommandLineOptions commandLineOptions, 
            ILoadScript scriptLoader, 
            ISequenceItemActionBuilderFactory itemActionBuilderFactory, 
            IHttpClientProvider httpClientProvider, 
            IConsoleOutputter outputter,
            ILogSequence logSequence,
            JitBrowserStep jitBrowserStep,
            GraphDrawer graphDrawer,
            LivePage livePage)
        {
            this.commandLineOptions = commandLineOptions;
            this.scriptLoader = scriptLoader;
            this.itemActionBuilderFactory = itemActionBuilderFactory;
            this.httpClientProvider = httpClientProvider;
            this.outputter = outputter;
            this.logSequence = logSequence;
            this.jitBrowserStep = jitBrowserStep;
            this.graphDrawer = graphDrawer;
            this.livePage = livePage;
        }

        private readonly SemaphoreSlim failHoleTurn = new SemaphoreSlim(1);
        private int uniqueNo = 0;
        private string commandDirectory;

        public string RunId { get; set; }
        public string WorkingDirectory { get; set; }
        public string CommandDirectory { get => commandDirectory ?? StartDirectory; set => commandDirectory = value; }
        public string StartDirectory { get; } = Directory.GetCurrentDirectory();
        public ISequenceItemActionHierarchy Top { get; set; }

        public int TakeUniqueNo() => Interlocked.Increment(ref uniqueNo);

        public int NextUniqueNo => Volatile.Read(ref uniqueNo) + 1;

        public SavedFiles SavedFiles { get; } = new SavedFiles();

        public SequenceScript Script { get; set; }

        public IHttpClientProvider HttpClientProvider => httpClientProvider;

        public async Task<bool> RunAsync(object startModel)
        {
            this.script = LoadScript();

            if (script == null)
                return false;

            // Rather than getting halfway through the script first
            var graphFiles = commandLineOptions.GraphFiles?.ToArray() ?? Array.Empty<string>();
            if ((ScriptChecker.FindProblems(script) ?? jitBrowserStep.FindProblem(script) ?? graphDrawer.FindProblem(graphFiles) ?? LiveAddress.FindProblem(commandLineOptions)) is string problem)
            {
                outputter.ErrorLine(problem);
                return false;
            }

            var htmlFile = string.IsNullOrWhiteSpace(commandLineOptions.HtmlFile) ? null : Path.GetFullPath(commandLineOptions.HtmlFile);
            graphFiles = graphFiles.Select(Path.GetFullPath).ToArray();

            // Do this first, so that a filename it can't write to is found before the script does anything
            foreach (var filename in graphFiles.Append(htmlFile).Where(filename => filename is not null))
                File.WriteAllText(filename, "");

            RunId = string.IsNullOrWhiteSpace(script.run_id) ? Guid.NewGuid().ToString("N").Substring(0, 8) : script.run_id;
            var record = logSequence.Record;
            record.Name = script.name;
            record.RunId = RunId;
            record.Started = DateTime.Now;

            if (livePage.Start(commandLineOptions, logSequence) is string liveProblem)
            {
                outputter.ErrorLine(liveProblem);
                return false;
            }

            var isSuccess = false;
            var isDrawn = true;
            string error = null;
            try
            {
                await livePage.OpenAsync(commandLineOptions, outputter);
                isSuccess = await RunScriptAsync(startModel);
            }
            catch (Exception e)
            {
                error = e.GetBaseException().Message;
                throw;
            }
            finally
            {
                logSequence.EndRun(isSuccess, error);

                var secrets = new SecretHider(commandLineOptions);
                if (htmlFile is not null)
                    File.WriteAllText(htmlFile, HtmlWriter.Write(record, secrets));

                if (graphFiles.Any())
                    isDrawn = await TryDrawGraphAsync(DotWriter.Write(record, secrets), dot => GraphPageWriter.Write(record, secrets, dot), graphFiles);

                await livePage.FinishAsync();
            }
            return isSuccess && isDrawn;
        }

        /// <summary>The script has already run by now, so this shouldn't hide how that went</summary>
        private async Task<bool> TryDrawGraphAsync(string dot, Func<string, string> writePage, string[] graphFiles)
        {
            try
            {
                await graphDrawer.WriteAsync(dot, writePage, graphFiles);
                return true;
            }
            catch (Exception e)
            {
                outputter.ErrorLine($"Couldn't draw the --graph-file: {e.GetBaseException().Message}");
                return false;
            }
        }

        private async Task<bool> RunScriptAsync(object startModel)
        {
            // Again, as the page from --live can take a while to open
            logSequence.Record.Started = DateTime.Now;

            if (commandLineOptions.IsStdInModel)
                startModel = ReadStdInModel();

            var cancellationToken = new CancellationToken();
            var firstSequenceItem = script.sequence.FirstOrDefault();
            var nextSequenceItems = script.sequence.Skip(1).ToArray();

            const int defaultClientTimeoutSeconds = 90;
            httpClientProvider.Client.Timeout = TimeSpan.FromSeconds(script.client_timeout_seconds ?? defaultClientTimeoutSeconds);

            Script = this.script;
            var directoryModel = new Dictionary<string, object>
            {
                ["now"] = $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToShortTimeString()}",
                ["run_id"] = RunId,
                ["command_args"] = commandLineOptions,
                ["args"] = SequenceItemStatic.GetArgs(commandLineOptions),
                ["start_directory"] = StartDirectory,
                ["is_windows"] = OperatingSystem.IsWindows()
            };
            WorkingDirectory = FindDirectory(script.working_directory, directoryModel, "");

            directoryModel["working_directory"] = WorkingDirectory;
            CommandDirectory = FindDirectory(script.command_directory, directoryModel, null);
            var runItem = itemActionBuilderFactory.Fetch(null, startModel, firstSequenceItem, nextSequenceItems);
            Top = runItem as ISequenceItemActionHierarchy;

            object model;
            try
            {
                model = await runItem.ActionAsync(AddToFailHoleAsync, cancellationToken);
            }
            finally
            {
                await jitBrowserStep.CloseAsync();
            }

            var isOutput = runItem.IsFail
                ? script.is_output_after_failure
                : true;

            if (isOutput)
            {
                logSequence.SequenceComplete(!runItem.IsFail, model);

                // The fail hole draws the diagrams for fails
                if (!runItem.IsFail)
                    outputter.ProgressLine(logSequence.GetSequenceDiagramNotation(script.name ?? "Success", isExpandable: !commandLineOptions.IsNoExpandable));

                if (model is not null)
                if (model is not string || (model as string).Length > 0)
                if (model is not IEnumerable<object> || (model as IEnumerable<object>).Count() > 0)
                {
                    var modelStr = JsonConvert.SerializeObject(model, Formatting.Indented);
                    if (modelStr.Length > 0)
                        outputter.WriteLine(modelStr);
                }
            }
            return !runItem.IsFail;
        }

        private string FindDirectory(string template, object scribanModel, string defaultDirectory)
        {
            var directory = Scriban.ScribanUtil.ScribanParse(template ?? "", scribanModel).Trim();
            return directory.Length == 0 ? defaultDirectory : Path.GetFullPath(directory, StartDirectory);
        }

        /// <summary>Data if stdin is json, otherwise its text. Null if there is nothing there, the same as not having a model</summary>
        private static object ReadStdInModel()
        {
            // Most programs end their output with a new line, which isn't part of the text
            var text = Console.In.ReadToEnd().TrimEnd('\r', '\n');
            return string.IsNullOrWhiteSpace(text) ? null : SequenceItemStatic.GetResponseItems(null, null, text);
        }

        private SequenceScript LoadScript()
        {
            try
            {
                return LoadScriptUnguarded();
            }
            catch (UnknownSettingsException e)
            {
                outputter.ErrorLine(e.Message);
                return null;
            }
        }

        private SequenceScript LoadScriptUnguarded()
        {
            SequenceScript script = null;

            if (commandLineOptions.IsStdIn)
                script = scriptLoader.ConvertUnknownContents(Console.In.ReadToEnd());
            else if (!string.IsNullOrWhiteSpace(commandLineOptions.YamlFile))
                script = scriptLoader.LoadYamlFile(commandLineOptions.YamlFile);
            else if (!string.IsNullOrWhiteSpace(commandLineOptions.JsonFile))
                script = scriptLoader.LoadJsonFile(commandLineOptions.JsonFile);
            else if (commandLineOptions.Direct != null)
                script = commandLineOptions.Direct;

            return script;
        }

        public async Task AddToFailHoleAsync(SequenceItemAbstract sequenceItemAbstract, IDictionary<string, object> scribanModel, CancellationToken cancellationToken)
        {
            _ = scribanModel ?? throw new ArgumentNullException(nameof(scribanModel));

            // One fail at a time, so that what each one shows stays together. Fails inside the fail hole don't come here, so it can't wait for itself
            await failHoleTurn.WaitAsync(cancellationToken);
            try
            {
                logSequence.StartFailHole(sequenceItemAbstract);
                await RunFailHoleAsync(sequenceItemAbstract, scribanModel, cancellationToken);
            }
            finally
            {
                failHoleTurn.Release();
            }
        }

        private async Task RunFailHoleAsync(SequenceItemAbstract failedStep, IDictionary<string, object> scribanModel, CancellationToken cancellationToken)
        {
            if (!(Script?.fail_hole?.is_silent_on_stderr ?? false))
                outputter.ErrorLine(Scriban.ScribanUtil.ScribanParse(Script?.fail_hole?.stderr_template ?? $"{new SequenceScript.FailHole().stderr_template}", scribanModel));

            if (!Script?.fail_hole?.is_fail_to_sequence ?? false)
                return;

            var scriptHole = Script?.fail_hole?.sequence ?? new List<SequenceItem>();
            if (scriptHole.Any())
            {
                var action = itemActionBuilderFactory.Fetch(null, scribanModel, scriptHole.First(), scriptHole.Skip(1).ToArray(), failedStep);
                var failScriptResult = await action.ActionAsync(async (ab, mod, can) => outputter.ErrorLine($"{ab.Name} - {ab.FailMessage}"), cancellationToken);

                if (failScriptResult is not null && !Script.fail_hole.is_silent_on_stderr)
                    outputter.ErrorLine(failScriptResult as string ?? JsonConvert.SerializeObject(failScriptResult, Formatting.Indented));
            }
        }
    }
}
