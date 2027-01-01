using PlainSequencer.Recipe;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    public interface ISequenceItemAction : ISequenceItemRunnable
    {
        delegate Task AddToFailHoleAsync(SequenceItemAbstract sequenceItemAbstract, IDictionary<string, object> scribanModel, CancellationToken cancellationToken);

        SequenceItem SequenceItem { get; }

        object Model { get; }

        string SequenceDiagramNotation { get; }

        string SequenceDiagramKey { get; }

        // Other ways to draw a run:
        // https://graphviz.org/Gallery/directed/git.html
        // https://graphviz.org/Gallery/neato/ER.html
        // https://graphviz.org/Gallery/twopi/happiness.html

        DateTime Started { get; }

        DateTime Finished { get; }
    }
}
