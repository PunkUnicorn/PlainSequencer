using Newtonsoft.Json;
using PlainSequencer.Asking;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceRecipeLoader;
using PlainSequencer.SideRuns;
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
        private readonly SecretHider secrets;
        private readonly Questions questions;
        private readonly RunStopper stopper;
        private SequenceRecipe recipe;
        private MainRun mainRun;

        public Application(ICommandLineOptions commandLineOptions, 
            ILoadRecipe recipeLoader, 
            ISequenceItemActionBuilderFactory itemActionBuilderFactory, 
            IHttpClientProvider httpClientProvider, 
            IConsoleOutputter outputter,
            ILogSequence logSequence,
            JitBrowserStep jitBrowserStep,
            GraphDrawer graphDrawer,
            LivePage livePage,
            SecretHider secrets,
            Questions questions,
            RunStopper stopper)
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
            this.secrets = secrets;
            this.questions = questions;
            this.stopper = stopper;
        }

        private readonly SemaphoreSlim failHoleTurn = new SemaphoreSlim(1);
        private int uniqueNo = 0;
        private string commandDirectory;

        public string RunId { get; set; }
        public string WorkingDirectory { get; set; }
        public string CommandDirectory { get => commandDirectory ?? StartDirectory; set => commandDirectory = value; }
        public string StartDirectory { get; } = Directory.GetCurrentDirectory();
        public ISequenceItemActionHierarchy Top { get; set; }

        public int TakeUniqueNo() => mainRun?.TakeUniqueNo() ?? Interlocked.Increment(ref uniqueNo);

        private readonly SavedFiles savedFiles = new SavedFiles();
        public SavedFiles SavedFiles => mainRun?.SavedFiles ?? savedFiles;

        public PlaceInRun SideRunOf => mainRun?.Place;

        public SequenceRecipe Recipe { get; set; }

        public IHttpClientProvider HttpClientProvider => httpClientProvider;

        public async Task<bool> RunAsync(object startModel)
        {
            if (commandLineOptions.IsCheckRecipe && FindCheckRecipeProblem() is string optionProblem)
            {
                outputter.ErrorLine(optionProblem);
                return false;
            }

            this.recipe = LoadRecipe();

            if (recipe == null)
                return false;

            if (commandLineOptions.IsCheckRecipe)
                return CheckRecipe();

            // Rather than getting halfway through the recipe first
            var graphFiles = commandLineOptions.GraphFiles?.ToArray() ?? Array.Empty<string>();
            if ((FindRecipeProblems() ?? FindBrowserProblem() ?? graphDrawer.FindProblem(graphFiles) ?? LiveAddress.FindProblem(commandLineOptions) ?? FindAskProblem()) is string problem)
            {
                outputter.ErrorLine(problem);
                return false;
            }

            if (!TryFindRunIdAndName(out var recipeName))
                return false;

            var htmlFile = string.IsNullOrWhiteSpace(commandLineOptions.HtmlFile) ? null : Path.GetFullPath(commandLineOptions.HtmlFile);
            graphFiles = graphFiles.Select(Path.GetFullPath).ToArray();

            // Do this first, so that a filename it can't write to is found before the recipe does anything
            WriteUnfinishedPictures(recipeName, htmlFile, graphFiles);

            if (commandLineOptions.IsDrawRecipe)
            {
                var shape = ShapeMaker.Make(recipe, recipeName);
                outputter.WriteLine(SequenceDiagramWriter.Write(shape, recipeName ?? "PlainSequencer recipe", SequenceProgressLogLevel.Diagnostic, isExpandable: false));
                return await TryWritePicturesAsync(shape, htmlFile, graphFiles);
            }

            var record = logSequence.Record;
            record.Name = recipeName;
            record.RunId = RunId;
            record.Started = DateTime.Now;

            if (livePage.Start(commandLineOptions, logSequence, secrets, questions) is string liveProblem)
            {
                outputter.ErrorLine(liveProblem);
                return false;
            }

            var isSuccess = false;
            var isStopped = false;
            var isDrawn = true;
            string error = null;
            try
            {
                await livePage.OpenAsync(commandLineOptions, outputter, questions.IsPageNeeded(recipe));
                isSuccess = await RunRecipeAsync(startModel);
            }
            catch (OperationCanceledException) when (stopper.IsStopped)
            {
                isStopped = true;
            }
            catch (Exception e)
            {
                error = e.GetBaseException().Message;
                throw;
            }
            finally
            {
                logSequence.EndRun(isSuccess, error, isStopped);

                isDrawn = await TryWritePicturesAsync(record, htmlFile, graphFiles);
                if (isStopped)
                    outputter.ErrorLine($"Stopped before the recipe finished{(htmlFile is null && !graphFiles.Any() ? "" : ". The pictures have what happened so far")}");
                await livePage.FinishAsync();
            }
            return isSuccess && isDrawn;
        }

        /// <summary>What is wrong with the options beside --check-recipe, or null. Otherwise they would be ignored</summary>
        private string FindCheckRecipeProblem()
        {
            if (commandLineOptions.IsDrawRecipe)
                return "--check-recipe can't be used with --draw-recipe, which already finds the same mistakes. Use --check-recipe by itself for the hints";

            if (!string.IsNullOrWhiteSpace(commandLineOptions.Live) || commandLineOptions.IsLiveNoOpen)
                return "--check-recipe can't be used with --live, as there is no run to watch";

            return !string.IsNullOrWhiteSpace(commandLineOptions.HtmlFile) || (commandLineOptions.GraphFiles?.Any() ?? false)
                ? "--check-recipe can't be used with --html-file or --graph-file, as there is no run to draw. To draw the recipe without running it, use --draw-recipe instead"
                : null;
        }

        /// <summary>Finds the same mistakes as a run does before its first step, and gives hints too. What is installed on this computer isn't checked, such as for browser steps</summary>
        /// <returns>Whether there are no mistakes. Hints make no difference to it</returns>
        private bool CheckRecipe()
        {
            var problems = FindRecipeProblems();
            if (problems is not null)
                outputter.ErrorLine(problems);

            var isGood = problems is null && TryFindRunIdAndName(out _);
            if (isGood)
                outputter.WriteLine("No mistakes found. Only running the recipe can show whether it works");

            var hints = RecipeHints.Find(recipe);
            if (hints.Any())
                outputter.WriteLine($"Hints, for what might not be meant:\n{string.Join("\n", hints.Select(hint => $"  {hint}"))}");

            return isGood;
        }

        /// <summary>Only once <see cref="FindRecipeProblems"/> has loaded the side recipes. Drawing a recipe doesn't need the browser</summary>
        private string FindBrowserProblem()
            => commandLineOptions.IsDrawRecipe ? null : SideRecipes.All(recipe).Select(jitBrowserStep.FindProblem).FirstOrDefault(found => found is not null);

        /// <summary>Rather than waiting for an answer that can't come, such as in a build</summary>
        private string FindAskProblem() => commandLineOptions.IsDrawRecipe ? null : questions.FindProblem(recipe);

        /// <summary>What is in the files until the run ends, which is never if it's killed. An empty image is left empty</summary>
        private void WriteUnfinishedPictures(string recipeName, string htmlFile, string[] graphFiles)
        {
            if (htmlFile is not null)
                File.WriteAllText(htmlFile, HtmlWriter.WriteUnfinished(recipeName, RunId, secrets));

            foreach (var filename in graphFiles)
                File.WriteAllText(filename, GraphDrawer.IsPage(filename) ? HtmlWriter.WriteUnfinished(recipeName, RunId, secrets)
                    : GraphDrawer.IsNotation(filename) ? DotWriter.WriteUnfinished(recipeName, secrets) : "");
        }

        private async Task<bool> TryWritePicturesAsync(RunRecord record, string htmlFile, string[] graphFiles)
        {
            if (htmlFile is not null)
                File.WriteAllText(htmlFile, HtmlWriter.Write(record, secrets));

            return !graphFiles.Any() || await TryDrawGraphAsync(DotWriter.Write(record, secrets), dot => GraphPageWriter.Write(record, secrets, dot), graphFiles);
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

        /// <summary>Also loads the other recipes that this one uses</summary>
        private string FindRecipeProblems()
        {
            var problems = new[] { RecipeChecker.FindProblems(recipe), SideRecipes.Load(recipe, commandLineOptions.YamlFile ?? commandLineOptions.JsonFile, recipeLoader) }
                .Where(problem => problem is not null)
                .ToArray();
            return problems.Any() ? string.Join("\n", problems) : null;
        }

        /// <summary>Runs another recipe as part of a step. What it's given has already been checked</summary>
        internal async Task<SideRunResult> RunSideAsync(SideRecipe side, object startModel, MainRun mainRun)
        {
            this.mainRun = mainRun;
            recipe = side.Loaded;
            var record = logSequence.Record;
            record.Name = Path.GetFileName(side.file.Trim());
            record.Started = DateTime.Now;

            var isSuccess = false;
            var isStopped = false;
            string error = null;
            try
            {
                record.RunId = RunId = FillInRunId(out var recipeModel);
                record.Name = FillIn(nameof(recipe.name), recipe.name, recipeModel) ?? record.Name;

                object result;
                (isSuccess, result) = await RunStepsAsync(startModel);
                return new SideRunResult(result, isSuccess ? null : DescribeFails(record));
            }
            catch (OperationCanceledException) when (stopper.IsStopped)
            {
                isStopped = true;
                throw;
            }
            catch (Exception e)
            {
                // Only the step that ran it fails, which is up to the main recipe
                error = e.GetBaseException().Message;
                return new SideRunResult(null, error);
            }
            finally
            {
                logSequence.EndRun(isSuccess, error, isStopped);
            }
        }

        private static string DescribeFails(RunRecord record)
        {
            var fails = record.Steps.Where(step => step.IsFail && !step.IsInFailHole).ToArray();
            var others = fails.Length > 1 ? $"\nSteps that failed: {fails.Length}" : "";
            return $"'{fails.FirstOrDefault()?.Name}' failed: {fails.FirstOrDefault()?.FailMessage}{others}";
        }

        private async Task<bool> RunRecipeAsync(object startModel)
        {
            // Again, as the page from --live can take a while to open
            logSequence.Record.Started = DateTime.Now;

            if (commandLineOptions.IsStdInModel)
                startModel = ReadStdInModel();

            bool isSuccess;
            object model;
            try
            {
                stopper.Start();
                (isSuccess, model) = await RunStepsAsync(startModel);
            }
            finally
            {
                stopper.Finish();
                // Side runs share it, so only the main run closes it
                await CloseBrowserAsync();
            }

            // The fail hole draws the diagrams for fails
            if (isSuccess)
                outputter.ProgressLine(logSequence.GetSequenceDiagramNotation(logSequence.Record.Name ?? "Success", isExpandable: !commandLineOptions.IsNoExpandable));

            if (isSuccess || recipe.is_output_after_failure)
                WriteResult(model);

            return isSuccess;
        }

        private async Task CloseBrowserAsync()
        {
            if (!stopper.IsStopped)
            {
                await jitBrowserStep.CloseAsync();
                return;
            }

            // Ctrl+C can have closed it already, or some of it. It closes by itself once this program ends, so that's no reason to lose the pictures
            try
            {
                await jitBrowserStep.CloseAsync().WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (Exception)
            {
            }
        }

        private void WriteResult(object model)
        {
            if (model is null || model is string { Length: 0 } || (model is IEnumerable<object> list && !list.Any()))
                return;

            outputter.WriteLine(JsonConvert.SerializeObject(model, Formatting.Indented));
        }

        /// <summary>Runs all of the recipe's steps</summary>
        /// <returns>Whether they succeeded, and the result, which is null after a fail unless the recipe has is_output_after_failure</returns>
        private async Task<(bool IsSuccess, object Result)> RunStepsAsync(object startModel)
        {
            var firstSequenceItem = recipe.sequence.FirstOrDefault();
            var nextSequenceItems = recipe.sequence.Skip(1).ToArray();

            const int defaultClientTimeoutSeconds = 90;
            var timeout = TimeSpan.FromSeconds(recipe.client_timeout_seconds ?? defaultClientTimeoutSeconds);
            if (httpClientProvider.Client.Timeout != timeout)
                httpClientProvider.Client.Timeout = timeout;

            Recipe = this.recipe;
            var directoryModel = MakeRecipeModel();
            directoryModel["run_id"] = RunId;
            WorkingDirectory = FindDirectory(recipe.working_directory, directoryModel, mainRun?.WorkingDirectory ?? "");

            directoryModel["working_directory"] = WorkingDirectory;
            CommandDirectory = FindDirectory(recipe.command_directory, directoryModel, mainRun?.CommandDirectory);
            var runItem = itemActionBuilderFactory.Fetch(null, startModel, firstSequenceItem, nextSequenceItems);
            Top = runItem as ISequenceItemActionHierarchy;

            var model = await runItem.ActionAsync(AddToFailHoleAsync, stopper.Token);
            var isSuccess = !runItem.IsFail;
            if (!isSuccess && !recipe.is_output_after_failure)
                return (false, null);

            logSequence.SequenceComplete(isSuccess, model);
            return (isSuccess, model);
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
            try
            {
                RunId = FillInRunId(out var recipeModel);
                name = FillIn(nameof(recipe.name), recipe.name, recipeModel);
                return true;
            }
            catch (InvalidOperationException e)
            {
                outputter.ErrorLine(e.Message);
                return false;
            }
        }

        /// <param name="recipeModel">What the recipe's name can use, which includes the run ID</param>
        private string FillInRunId(out Dictionary<string, object> recipeModel)
        {
            recipeModel = MakeRecipeModel();
            var runId = FillIn(nameof(recipe.run_id), recipe.run_id, recipeModel) ?? mainRun?.RunId ?? Guid.NewGuid().ToString("N").Substring(0, 8);
            recipeModel["run_id"] = runId;
            return runId;
        }

        /// <returns>Null if it's blank</returns>
        private static string FillIn(string setting, string template, object recipeModel)
        {
            try
            {
                var filledIn = Scriban.ScribanUtil.ScribanParse(template ?? "", recipeModel).Trim();
                return filledIn.Length == 0 ? null : filledIn;
            }
            catch (InvalidOperationException e)
            {
                throw new InvalidOperationException($"Couldn't fill in the recipe's {setting}. {e.Message}", e);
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
            catch (Exception e)
            {
                // Such as json with a bracket missing
                outputter.ErrorLine($"Couldn't load the recipe. {e.GetBaseException().Message}");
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
