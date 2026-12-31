using Newtonsoft.Json;
using PlainSequencer.Browser;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceScriptLoader;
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
        private SequenceScript script;

        public Application(ICommandLineOptions commandLineOptions, 
            ILoadScript scriptLoader, 
            ISequenceItemActionBuilderFactory itemActionBuilderFactory, 
            IHttpClientProvider httpClientProvider, 
            IConsoleOutputter outputter,
            ILogSequence logSequence,
            JitBrowserStep jitBrowserStep)
        {
            this.commandLineOptions = commandLineOptions;
            this.scriptLoader = scriptLoader;
            this.itemActionBuilderFactory = itemActionBuilderFactory;
            this.httpClientProvider = httpClientProvider;
            this.outputter = outputter;
            this.logSequence = logSequence;
            this.jitBrowserStep = jitBrowserStep;
        }

        private int uniqueNo = 0;
        private string commandDirectory;

        public string RunId { get; set; }
        public string WorkingDirectory { get; set; }
        public string CommandDirectory { get => commandDirectory ?? StartDirectory; set => commandDirectory = value; }
        public string StartDirectory { get; } = Directory.GetCurrentDirectory();
        public ISequenceItemActionHierarchy Top { get; set; }

        public int UniqueNo => ++uniqueNo;

        public int NextUniqueNo => uniqueNo + 1;

        public SequenceScript Script { get; set; }

        public IHttpClientProvider HttpClientProvider => httpClientProvider;

        public async Task<bool> RunAsync(object startModel)
        {
            this.script = LoadScript();

            if (script == null)
                return false;

            // Rather than getting halfway through the script first
            if ((ScriptChecker.FindProblems(script) ?? jitBrowserStep.FindProblem(script)) is string problem)
            {
                outputter.ErrorLine(problem);
                return false;
            }

            var drawings = new (string Filename, Func<RunRecord, SecretHider, string> Write)[]
                {
                    (commandLineOptions.HtmlFile, HtmlWriter.Write),
                    (commandLineOptions.DotFile, DotWriter.Write)
                }
                .Where(drawing => !string.IsNullOrWhiteSpace(drawing.Filename))
                .Select(drawing => (Filename: Path.GetFullPath(drawing.Filename), drawing.Write))
                .ToArray();

            if (!drawings.Any())
                return await RunScriptAsync(startModel);

            // Do this first, so that a filename it can't write to is found before the script does anything
            foreach (var drawing in drawings)
                File.WriteAllText(drawing.Filename, "");

            var record = logSequence.Record;
            try
            {
                return record.IsSuccess = await RunScriptAsync(startModel);
            }
            catch (Exception e)
            {
                record.Error = e.GetBaseException().Message;
                throw;
            }
            finally
            {
                record.Finished = DateTime.Now;
                foreach (var drawing in drawings)
                    File.WriteAllText(drawing.Filename, drawing.Write(record, new SecretHider(commandLineOptions)));
            }
        }

        private async Task<bool> RunScriptAsync(object startModel)
        {
            logSequence.Record.Name = script.name;
            logSequence.Record.Started = DateTime.Now;

            if (commandLineOptions.IsStdInModel)
                startModel = ReadStdInModel();

            var cancellationToken = new CancellationToken();
            var firstSequenceItem = script.sequence.FirstOrDefault();
            var nextSequenceItems = script.sequence.Skip(1).ToArray();

            const int defaultClientTimeoutSeconds = 90;
            httpClientProvider.Client.Timeout = TimeSpan.FromSeconds(script.client_timeout_seconds ?? defaultClientTimeoutSeconds);

            Script = this.script;
            RunId = string.IsNullOrWhiteSpace(script.run_id) ? Guid.NewGuid().ToString("N").Substring(0, 8) : script.run_id;
            logSequence.Record.RunId = RunId;
            var directoryModel = new Dictionary<string, object>
            {
                ["now"] = $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToShortTimeString()}",
                ["run_id"] = RunId,
                ["command_args"] = commandLineOptions,
                ["args"] = SequenceItemStatic.GetArgs(commandLineOptions),
                ["start_directory"] = StartDirectory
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

            if (!(Script?.fail_hole?.is_silent_on_stderr ?? false))
                outputter.ErrorLine(Scriban.ScribanUtil.ScribanParse(Script?.fail_hole?.stderr_template ?? $"{new SequenceScript.FailHole().stderr_template}", scribanModel));

            if (!Script?.fail_hole?.is_fail_to_sequence ?? false)
                return;

            var scriptHole = Script?.fail_hole?.sequence ?? new List<SequenceItem>();
            if (scriptHole.Any())
            {
                var action = itemActionBuilderFactory.Fetch(null, scribanModel, scriptHole.First(), scriptHole.Skip(1).ToArray());
                var failScriptResult = await action.ActionAsync(async (ab, mod, can) => outputter.ErrorLine($"{ab.Name} - {ab.FailMessage}"), cancellationToken);

                if (failScriptResult is not null && !Script.fail_hole.is_silent_on_stderr)
                    outputter.ErrorLine(failScriptResult as string ?? JsonConvert.SerializeObject(failScriptResult, Formatting.Indented));
            }
        }
    }
}
