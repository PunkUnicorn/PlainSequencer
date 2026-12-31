using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    public class SequenceItemTransform : SequenceItemAbstract
    {
        public SequenceItemTransform(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var transform = sequenceItem.transform;

            logProgress.Progress(this, $"Transforming model...", SequenceProgressLogLevel.Brief);
            logProgress.Progress(this, $"Transforming:\n{transform.new_model_template}", SequenceProgressLogLevel.Diagnostic);

            var scribanModel = MakeScribanModel();

            TextResponse = ScribanUtil.ScribanParse(transform.new_model_template, scribanModel);
            BytesResponse = GetBytes(TextResponse);
            logProgress.Progress(this, $"Transformed to:\n{TextResponse}", SequenceProgressLogLevel.Diagnostic);

            ActionResult = transform.is_new_model_plain_text
                ? TextResponse
                : GetResponseItems(logProgress, this, TextResponse);

            await DoInlineSavesAsync(transform, ActionResult, BytesResponse, scribanModel);
        }
    }
}
