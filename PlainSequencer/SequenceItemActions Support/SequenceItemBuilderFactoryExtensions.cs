using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using System.Collections.Generic;

namespace PlainSequencer.SequenceItemSupport
{
    public static class SequenceItemBuilderFactoryExtensions
    {
        /// <summary>Makes the next step, or a fan out of it, and adds it to its parent's children</summary>
        /// <returns>Null if it is a fan out with nothing to fan out</returns>
        public static ISequenceItemRunnable Fetch(this ISequenceItemActionBuilderFactory builderFactory, ISequenceItemActionHierarchy parent, object model, SequenceItem thisItem, SequenceItem[] nextItems)
        {
            var builder = builderFactory.ResolveSequenceItemActionBuilder()
                .WithThisSequenceItem(thisItem)
                .WithAncestory(parent)
                .WithNextSequenceItemsAs(nextItems)
                .WithThisPeerIndex(0);

            if (thisItem.is_model_array)
            {
                var fanOut = CompositeSequenceItemAction.FanOutBuildFrom(builder, model as IEnumerable<object> ?? new[] { model });
                foreach (var step in fanOut?.Steps ?? new List<ISequenceItemAction>())
                    parent?.Children.Add((ISequenceItemActionHierarchy)step);

                return fanOut;
            }

            var actionItem = builder
                .WithThisResponseModel(model)
                .Build();

            parent?.Children.Add((ISequenceItemActionHierarchy)actionItem);
            return actionItem;
        }
    }
}
