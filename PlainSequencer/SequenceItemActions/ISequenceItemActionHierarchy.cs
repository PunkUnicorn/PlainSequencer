using PlainSequencer.Script;
using System;
using System.Collections.Generic;

namespace PlainSequencer.SequenceItemActions
{
    public interface ISequenceItemActionHierarchy
    {
        string Name { get; }

        SequenceItem SequenceItem { get; }

        ISequenceItemActionHierarchy Parent { get; set; }

        List<ISequenceItemActionHierarchy> Children { get; }

        SequenceItem[] NextSequenceItems { get; }

        ISequenceItemActionHierarchy[] GetParents();

        /// <summary>Which item of a fan out this is, starting at 1, or 0 if it isn't in one</summary>
        int PeerIndex { get; }

        /// <summary>How many items the fan out has, or 0 if it isn't in one</summary>
        int PeerCount { get; }

        string FullAncestryName { get; }

        string FullAncestryWithPeerName { get; }

        string FullAncestryWithPeerWithRetryName { get; }
    }
}