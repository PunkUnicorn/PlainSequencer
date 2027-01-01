using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    public class SequenceItemCheckException : Exception
    {
        public SequenceItemCheckException(SequenceItem check, SequenceItemCheck checker, object scribanModel)
            : base($"Failed check: '{check.name}'\nWith pass template: '{check.check.pass_template}'\nFail message: {check.check.FailMessage(scribanModel)}")
        {
            SequenceItem = check;
            Checker = checker;
        }

        public SequenceItem SequenceItem { get; }
        public SequenceItemCheck Checker { get; }
    }

    public class SequenceItemCheck : SequenceItemAbstract
    {
        public SequenceItemCheck(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var scribanModel = MakeScribanModel();

            var isPass = sequenceItem.check.IsPass(scribanModel);
            TextResponse = isPass.ToString();
            BytesResponse = GetBytes(TextResponse);
            ActionResult = model;

            var modelText = JsonConvert.SerializeObject(model, Formatting.Indented);
            if (isPass)
            {
                logProgress.Progress(this, $"Passed.", SequenceProgressLogLevel.Brief);
                logProgress.Progress(this, $"With template:\n{sequenceItem.check.pass_template}\nWith model:\n{modelText}", SequenceProgressLogLevel.Diagnostic);
            }
            else
            {
                var checkException = new SequenceItemCheckException(sequenceItem, this, scribanModel);
                if (IsRetryLeft)
                    throw checkException;

                // Doesn't throw, so that a failed check still saves
                Fail(checkException);
            }

            await DoInlineSavesAsync(sequenceItem.check, ActionResult, GetBytes(modelText), scribanModel);
        }
    }
}
