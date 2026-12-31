using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;

namespace PlainSequencer.SequenceItemSupport
{
    /// <summary>What a step is made from</summary>
    public class SequenceItemCreateParams
    {
        public ISequenceItemActionHierarchy Parent { get; set; }
        public SequenceItem[] NextSequenceItems { get; set; }
        public SequenceItem SequenceItem { get; set; }
        public int PeerIndex { get; set; }
        public int PeerCount { get; set; }
        public object Model { get; set; }
    }
}
