using Autofac;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;

namespace PlainSequencer.Autofac
{
    public class AutofacSequenceItemActionFactory : ISequenceItemActionFactory
    {
        private readonly ILifetimeScope scope;

        public AutofacSequenceItemActionFactory(ILifetimeScope scope)
        {
            this.scope = scope;
        }

        public ISequenceItemAction ResolveSequenceItemAction(SequenceItem sequenceItem, SequenceItemCreateParams @params)
            => (ISequenceItemAction)scope.Resolve(StepType.Of(sequenceItem).StepClass, new NamedParameter("params", @params));
    }
}
