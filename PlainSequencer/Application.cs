using Newtonsoft.Json;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceRecipeLoader;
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
        private readonly ILoadRecipe recipeLoader;
        private readonly ISequenceItemActionBuilderFactory itemActionBuilderFactory;
        private readonly IHttpClientProvider httpClientProvider;
        private readonly IConsoleOutputter outputter;
        private readonly ILogSequence logSequence;
        private readonly JitBrowserStep jitBrowserStep;
        private readonly GraphDrawer graphDrawer;
        private readonly LivePage livePage;
        private SequenceRecipe recipe;

        public Application(ICommandLineOptions commandLineOptions, 
            ILoadRecipe recipeLoader, 
            ISequenceItemActionBuilderFactory itemActionBuilderFactory, 
            IHttpClientProvider httpClientProvider, 
            IConsoleOutputter outputter,
            ILogSequence logSequence,
            JitBrowserStep jitBrowserStep,
            GraphDrawer graphDrawer,
            LivePage livePage)
        {
            this.commandLineOptions = commandLineOptions;
            this.recipeLoader = recipeLoader;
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

        public SavedFiles SavedFiles { get; } = new SavedFiles();

        public SequenceRecipe Recipe { get; set; }

        public IHttpClientProvider HttpClientProvider => httpClientProvider;

        public async Task<bool> RunAsync(object startModel)
        {
            this.recipe = LoadRecipe();

            if (recipe == null)
                return false;

            // Rather than getting halfway through the recipe first
            var graphFiles = commandLineOptions.GraphFiles?.ToArray() ?? Array.Empty<string>();
            if ((RecipeChecker.FindProblems(recipe) ?? jitBrowserStep.FindProblem(recipe) ?? graphDrawer.FindProblem(graphFiles) ?? LiveAddress.FindProblem(commandLineOptions)) is string problem)
            {
                outputter.ErrorLine(problem);
                return false;
            }

            if (!TryFindRunIdAndName(out var recipeName))
                return false;

            var htmlFile = string.IsNullOrWhiteSpace(commandLineOptions.HtmlFile) ? null : Path.GetFullPath(commandLineOptions.HtmlFile);
            graphFiles = graphFiles.Select(Path.GetFullPath).ToArray();

            // Do this first, so that a filename it can't write to is found before the recipe does anything
            foreach (var filename in graphFiles.Append(htmlFile).Where(filename => filename is not null))
                File.WriteAllText(filename, "");

            var record = logSequence.Record;
            record.Name = recipeName;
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
                isSuccess = await RunRecipeAsync(startModel);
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

        /// <summary>The recipe has already run by now, so this shouldn't hide how that went</summary>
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

        private async Task<bool> RunRecipeAsync(object startModel)
        {
            // Again, as the page from --live can take a while to open
            logSequence.Record.Started = DateTime.Now;

            if (commandLineOptions.IsStdInModel)
                startModel = ReadStdInModel();

            var cancellationToken = new CancellationToken();
            var firstSequenceItem = recipe.sequence.FirstOrDefault();
            var nextSequenceItems = recipe.sequence.Skip(1).ToArray();

            const int defaultClientTimeoutSeconds = 90;
            httpClientProvider.Client.Timeout = TimeSpan.FromSeconds(recipe.client_timeout_seconds ?? defaultClientTimeoutSeconds);

            Recipe = this.recipe;
            var directoryModel = MakeRecipeModel();
            directoryModel["run_id"] = RunId;
            WorkingDirectory = FindDirectory(recipe.working_directory, directoryModel, "");

            directoryModel["working_directory"] = WorkingDirectory;
            CommandDirectory = FindDirectory(recipe.command_directory, directoryModel, null);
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
                ? recipe.is_output_after_failure
                : true;

            if (isOutput)
            {
                logSequence.SequenceComplete(!runItem.IsFail, model);

                // The fail hole draws the diagrams for fails
                if (!runItem.IsFail)
                    outputter.ProgressLine(logSequence.GetSequenceDiagramNotation(logSequence.Record.Name ?? "Success", isExpandable: !commandLineOptions.IsNoExpandable));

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

        /// <summary>What templates at the top of the recipe can see, as no step has started yet</summary>
        private Dictionary<string, object> MakeRecipeModel() => new Dictionary<string, object>
        {
            ["now"] = $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToShortTimeString()}",
            ["command_args"] = commandLineOptions,
            ["args"] = SequenceItemStatic.GetArgs(commandLineOptions),
            ["start_directory"] = StartDirectory,
            ["is_windows"] = OperatingSystem.IsWindows()
        };

        /// <summary>A blank one is the same as leaving it out, such as from an --args that wasn't given</summary>
        /// <param name="name">Null if the recipe has none</param>
        /// <returns>False if either template is broken</returns>
        private bool TryFindRunIdAndName(out string name)
        {
            name = null;
            var recipeModel = MakeRecipeModel();
            if (!TryFillIn(nameof(recipe.run_id), recipe.run_id, recipeModel, out var runId))
                return false;

            RunId = runId ?? Guid.NewGuid().ToString("N").Substring(0, 8);
            recipeModel["run_id"] = RunId;
            return TryFillIn(nameof(recipe.name), recipe.name, recipeModel, out name);
        }

        /// <param name="value">Null if it's blank</param>
        private bool TryFillIn(string setting, string template, object recipeModel, out string value)
        {
            value = null;
            try
            {
                var filledIn = Scriban.ScribanUtil.ScribanParse(template ?? "", recipeModel).Trim();
                value = filledIn.Length == 0 ? null : filledIn;
                return true;
            }
            catch (InvalidOperationException e)
            {
                outputter.ErrorLine($"Couldn't fill in the recipe's {setting}. {e.Message}");
                return false;
            }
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

        private SequenceRecipe LoadRecipe()
        {
            try
            {
                return LoadRecipeUnguarded();
            }
            catch (UnknownSettingsException e)
            {
                outputter.ErrorLine(e.Message);
                return null;
            }
        }

        private SequenceRecipe LoadRecipeUnguarded()
        {
            SequenceRecipe recipe = null;

            if (commandLineOptions.IsStdIn)
                recipe = recipeLoader.ConvertUnknownContents(Console.In.ReadToEnd());
            else if (!string.IsNullOrWhiteSpace(commandLineOptions.YamlFile))
                recipe = recipeLoader.LoadYamlFile(commandLineOptions.YamlFile);
            else if (!string.IsNullOrWhiteSpace(commandLineOptions.JsonFile))
                recipe = recipeLoader.LoadJsonFile(commandLineOptions.JsonFile);
            else if (commandLineOptions.Direct != null)
                recipe = commandLineOptions.Direct;

            return recipe;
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
            if (!(Recipe?.fail_hole?.is_silent_on_stderr ?? false))
                outputter.ErrorLine(Scriban.ScribanUtil.ScribanParse(Recipe?.fail_hole?.stderr_template ?? $"{new SequenceRecipe.FailHole().stderr_template}", scribanModel));

            if (!Recipe?.fail_hole?.is_fail_to_sequence ?? false)
                return;

            var recipeHole = Recipe?.fail_hole?.sequence ?? new List<SequenceItem>();
            if (recipeHole.Any())
            {
                var action = itemActionBuilderFactory.Fetch(null, scribanModel, recipeHole.First(), recipeHole.Skip(1).ToArray(), failedStep);
                var failRecipeResult = await action.ActionAsync(async (ab, mod, can) => outputter.ErrorLine($"{ab.Name} - {ab.FailMessage}"), cancellationToken);

                if (failRecipeResult is not null && !Recipe.fail_hole.is_silent_on_stderr)
                    outputter.ErrorLine(failRecipeResult as string ?? JsonConvert.SerializeObject(failRecipeResult, Formatting.Indented));
            }
        }
    }
}
