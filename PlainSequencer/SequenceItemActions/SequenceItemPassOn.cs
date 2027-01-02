using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemSupport;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>A step with no kind. Its fan out and new_variables are done as they are for any step, so all that's left is to pass on its model</summary>
    public class SequenceItemPassOn : SequenceItemAbstract
    {
        public SequenceItemPassOn(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override Task AttemptAsync(CancellationToken cancelToken)
        {
            ActionResult = model;
            return Task.CompletedTask;
        }
    }
}
