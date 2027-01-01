using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using System.Linq;

namespace PlainSequencer.SequenceItemSupport
{
    public static class SequenceItemBuilderFactoryExtensions
    {
        /// <summary>Makes the next step, or a fan out of it, and adds it to its parent's children</summary>
        public static ISequenceItemRunnable Fetch(this ISequenceItemActionBuilderFactory builderFactory, ISequenceItemActionHierarchy parent, object model, SequenceItem thisItem, SequenceItem[] nextItems)
        {
            var builder = builderFactory.ResolveSequenceItemActionBuilder()
                .WithThisSequenceItem(thisItem)
                .WithAncestory(parent)
                .WithNextSequenceItemsAs(nextItems)
                .WithThisPeerIndex(0, 0)
                .WithThisResponseModel(model);

            var step = builder.Build();

            // If it can't fan out, the step itself runs instead, only to fail and say why
            if (thisItem.IsFanOut() && ((SequenceItemAbstract)step).FindFanOutModels() is { } models)
            {
                var fanOut = CompositeSequenceItemAction.FanOutBuildFrom(builder, models);
                parent?.AddChildren(fanOut.Steps.Cast<ISequenceItemActionHierarchy>());
                return fanOut;
            }

            parent?.AddChildren(new[] { (ISequenceItemActionHierarchy)step });
            return step;
        }
    }
}
