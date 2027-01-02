using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    public class SequenceItemSave : SequenceItemAbstract
    {
        public SequenceItemSave(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var save = sequenceItem.save;

            logProgress.Progress(this, $"Saving model...", SequenceProgressLogLevel.Brief);

            logProgress.Progress(this, $"Save content template:\n{save.content_template ?? "{{model}}"}\nfilename template:{save.filename}", SequenceProgressLogLevel.Diagnostic);

            var scribanModel = MakeScribanModel();

            // Without a template, a save step is of what it was given. Data is json, the same as in a save inside another step
            TextResponse = save.content_template is not null ? ScribanUtil.ScribanParse(save.content_template, scribanModel)
                : model is null ? ""
                : model as string ?? JsonConvert.SerializeObject(model, Formatting.Indented);
            BytesResponse = GetBytes(TextResponse);

            var filename = await SaveAsync(save, TextResponse, BytesResponse, scribanModel);

            logProgress.Progress(this, $"Saved {filename}", SequenceProgressLogLevel.Diagnostic);

            ActionResult = model;
        }
    }
}
