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
        /// <param name="go">Which go this is, starting at 1, if it's being repeated. Otherwise 0</param>
        protected async Task<object> RunSideRecipeAsync(object startModel, int go = 0)
        {
            var side = sequenceItem.GetSideRecipe();

            // Only once for a repeat, as there can be hundreds of goes
            if (go <= 1)
            {
                // Not their values, which can be secrets
                var with = sideArgs.Any() ? $" with {string.Join(", ", sideArgs.Keys)}" : "";
                logProgress.Progress(this, $"Running {side.file.Trim()}{with}", SequenceProgressLogLevel.Brief);
            }

            var (result, failMessage) = await sideRunner.RunAsync(this, side, sideArgs, startModel, go);
            if (failMessage is null)
                return result;

            var message = $"{side.file.Trim()} failed{(go == 0 ? "" : $" on go {go}")}. {failMessage}";
            if (IsRetryLeft)
                throw new InvalidOperationException(message);

            Fail(message);
            return result;
        }
    }

    /// <summary>Runs another recipe and comes back with its result. With repeat_until it runs it again until that is true</summary>
    public class SequenceItemRecipe : SequenceItemSideRun
    {
        private const int DefaultMostGoes = 100;

        public SequenceItemRecipe(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params, SideRunner sideRunner)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params, sideRunner) { }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var result = string.IsNullOrWhiteSpace(sequenceItem.recipe.repeat_until)
                ? await RunSideRecipeAsync(model)
                : await RepeatSideRecipeAsync(cancelToken);

            ActionResult = result is IEnumerable<object> list && sequenceItem.take_only_n is int most
                ? list.Take(most).ToList()
                : result;
            TextResponse = ActionResult as string ?? Newtonsoft.Json.JsonConvert.SerializeObject(ActionResult, Newtonsoft.Json.Formatting.Indented);
            BytesResponse = SequenceItemStatic.GetBytes(TextResponse);

            await DoInlineSavesAsync(sequenceItem.recipe, ActionResult, BytesResponse, MakeScribanModel());
        }

        /// <summary>Each go has the last one's result as its model. Running out of goes fails this step without throwing, because that is when to give up, not something to retry</summary>
        /// <returns>The last go's result</returns>
        private async Task<object> RepeatSideRecipeAsync(CancellationToken cancelToken)
        {
            var settings = sequenceItem.recipe;
            var mostGoes = settings.max_repeats ?? DefaultMostGoes;
            var wait = TimeSpan.FromSeconds(settings.repeat_wait_seconds ?? 0);

            var goModel = model;
            for (var go = 1; ; go++)
            {
                goModel = ActionResult = await RunSideRecipeAsync(goModel, go);
                if (!IsItemSuccess)
                    return goModel;

                var untilModel = WithThisModel(MakeScribanModel());
                untilModel["repeat_no"] = go;
                if (IsTrue(nameof(settings.repeat_until), settings.repeat_until, untilModel))
                    return goModel;

                if (go >= mostGoes)
                {
                    Fail($"Still not true after {HtmlDetailsWriter.CountGoes(go)} of {settings.file.Trim()}\nrepeat_until: {settings.repeat_until.Trim()}\nThe last model: {Newtonsoft.Json.JsonConvert.SerializeObject(goModel)}");
                    return goModel;
                }

                await Task.Delay(wait, cancelToken);
            }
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
            await RunSideRecipeAsync(model);
            ActionResult = model;
        }
    }
}
