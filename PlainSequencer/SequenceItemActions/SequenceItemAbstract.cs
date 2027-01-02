using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;
using Polly;
using Polly.Retry;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.ISequenceItemAction;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>An image that a setting names</summary>
    /// <param name="Name">As the setting has it</param>
    /// <param name="Path">The full path of the file, or null if it couldn't be worked out</param>
    /// <param name="Image">Null if there's a problem, or nothing is going to show it</param>
    /// <param name="Problem">Why it can't be shown, or null</param>
    public record FoundPicture(string Name, string Path, ImageData Image, string Problem);

    // Opt-in, because Parent and Children refer to each other so can't be serialised. The fail hole's model contains these
    [JsonObject(MemberSerialization.OptIn, NamingStrategyType = typeof(Newtonsoft.Json.Serialization.SnakeCaseNamingStrategy))]
    public abstract class SequenceItemAbstract : ISequenceItemAction, ISequenceItemResult, ISequenceItemActionRun, ISequenceItemActionHierarchy
    {
        // https://stackoverflow.com/questions/49595198/autofac-resolving-through-factory-methods

        private readonly ISequenceItemActionBuilderFactory itemActionBuilderFactory;
        /// <summary>What the step was given. With repeat_until, it's what this go was given</summary>
        protected object model;
        protected readonly ICommandLineOptions commandLineOptions;
        protected readonly IEnumerable<SequenceItem> nextSequenceItems;
        protected readonly ILogSequence logProgress;
        protected readonly ISequenceSession session;
        protected readonly SequenceItem sequenceItem;
        protected readonly int peerIndex;
        private int? uniqueNo;
        private PlaceInRun place;
        private bool isOutOfGoes;

        public byte[] BytesResponse { get; protected set; }

        /// <summary>The exact bytes of the result, if they came from outside and may not be text. Otherwise null</summary>
        internal virtual byte[] ResultBytes => null;

        [JsonProperty]
        public string TextResponse { get; protected set; }

        [JsonProperty]
        public object ActionResult { get; protected set; }

        public Dictionary<string, object> NewVariables { get; } = new Dictionary<string, object>();

        public SequenceItemAbstract(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
        {
            this.logProgress = logProgress;
            this.session = session;
            this.sequenceItem = @params.SequenceItem;
            this.peerIndex = @params.PeerIndex;
            PeerCount = @params.PeerCount;
            this.model = @params.Model;
            this.nextSequenceItems = @params.NextSequenceItems;
            this.Parent = @params.Parent;
            CausedBy = @params.CausedBy;
            this.commandLineOptions = commandLineOptions;
            this.itemActionBuilderFactory = itemActionBuilderFactory;
        }

        internal int UniqueNo => uniqueNo ??= session.TakeUniqueNo();

        /// <summary>This step's lines in the progress output</summary>
        private Breadcrumb MakeBreadcrumb() => new Breadcrumb(this, MakeScribanModel());

        /// <summary>Null until it starts</summary>
        internal StepTitles Titles { get; private set; }

        /// <summary>What this step's templates can see. Anything new here needs to be in BuiltInNames too. They all have the same unique_no, which the step takes the first time</summary>
        protected Dictionary<string, object> MakeScribanModel()
        {
            _ = UniqueNo;

            var retval = new Dictionary<string, object>
            {
                ["now"] = $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToShortTimeString()}",
                ["run_id"] = session.RunId,
                ["working_directory"] = session.WorkingDirectory,
                ["command_directory"] = session.CommandDirectory,
                ["start_directory"] = session.StartDirectory,
                ["is_windows"] = OperatingSystem.IsWindows(),
                ["command_args"] = commandLineOptions,
                ["args"] = GetArgs(commandLineOptions),
                ["model"] = model,
                ["settings"] = sequenceItem,
                ["step"] = this,
                ["peer_index"] = peerIndex,
                ["fan_out_no"] = Place.FanOutNo,
                ["repeat_no"] = Place.RepeatNo,
                ["prev_settings"] = Parent?.SequenceItem,
                ["prev_step"] = Parent,
                ["next_settings"] = NextSequenceItems,
                ["unique_no"] = uniqueNo
            };

            foreach (var variable in GetVariables())
                retval[variable.Key] = variable.Value;

            return retval;
        }

        /// <summary>Variables from the new_variables and loads of the steps so far</summary>
        protected Dictionary<string, object> GetVariables()
        {
            // Furthest back first, so that newer variables replace older ones with the same name.
            // Steps in the fail hole have different parents, but can still use the variables of the recipe's first step
            var variableLayers = new List<ISequenceItemActionHierarchy> { this };
            variableLayers.AddRange(GetParents());
            if (session.Top is not null && session.Top != this)
                variableLayers.Add(session.Top);
            variableLayers.Reverse();

            var retval = new Dictionary<string, object>();
            foreach (var newVariable in variableLayers.OfType<ISequenceItemResult>().SelectMany(layer => layer.NewVariables))
                retval[newVariable.Key] = newVariable.Value;

            return retval;
        }

        /// <summary>Why this step can't fan out, or null. It is thrown once the step runs, so that it fails like any other</summary>
        private Exception fanOutException;

        /// <summary>What to fan this step out over</summary>
        /// <returns>Null if it can't be fanned out. Run the step to have it fail with the reason</returns>
        internal IReadOnlyCollection<object> FindFanOutModels()
        {
            try
            {
                var models = EvaluateFanOutModel();
                return (models as IEnumerable<object>)?.ToArray() ?? new[] { models };
            }
            catch (Exception e)
            {
                fanOutException = e;
                return null;
            }
        }

        private object EvaluateFanOutModel()
        {
            // Trimmed because text can be an item too, and a yaml block ends with a new line
            var template = string.IsNullOrWhiteSpace(sequenceItem.fan_out_model) ? "{{model}}" : sequenceItem.fan_out_model.Trim();
            var models = ScribanUtil.ScribanEvaluate(template, MakeScribanModel())
                ?? throw new InvalidOperationException($"'{Name}' can't fan out, because " + (model is null && template.Contains("model")
                    ? "there is no model. The first step only has one with --stdin-model, and a load doesn't make one, so use fan_out_model to choose another list"
                    : $"its fan_out_model gave null: {template}"));

            // A list written as json, or in a variable that is text
            return models is string text && GetResponseItems(null, null, text) is IEnumerable<object> list
                ? list
                : models;
        }

        /// <summary>Its skip_if was true, so it did nothing and only passed on its model</summary>
        [JsonProperty]
        public bool IsSkipped { get; private set; }

        /// <summary>The run was stopped while it was partway through</summary>
        internal bool IsStopped { get; private set; }

        /// <summary>Says which process a step started, so that one left behind can be found. Only in the progress, as the number is different each time</summary>
        protected void ShowProcess(string program, int processId)
            => logProgress.Breadcrumb($"{session.RunId} - {Breadcrumb.Position(this, null)}{Name} - Running {program} as process {processId}");

        /// <summary>Why its skip_if can't be worked out, or null. It is thrown once the step runs, so that it fails like any other</summary>
        private Exception skipException;

        private bool FindIsSkipped()
        {
            // It's about to fail
            if (fanOutException is not null || string.IsNullOrWhiteSpace(sequenceItem.skip_if))
                return false;

            try
            {
                return IsTrue(nameof(sequenceItem.skip_if), sequenceItem.skip_if, MakeScribanModel());
            }
            catch (Exception e)
            {
                skipException = e;
                return false;
            }
        }

        /// <summary>Works out a setting that is a condition, where blank is false. It throws if the answer is anything else, or there isn't one</summary>
        protected bool IsTrue(string setting, string template, object scribanModel)
        {
            try
            {
                var answer = ScribanUtil.ScribanParse(template, scribanModel).Trim();
                if (answer.Length == 0)
                    return false;

                return bool.TryParse(answer, out var isTrue)
                    ? isTrue
                    : throw new InvalidOperationException($"it has to give true, false or blank, but gave '{answer}'");
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Couldn't work out the {setting} of '{Name}': {e.Message}\n{setting}: {template}", e);
            }
        }

        /// <summary>
        /// Sets this step's new_variables, for the steps after it. In these, this_model is this step's result
        /// </summary>
        private void AddNewVariables()
        {
            if (!IsItemSuccess || sequenceItem.new_variables is null)
                return;

            var scribanModel = WithThisModel(MakeScribanModel());

            foreach (var newVariable in sequenceItem.new_variables)
            {
                var name = ScribanUtil.ScribanParse(newVariable.Key ?? "", scribanModel).Trim();
                if (name.Length == 0)
                    throw new InvalidOperationException("new_variables has an entry with a blank key");

                // RecipeChecker finds the others before anything runs, but not a name that comes from a template
                if (BuiltInNames.FindProblem(name) is string problem)
                    throw new InvalidOperationException($"new_variables has {problem}");

                // Also add it to this model, so that the next new variable can use it
                scribanModel[name] = NewVariables[name] = ScribanUtil.ScribanEvaluate(newVariable.Value ?? "", scribanModel);
                logProgress.Progress(this, $"New variable {name}", SequenceProgressLogLevel.Diagnostic);
            }
        }

        /// <summary>Adds this_model, for templates that are used once this step has its result</summary>
        protected virtual Dictionary<string, object> WithThisModel(IDictionary<string, object> scribanModel)
            => new Dictionary<string, object>(scribanModel) { ["this_model"] = ActionResult };

        /// <summary>Does the save and saves inside this step's section. Set the ActionResult first, as it is the templates' this_model</summary>
        /// <param name="content">What to save when there is no content_template</param>
        protected async Task DoInlineSavesAsync(IStepSettingsWithSaves settings, object content, byte[] bytes, object scribanModel)
        {
            var saveModel = WithThisModel((IDictionary<string, object>)scribanModel);

            foreach (var (save, index) in new[] { settings.save }.Concat(settings.saves ?? new()).Where(save => save is not null).Select((save, index) => (save, index)))
            {
                var saveContent = save.content_template is null
                    ? content
                    : ScribanUtil.ScribanParse(save.content_template, saveModel);

                await SaveAsync(save, saveContent, bytes, saveModel, index);
            }
        }

        /// <summary>
        /// Writes the bytes for a binary save, otherwise the content as text, or as json if it isn't text
        /// </summary>
        /// <param name="saveIndex">Which of the step's saves this is</param>
        /// <returns>The filename written to, or null if the save has no filename</returns>
        protected async Task<string> SaveAsync(Save save, object content, byte[] bytes, object scribanModel, int saveIndex = 0)
        {
            if (string.IsNullOrWhiteSpace(save.filename))
                return null;

            var saveTo = ScribanUtil.ScribanParse(save.working_directory ?? "", scribanModel);
            var filename = InWorkingDirectory(Path.Combine(saveTo, ScribanUtil.ScribanParse(save.filename, scribanModel)));

            await SaveFileAsync(filename, save.is_content_binary ? bytes : GetBytes(content as string ?? JsonConvert.SerializeObject(content, Formatting.Indented)), save.is_append, saveIndex);

            return filename;
        }

        protected async Task SaveFileAsync(string filename, byte[] bytes, bool isAppend = false, int saveIndex = 0)
        {
            MakeFolderFor(filename);
            await session.SavedFiles.SaveAsync(filename, bytes, isAppend, Place, saveIndex);
        }

        protected static void MakeFolderFor(string filename)
        {
            var folder = Path.GetDirectoryName(filename);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
        }

        /// <summary>A filename relative to the recipe's working_directory, unless it is already a full path</summary>
        protected string InWorkingDirectory(string filename) => Path.Combine(session.WorkingDirectory ?? "", filename);

        private AsyncRetryPolicy MakeRetryPolicy(CancellationToken cancelToken)
        {
            var maxRetries = sequenceItem.max_retries ?? 0;
            var isSlow = RetryDelay.IsSlow(sequenceItem.retry_type, maxRetries);

            return Policy.Handle<Exception>(e => !cancelToken.IsCancellationRequested && !NoRetryException.IsIn(e))
                .WaitAndRetryAsync(maxRetries, retry => RetryDelay.Get(isSlow, retry), (_, wait) => logProgress.WaitToRetry(this, wait));
        }

        [JsonProperty]
        public int ActionExecuteCount { get; private set; }

        /// <summary>
        /// True when a failed attempt should throw, so the retry policy has another go, rather than be registered as the final fail
        /// </summary>
        protected bool IsRetryLeft => ActionExecuteCount <= (sequenceItem.max_retries ?? 0);

        public ISequenceItemActionHierarchy Parent { get; set; }

        /// <summary>For the fail hole's first step, the step that failed</summary>
        internal SequenceItemAbstract CausedBy { get; }

        /// <summary>The step that led to this one. Unlike <see cref="Parent"/>, it goes from the fail hole back to what failed</summary>
        internal SequenceItemAbstract CameFrom => Parent as SequenceItemAbstract ?? CausedBy;

        /// <summary>With repeat_until, each go has its own</summary>
        internal PlaceInRun Place => place ??= new PlaceInRun(this, session.SideRunOf);

        /// <summary>Which go this is, starting at 1, if the step has repeat_until. Otherwise 0</summary>
        internal int Go { get; private set; }

        public IReadOnlyList<ISequenceItemActionHierarchy> Children { get; private set; } = new List<ISequenceItemActionHierarchy>();

        // A new list each time, as the templates of another item in a fan out could be reading the old one
        public void AddChildren(IEnumerable<ISequenceItemActionHierarchy> children) => Children = Children.Concat(children).ToList();

        public SequenceItem[] NextSequenceItems => this.nextSequenceItems.ToArray();

        public SequenceItem SequenceItem => this.sequenceItem;

        [JsonProperty]
        public int PeerIndex => peerIndex;

        public int PeerCount { get; }

        public string FullAncestryName =>
            string.Join(" => ", 
                new[] { this.Name }.Concat(GetParentsFullPeerNames()).Reverse() 
            );

        public string FullAncestryWithPeerName => $"{FullAncestryName} (FanOut#{peerIndex})";

        public string FullAncestryWithPeerWithRetryName => $"{FullAncestryWithPeerName}(Retry#{ActionExecuteCount-1})";

        public object Model => this.model;

        [JsonProperty]
        public string FailMessage => this.failMessage;

        /// <summary>Fails this step without throwing, for a last attempt that has more to do, such as its saves</summary>
        protected void Fail(string message)
        {
            failMessage = message;
            isFail = true;
        }

        protected void Fail(Exception e)
        {
            Fail(e.Message);
            Exception = e;
        }

        /// <summary>A step that has already failed only has its saves left to do, and why it failed matters more than what went wrong with those</summary>
        private string DescribeFail(Exception e) => isFail ? $"{failMessage}\nIts save failed too: {e.Message}" : e.Message;

        private bool isFail;
        private string failMessage;

        public bool IsItemSuccess => !isFail;

        [JsonProperty]
        public bool IsFail
        {
            get
            {
                if (isFail)
                    return true;

                return Children.Cast<ISequenceItemResult>().Any(child => child.IsFail);
            }
        }

        /// <summary>Whether the next step has the model that this one was given, whatever this one did, even fail</summary>
        protected virtual bool IsModelKept => false;

        private bool IsCarryingOn => IsItemSuccess || IsModelKept || sequenceItem.is_continue_on_failure;

        /// <summary>
        /// Whether the line of steps from this one stopped at a fail. It only looks as far as the next fan out, as that leaves out its own items that did
        /// </summary>
        internal bool IsStoppedByFail => !IsCarryingOn || (Children.Count == 1 && Children[0] is SequenceItemAbstract { PeerIndex: 0, IsStoppedByFail: true });

        public Exception Exception { get; private set; }

        public DateTime Started { get; private set; }

        public DateTime Finished { get; private set; }

        public string SequenceDiagramNotation
        {
            get
            {
                var soloProgress = new LogSequence();
                foreach (var node in GetParents().Reverse().Concat(new[] { this }))
                {
                    if (node is not ISequenceItemResult)
                        continue;

                    var sia = (ISequenceItemAction)node;
                    var sir = (ISequenceItemResult)node;
                    soloProgress.StartItem(sia);
                    var jsonFormatted = JsonConvert.SerializeObject(sir.ActionResult ?? (sia as SequenceItemAbstract)?.failedResult, Formatting.Indented);

                    soloProgress.Progress(sia, jsonFormatted, SequenceProgressLogLevel.Diagnostic);

                    if (!sir.IsItemSuccess)
                        soloProgress.Fail(sia, sir.FailMessage);

                    soloProgress.FinishedItem(sia);
                }

                return soloProgress.GetSequenceDiagramNotation(null, SequenceProgressLogLevel.Diagnostic);
            }
        }

        [JsonProperty]
        public string Name => sequenceItem.name ?? "unnamed";

        public string SequenceDiagramKey => Name.Replace('-', ' ');

        /// <summary>Anything to do once, before the first attempt. If it throws, the step fails without a retry</summary>
        protected virtual void Prepare() { }

        /// <summary>
        /// One attempt at this step, which sets the ActionResult. If it throws then it's retried, or the step fails if there are no retries left
        /// </summary>
        protected abstract Task AttemptAsync(CancellationToken cancelToken);

        /// <summary>Everything that the step does, with its retries</summary>
        private async Task RunGoAsync(AsyncRetryPolicy retryPolicy, CancellationToken cancelToken)
        {
            Prepare();
            await retryPolicy.ExecuteAsync(async _ =>
            {
                ++ActionExecuteCount;
                logProgress.StartAttempt(this);
                var attemptStarted = DateTime.Now;
                try
                {
                    await AttemptAsync(cancelToken);
                    logProgress.FinishedAttempt(this, attemptStarted, FailMessage);
                }
                catch (Exception e)
                {
                    logProgress.FinishedAttempt(this, attemptStarted, cancelToken.IsCancellationRequested ? "Stopped" : DescribeFail(e));
                    throw;
                }
            }, cancelToken);
        }

        private const int DefaultMostGoes = 100;

        /// <summary>Runs the step again until its repeat_until is true. Each go has its own retries, but running out of goes is never retried, as that is when to give up</summary>
        private async Task RepeatAsync(AsyncRetryPolicy retryPolicy, CancellationToken cancelToken)
        {
            var mostGoes = sequenceItem.max_repeats ?? DefaultMostGoes;
            var wait = TimeSpan.FromSeconds(sequenceItem.repeat_wait_seconds ?? 0);
            var firstPlace = Place;

            while (true)
            {
                Go++;
                place = firstPlace.InGo(Go);
                ActionExecuteCount = 0;
                ActionResult = null;
                logProgress.StartGo(this, Go);

                await RunGoAsync(retryPolicy, cancelToken);
                if (!IsItemSuccess)
                    return;

                var scribanModel = WithThisModel(MakeScribanModel());
                if (IsTrue(nameof(sequenceItem.repeat_until), sequenceItem.repeat_until, scribanModel))
                    return;

                if (Go >= mostGoes)
                {
                    isOutOfGoes = true;
                    Fail($"Still not true after {HtmlDetailsWriter.CountGoes(Go)}\nrepeat_until: {sequenceItem.repeat_until.Trim()}\nThe last result: {JsonConvert.SerializeObject(ActionResult)}");
                    return;
                }

                model = FindNextModel(scribanModel);
                await Task.Delay(wait, cancelToken);
            }
        }

        private object FindNextModel(object scribanModel)
        {
            if (string.IsNullOrWhiteSpace(sequenceItem.repeat_model))
                return model;

            return ScribanUtil.ScribanEvaluate(sequenceItem.repeat_model, scribanModel)
                ?? throw new InvalidOperationException($"'{Name}' can't have another go, because its repeat_model gave null: {sequenceItem.repeat_model.Trim()}");
        }

        /// <summary>Does this step, but not those after it. It never throws for what goes wrong in the step, only fails. It does if the run is stopped</summary>
        /// <returns>The model for the next step</returns>
        private async Task<object> RunStepAsync(CancellationToken cancelToken)
        {
            var breadcrumb = MakeBreadcrumb();
            // Before it's logged, so that it is never drawn without them
            Titles = breadcrumb.MakeTitles();
            IsSkipped = FindIsSkipped();
            logProgress.StartItem(this);
            Started = DateTime.Now;
            if (IsSkipped)
            {
                ActionResult = model;
                Finished = DateTime.Now;
                logProgress.FinishedItem(this);
                logProgress.Breadcrumb(breadcrumb.Skipped);
                return ActionResult;
            }

            logProgress.Breadcrumb(breadcrumb.Started);
            try
            {
                if (fanOutException is not null)
                    throw fanOutException;

                if (skipException is not null)
                    throw skipException;

                var retryPolicy = MakeRetryPolicy(cancelToken);
                if (string.IsNullOrWhiteSpace(sequenceItem.repeat_until))
                    await RunGoAsync(retryPolicy, cancelToken);
                else
                    await RepeatAsync(retryPolicy, cancelToken);

                AddNewVariables();
                return ActionResult;
            }
            catch (Exception) when (cancelToken.IsCancellationRequested)
            {
                // Whatever went wrong is probably from stopping it
                IsStopped = true;
                logProgress.StopItem(this);
                throw new OperationCanceledException(cancelToken);
            }
            catch (Exception e)
            {
                var message = DescribeFail(e);
                Exception ??= e;
                Fail(message);
                return null;
            }
            finally
            {
                Finished = DateTime.Now;
                // Failed first, so that it never looks like a success to anything watching the run. Its result is logged before a fail clears it
                if (isFail)
                {
                    if (Go > 0 && !isOutOfGoes)
                        failMessage = $"On go {Go}: {failMessage}";
                    logProgress.Fail(this, FailMessage);
                }

                // Also when it failed, as a picture can show why
                ShowImages();
                logProgress.FinishedItem(this);
                if (isFail)
                    ClearFailedResult();

                if (Go > 0)
                    breadcrumb.RepeatNo = Go;
                logProgress.Breadcrumb(IsStopped ? breadcrumb.Stopped : isFail ? breadcrumb.Failed : breadcrumb.Success);
            }
        }

        /// <summary>Adds what display_image names to the web pages. They're only for show, so nothing here can fail the step</summary>
        private void ShowImages()
        {
            if (!logProgress.IsPictureKept || sequenceItem.display_image is null)
                return;

            foreach (var picture in FindPictures(nameof(sequenceItem.display_image), sequenceItem.display_image, WithThisModel(MakeScribanModel())))
                LogPicture(picture);
        }

        protected void LogPicture(FoundPicture picture)
        {
            if (picture.Problem is null)
                logProgress.Picture(this, picture.Name, picture.Image);
            else
                logProgress.PictureProblem(this, picture.Name, picture.Problem);
        }

        /// <summary>Finds the images that a setting names. Any that can't be shown have a problem instead, as nothing about them should fail the step</summary>
        /// <param name="templates">Null if the setting was left out</param>
        protected IEnumerable<FoundPicture> FindPictures(string setting, OneOrMore templates, object scribanModel)
        {
            foreach (var template in (templates ?? new()).Where(template => !string.IsNullOrWhiteSpace(template)))
            {
                FoundPicture[] found;
                try
                {
                    var answer = ScribanUtil.ScribanEvaluate(template, scribanModel);
                    // Blank is such as when there's only sometimes one to show
                    found = (answer as IEnumerable<object> ?? new[] { answer })
                        .Select(filename => filename?.ToString().Trim())
                        .Where(filename => !string.IsNullOrEmpty(filename))
                        .Select(FindPicture).ToArray();
                }
                catch (Exception e)
                {
                    found = new[] { new FoundPicture(setting, null, null, $"Couldn't work out which image to show: {e.Message}") };
                }

                foreach (var picture in found)
                    yield return picture;
            }
        }

        private FoundPicture FindPicture(string filename)
        {
            try
            {
                var fullFilename = Path.GetFullPath(InWorkingDirectory(filename));
                if (!File.Exists(fullFilename))
                    return new FoundPicture(filename, fullFilename, null, $"There's no image to show, because there's no file at {fullFilename}");

                // Only read if there's a page to show it
                var image = logProgress.IsPictureKept ? ImageData.Load(fullFilename) : null;
                return new FoundPicture(filename, fullFilename, image, image is null && logProgress.IsPictureKept ? "This file isn't a kind of image that can be shown here" : null);
            }
            catch (Exception e)
            {
                return new FoundPicture(filename, null, null, $"Couldn't read this image: {e.Message}");
            }
        }

        /// <summary>What it had when it failed, such as an API's reply, which often says why. Only for show, as nothing after the step gets it</summary>
        private object failedResult;

        private void ClearFailedResult()
        {
            failedResult = ActionResult;
            if (IsModelKept)
                ActionResult = model;
            else if (!sequenceItem.is_continue_on_failure)
                ActionResult = null;
            else
                ActionResult ??= string.Empty;
        }

        public ISequenceItemActionHierarchy[] GetParents()
        {
            var aboveMe = new List<ISequenceItemActionHierarchy>();
            for (var parent = this.Parent; parent != null; parent = parent.Parent)
                aboveMe.Add(parent);

            return aboveMe.ToArray();
        }

        private IEnumerable<string> GetParentsFullPeerNames() => GetParents().Select(parent => parent.FullAncestryWithPeerName);

        public async Task<object> ActionAsync(AddToFailHoleAsync addToFailHoleAsync, CancellationToken cancelToken)
        {
            // Once the run is stopped, nothing else starts. This stops everything before it too, as they are all waiting for it
            cancelToken.ThrowIfCancellationRequested();

            var nextModel = await RunStepAsync(cancelToken);
            if (!IsItemSuccess)
                await addToFailHoleAsync(this, MakeScribanModel(), cancelToken);

            if (IsCarryingOn)
                return await CascadeNextActionAsync(addToFailHoleAsync, cancelToken, IsModelKept ? model : nextModel);

            return nextModel;
        }

        private async Task<object> CascadeNextActionAsync(AddToFailHoleAsync addToFailHoleAsync, CancellationToken cancelToken, object nextModel)
        {
            var nextItem = nextSequenceItems.FirstOrDefault();
            var nextItemsNextItems = nextSequenceItems.Skip(1);

            if (nextItem == null)
                return nextModel;

            var runItem = itemActionBuilderFactory.Fetch(this, nextModel, nextItem, nextItemsNextItems.ToArray());

            return await runItem.ActionAsync(addToFailHoleAsync, cancelToken);
        }
    }
}
