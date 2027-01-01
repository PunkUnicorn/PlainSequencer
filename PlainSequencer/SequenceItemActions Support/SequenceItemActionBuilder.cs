using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using System;
using System.Linq;

namespace PlainSequencer.SequenceItemSupport
{
    public class SequenceItemActionBuilder : ISequenceItemActionBuilder
    {
        private object model;
        private SequenceItem sequenceItem;
        private ISequenceItemActionHierarchy parent;
        private SequenceItemAbstract causedBy;
        private SequenceItem[] nextItems;
        private readonly ISequenceItemActionFactory sequenceItemActionFactory;
        private int peerIndex;
        private int peerCount;

        public SequenceItemActionBuilder(ISequenceItemActionFactory sequenceItemActionFactory) => this.sequenceItemActionFactory = sequenceItemActionFactory;

        public ISequenceItemAction Build()
        {
            var @params = new SequenceItemCreateParams 
            {
                Model = model,
                Parent = parent,
                CausedBy = causedBy,
                NextSequenceItems = nextItems,
                SequenceItem = sequenceItem,
                PeerIndex = peerIndex,
                PeerCount = peerCount
            };

            return sequenceItemActionFactory.ResolveSequenceItemAction(sequenceItem, @params);
        }

        public ISequenceItemActionBuilder WithThisSequenceItem(SequenceItem sequenceItem)
        {
            this.sequenceItem = sequenceItem;
            return this;
        }

        public ISequenceItemActionBuilder WithAncestory(ISequenceItemActionHierarchy parent)
        {
            this.parent = parent;
            return this;
        }

        public ISequenceItemActionBuilder WithCausedBy(SequenceItemAbstract failedStep)
        {
            this.causedBy = failedStep;
            return this;
        }

        public ISequenceItemActionBuilder WithNextSequenceItemsAs(SequenceItem[] nextItems)
        {
            this.nextItems = nextItems?.ToArray() ?? Array.Empty<SequenceItem>();
            return this;
        }

        public ISequenceItemActionBuilder WithThisResponseModel(object model)
        {
            this.model = model;
            return this;
        }

        public ISequenceItemActionBuilder WithThisPeerIndex(int index, int count)
        {
            this.peerIndex = index;
            this.peerCount = count;
            return this;
        }
    }
}
