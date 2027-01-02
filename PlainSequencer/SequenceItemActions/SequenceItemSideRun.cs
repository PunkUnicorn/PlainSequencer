using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SideRuns;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>What recipe and fork steps have in common, which is running another recipe</summary>
    public abstract class SequenceItemSideRun : SequenceItemAbstract
    {
        private readonly SideRunner sideRunner;
        private IReadOnlyDictionary<string, string> sideArgs;

        protected SequenceItemSideRun(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params, SideRunner sideRunner)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) => this.sideRunner = sideRunner;

        protected override void Prepare()
        {
            var scribanModel = MakeScribanModel();
            sideArgs = (sequenceItem.GetSideRecipe().args ?? new())
                .ToDictionary(arg => arg.Key.Trim(), arg => ScribanUtil.ScribanParse(arg.Value ?? "", scribanModel));
        }

        /// <summary>Runs the other recipe once. If it fails and there are retries left then this throws, otherwise this step fails but carries on</summary>
        protected async Task<object> RunSideRecipeAsync()
        {
            var side = sequenceItem.GetSideRecipe();

            // Not their values, which can be secrets
            var with = sideArgs.Any() ? $" with {string.Join(", ", sideArgs.Keys)}" : "";
            logProgress.Progress(this, $"Running {side.file.Trim()}{with}", SequenceProgressLogLevel.Brief);

            var (result, failMessage) = await sideRunner.RunAsync(this, side, sideArgs, model);
            if (failMessage is null)
                return result;

            var message = $"{side.file.Trim()} failed. {failMessage}";
            if (IsRetryLeft)
                throw new InvalidOperationException(message);

            Fail(message);
            return result;
        }
    }

    /// <summary>Runs another recipe and comes back with its result</summary>
    public class SequenceItemRecipe : SequenceItemSideRun
    {
        public SequenceItemRecipe(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params, SideRunner sideRunner)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params, sideRunner) { }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var result = await RunSideRecipeAsync();

            ActionResult = result is IEnumerable<object> list && sequenceItem.take_only_n is int most
                ? list.Take(most).ToList()
                : result;
            TextResponse = ActionResult as string ?? Newtonsoft.Json.JsonConvert.SerializeObject(ActionResult, Newtonsoft.Json.Formatting.Indented);
            BytesResponse = SequenceItemStatic.GetBytes(TextResponse);

            await DoInlineSavesAsync(sequenceItem.recipe, ActionResult, BytesResponse, MakeScribanModel());
        }
    }

    /// <summary>Runs another recipe, then carries on as if it hadn't, apart from a fail still counting as one</summary>
    public class SequenceItemFork : SequenceItemSideRun
    {
        public SequenceItemFork(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params, SideRunner sideRunner)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params, sideRunner) { }

        protected override bool IsModelKept => true;

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            await RunSideRecipeAsync();
            ActionResult = model;
        }
    }
}
