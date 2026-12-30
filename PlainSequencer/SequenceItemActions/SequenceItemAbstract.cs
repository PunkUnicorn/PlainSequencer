using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemSupport;
using Polly;
using Polly.Retry;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.ISequenceItemAction;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    // Opt-in, because Parent and Children refer to each other so can't be serialised. The fail hole's model contains these
    [JsonObject(MemberSerialization.OptIn)]
    public abstract class SequenceItemAbstract : ISequenceItemAction, ISequenceItemResult, ISequenceItemActionRun, ISequenceItemActionHierarchy
    {
        // https://stackoverflow.com/questions/49595198/autofac-resolving-through-factory-methods

        private readonly ISequenceItemActionBuilderFactory itemActionBuilderFactory;
        protected readonly object model;
        protected readonly ICommandLineOptions commandLineOptions;
        protected readonly IEnumerable<SequenceItem> nextSequenceItems;
        protected readonly ILogSequence logProgress;
        protected readonly ISequenceSession session;
        protected readonly SequenceItem sequenceItem;
        protected readonly int peerIndex;

        public byte[] BytesResponse { get; protected set; }

        [JsonProperty]
        public string TextResponse { get; protected set; }

        [JsonProperty]
        public object ActionResult { get; protected set; }

        public void NullResult() => ActionResult = null;

        public void BlankResult() => ActionResult = string.Empty;

        public Dictionary<string, object> NewVariables { get; } = new Dictionary<string, object>();

        public SequenceItemAbstract(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
        {
            this.logProgress = logProgress;
            this.session = session;
            this.sequenceItem = @params.SequenceItem;
            this.peerIndex = @params.PeerIndex;
            this.model = Clone(@params.Model);
            this.nextSequenceItems = @params.NextSequenceItems;
            this.Parent = @params.Parent;
            this.commandLineOptions = commandLineOptions;
            this.itemActionBuilderFactory = itemActionBuilderFactory;
            Children = new List<ISequenceItemActionHierarchy>();
        }

        /// <summary>This step's lines in the progress output. Make it before the step starts, so that unique_no is the one the step will use</summary>
        internal Breadcrumb MakeBreadcrumb() => new Breadcrumb(this, (IDictionary<string, object>)MakeScribanModel(session.NextUniqueNo));

        /// <param name="uniqueNo">The unique_no to use, or null for a new one</param>
        protected object MakeScribanModel(int? uniqueNo = null)
        {
            // Add mundane items
            var retval = new ExpandoObject() as dynamic;
            retval.now = $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToShortTimeString()}";
            retval.run_id = this.session.RunId;
            retval.working_directory = this.session.WorkingDirectory;
            retval.command_args = this.commandLineOptions;
            retval.args = GetArgs(this.commandLineOptions);
            retval.model = this.model;
            retval.sequence_item = this.sequenceItem;
            retval.sequence_item_run = (ISequenceItemActionRun)this;
            retval.sequence_item_result = (ISequenceItemResult)this;
            retval.sequence_item_node = (ISequenceItemActionHierarchy)this;
            retval.peer_index = this.peerIndex;
            retval.prev_sequence_item = this?.Parent?.SequenceItem;
            retval.prev_sequence_item_run = (ISequenceItemActionRun)this?.Parent;
            retval.prev_sequence_item_result = (ISequenceItemResult)this?.Parent;
            retval.next_sequence_items = this.NextSequenceItems;
            retval.unique_no = uniqueNo ?? session.UniqueNo;
            var asDict = (IDictionary<string, object>)retval;

            var paintersVariableLayers = new List<ISequenceItemActionHierarchy>() { this };
            paintersVariableLayers.AddRange(GetParents());
            if (this != session.Top && session.Top is not null)
                paintersVariableLayers.Add(session.Top);
            paintersVariableLayers.Reverse();

            foreach (var variableLayer in paintersVariableLayers
                .Where(layer => layer is ISequenceItemResult)
                .Cast<ISequenceItemResult>())
            {
                foreach (var @var in variableLayer.NewVariables)
                    if (asDict.ContainsKey(var.Key))
                        asDict[var.Key] = var.Value;
                    else
                        asDict.Add(var.Key, var.Value);
            }

            return asDict.ToDictionary(k => k.Key, v => v.Value);
        }

        /// <summary>
        /// Sets this step's new_variables, for the steps after it. In these, this_model is this step's result
        /// </summary>
        internal void AddNewVariables()
        {
            if (!IsItemSuccess || sequenceItem.new_variables is null)
                return;

            var scribanModel = WithThisModel(MakeScribanModel());

            foreach (var newVariable in sequenceItem.new_variables)
            {
                var name = ScribanUtil.ScribanParse(newVariable.Key ?? "", scribanModel).Trim();
                if (name.Length == 0)
                    throw new InvalidOperationException("new_variables has an entry with a blank key");

                // Also add it to this model, so that the next new variable can use it
                scribanModel[name] = NewVariables[name] = ScribanUtil.ScribanEvaluate(newVariable.Value ?? "", scribanModel);
                logProgress?.Progress(this, $"New variable {name}", SequenceProgressLogLevel.Diagnostic);
            }
        }

        /// <summary>Adds this_model, for templates that are used once this step has its result</summary>
        private IDictionary<string, object> WithThisModel(object scribanModel)
            => new Dictionary<string, object>((IDictionary<string, object>)scribanModel) { ["this_model"] = ActionResult };

        /// <summary>Saves this step's result, relative to the script's working_directory. Set the ActionResult first, as it is the templates' this_model</summary>
        protected Task DoInlineSaveAsync(object content, byte[] bytes, object scribanModel, Save save, IEnumerable<Save> saves)
            => SequenceItemStatic.DoInlineSaveAsync(content, bytes, WithThisModel(scribanModel), save, saves, session.WorkingDirectory);

        /// <summary>A filename relative to the script's working_directory, unless it is already a full path</summary>
        protected string InWorkingDirectory(string filename) => Path.Combine(session.WorkingDirectory ?? "", filename);

        protected AsyncRetryPolicy MakeRetryPolicy()
        {
            var maxRetries = sequenceItem.max_retries ?? 0;
            var isSlow = RetryDelay.IsSlow(sequenceItem.retry_type, maxRetries);

            return Policy.Handle<Exception>()
                .WaitAndRetryAsync(maxRetries, retry => RetryDelay.Get(isSlow, retry));
        }

        [JsonProperty]
        public int ActionExecuteCount { get; set; }

        /// <summary>
        /// True when a failed attempt should throw, so the retry policy has another go, rather than be registered as the final fail
        /// </summary>
        protected bool IsRetryLeft => ActionExecuteCount <= (sequenceItem.max_retries ?? 0);

        public ISequenceItemActionHierarchy Parent { get; set; }

        public List<ISequenceItemActionHierarchy> Children { get; }

        public SequenceItem[] NextSequenceItems => this.nextSequenceItems.ToArray();

        public SequenceItem SequenceItem => this.sequenceItem;

        [JsonProperty]
        public int PeerIndex => peerIndex;

        public string FullAncestryName =>
            string.Join(" => ", 
                new[] { this.Name }.Concat(GetParentsFullPeerNames()).Reverse() 
            );

        public string FullAncestryWithPeerName => $"{FullAncestryName} (FanOut#{peerIndex})";

        public string FullAncestryWithPeerWithRetryName => $"{FullAncestryWithPeerName}(Retry#{ActionExecuteCount-1})";

        public object Model => this.model;

        [JsonProperty]
        public string FailMessage => this.failMessage;

        public ISequenceItemResult Fail(Exception e = null)
        {
            if (e != null)
                failMessage = e.Message;

            isFail = true;
            Exception = e ?? Exception;
            return this;
        }

        public ISequenceItemResult Fail(string msg, Exception e = null)
        {
            failMessage = msg;
            isFail = true;
            Exception = e ?? Exception;
            return this;
        }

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

                return Children?.Cast<ISequenceItemResult>()?.Any(child => child.IsFail) ?? false;
            }
        }

        public Exception Exception { get; set; }

        public DateTime Started { get; set; }

        public DateTime Finished { get; set; }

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
                    var jsonFormatted = JsonConvert.SerializeObject(sir.ActionResult, Formatting.Indented);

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

        protected abstract Task<object> ActionAsyncInternal(CancellationToken cancelToken);

        public ISequenceItemActionHierarchy[] GetParents()
        {
            var aboveMe = new List<ISequenceItemActionHierarchy>();
            for (var parent = this.Parent; parent != null; parent = parent.Parent)
                aboveMe.Add(parent);

            return aboveMe.ToArray();
        }

        public string[] GetParentsNames()
        {
            var aboveMe = new List<string>();
            for (var parent = this.Parent; parent != null; parent = parent.Parent)
                aboveMe.Add(parent.Name);

            return aboveMe.ToArray();
        }

        public string[] GetParentsFullPeerNames()
        {
            var aboveMe = new List<string>();
            for (var parent = this.Parent; parent != null; parent = parent.Parent)
                aboveMe.Add(parent.FullAncestryWithPeerName);

            return aboveMe.ToArray();
        }

        public async Task<object> ActionAsync(AddToFailHoleAsync addToFailHoleAsync, CancellationToken cancelToken)
        {
            var nextModel = await ActionAsyncInternal(cancelToken);
            if (!IsItemSuccess)
                await addToFailHoleAsync(this, (Dictionary<string, object>)MakeScribanModel(), cancelToken);

            if (IsItemSuccess || sequenceItem.is_continue_on_failure)
                return await CascadeNextActionAsync(addToFailHoleAsync, cancelToken, nextModel);

            return nextModel;
        }

        protected async Task<object> CascadeNextActionAsync(AddToFailHoleAsync addToFailHoleAsync, CancellationToken cancelToken, object nextModel)
        {
            var nextItem = nextSequenceItems.FirstOrDefault();
            var nextItemsNextItems = nextSequenceItems.Skip(1);

            if (nextItem == null)
                return nextModel;

            var runItem = itemActionBuilderFactory.Fetch(this, nextModel, nextItem, nextItemsNextItems.ToArray());

            if (runItem is not null)
                return await runItem.ActionAsync(addToFailHoleAsync, cancelToken);

            return nextModel;
        }

        public object GetCallGraph()
        {
            throw new NotImplementedException();
        }
    }
}