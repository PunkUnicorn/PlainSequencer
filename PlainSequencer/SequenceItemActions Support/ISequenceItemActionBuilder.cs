using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;

namespace PlainSequencer.SequenceItemSupport
{
    public interface ISequenceItemActionBuilder
    {
        ISequenceItemActionBuilder WithThisSequenceItem(SequenceItem sequenceItem);

        ISequenceItemActionBuilder WithAncestory(ISequenceItemActionHierarchy parent);

        ISequenceItemActionBuilder WithNextSequenceItemsAs(SequenceItem[] nextItems);

        ISequenceItemActionBuilder WithThisResponseModel(object model);

        ISequenceItemActionBuilder WithThisPeerIndex(int index);

        /// <summary>Makes a step. The builder can then be changed and used again, without affecting the steps it has made</summary>
        ISequenceItemAction Build();
    }
}
