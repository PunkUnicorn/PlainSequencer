using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;

namespace PlainSequencer.SequenceItemSupport
{
    public interface ISequenceItemActionBuilder
    {
        ISequenceItemActionBuilder WithThisSequenceItem(SequenceItem sequenceItem);

        ISequenceItemActionBuilder WithAncestory(ISequenceItemActionHierarchy parent);

        /// <param name="failedStep">What the fail hole is for, if this is its first step, or else null</param>
        ISequenceItemActionBuilder WithCausedBy(SequenceItemAbstract failedStep);

        ISequenceItemActionBuilder WithNextSequenceItemsAs(SequenceItem[] nextItems);

        ISequenceItemActionBuilder WithThisResponseModel(object model);

        /// <param name="index">Which item of a fan out this is, starting at 1, or 0 if it isn't in one</param>
        /// <param name="count">How many items the fan out has, or 0</param>
        ISequenceItemActionBuilder WithThisPeerIndex(int index, int count);

        /// <summary>Makes a step. The builder can then be changed and used again, without affecting the steps it has made</summary>
        ISequenceItemAction Build();
    }
}
