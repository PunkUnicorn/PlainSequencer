using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;

namespace PlainSequencer.SequenceItemSupport
{
    /// <summary>What a step is made from</summary>
    public class SequenceItemCreateParams
    {
        public ISequenceItemActionHierarchy Parent { get; set; }
        /// <summary>For the fail hole's first step, the step that failed</summary>
        public SequenceItemAbstract CausedBy { get; set; }
        public SequenceItem[] NextSequenceItems { get; set; }
        public SequenceItem SequenceItem { get; set; }
        public int PeerIndex { get; set; }
        public int PeerCount { get; set; }
        public object Model { get; set; }
    }
}
