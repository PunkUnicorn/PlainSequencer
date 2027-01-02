using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// What happened in a run. It is only facts, and how they look is up to what reads it, such as <see cref="SequenceDiagramWriter"/>, <see cref="HtmlWriter"/> and <see cref="DotWriter"/>
    /// </summary>
    public class RunRecord
    {
        private readonly List<StepRecord> started = new List<StepRecord>();
        private IReadOnlyList<StepRecord> steps;

        public string Name { get; set; }
        public string RunId { get; set; }
        public DateTime Started { get; set; }

        /// <summary>Goes up with every change</summary>
        internal int Version { get; set; }

        /// <summary>Null until it finishes</summary>
        public DateTime? Finished { get; set; }
        public bool IsRunning => Finished is null;
        public bool IsSuccess { get; set; }

        /// <summary>Someone stopped it partway, such as with Ctrl+C. Steps that had already failed are still failed</summary>
        public bool IsStopped { get; set; }

        /// <summary>It hasn't been run, and this is only the recipe's steps, for --draw-recipe. Every step then has a <see cref="StepRecord.Shape"/>, but no data</summary>
        public bool IsShape { get; init; }

        /// <summary>What stopped the whole run, rather than failing a step, or null</summary>
        public string Error { get; set; }

        /// <summary>
        /// As if they ran one at a time, whatever order they started in. So each step is followed by the fail hole's steps if it failed, then all that it led to,
        /// and the items of a fan out are in the list's order
        /// </summary>
        public IReadOnlyList<StepRecord> Steps => steps ??= PutInOrder();

        public void AddStep(StepRecord step)
        {
            started.Add(step);
            step.Number = started.Count;
            steps = null;
        }

        private IReadOnlyList<StepRecord> PutInOrder()
        {
            var stepsAfter = started.ToLookup(step => step.Parent ?? step.CausedBy);
            var retval = new List<StepRecord>();

            void Add(IEnumerable<StepRecord> steps)
            {
                foreach (var step in steps)
                {
                    retval.Add(step);
                    Add(stepsAfter[step].OrderBy(next => next.Parent is not null).ThenBy(next => next.PeerIndex));
                }
            }

            Add(stepsAfter[null].OrderBy(first => first.IsInFailHole).ThenBy(first => first.PeerIndex));
            return retval;
        }

        /// <summary>Null if there wasn't one, which includes a fail without is_output_after_failure</summary>
        public ResultRecord Result { get; set; }
    }

    public class ResultRecord
    {
        public DataSnapshot Data { get; init; }
        public StepRecord From { get; init; }
        public bool IsSuccess { get; init; }
    }

    public class StepRecord
    {
        /// <summary>The log's version when this last changed</summary>
        internal int Version { get; set; }

        /// <summary>The order it started in, from 1. Unlike its place in the run's steps, this never changes as more are added</summary>
        public int Number { get; internal set; }

        public string Name { get; init; }

        /// <summary>An emoji, or null</summary>
        public string Icon { get; init; }

        /// <summary>What the recipe calls it here instead of its name, or null. It can be long, and have secrets in it</summary>
        public string Title { get; init; }

        /// <summary>What the recipe calls the data it was given, or null. It can be long, and have secrets in it</summary>
        public string ModelTitle { get; init; }

        /// <summary>The recipe doesn't want it in the pictures. Whether it's drawn is up to <see cref="DrawnSteps"/></summary>
        public bool IsDisplayOff { get; init; }

        /// <summary>Its skip_if was true, so it did nothing, and passed on what it was given</summary>
        public bool IsSkipped { get; init; }

        /// <summary>Its section in the recipe, such as http</summary>
        public string Kind { get; init; }

        /// <summary>The step before it, or null</summary>
        public StepRecord Parent { get; init; }

        /// <summary>The failed step that the fail hole ran for, or null. Only the fail hole's first step has it, as the rest have a parent</summary>
        public StepRecord CausedBy { get; init; }

        /// <summary>Which item of a fan out it is, starting at 1, or 0 if it isn't in one</summary>
        public int PeerIndex { get; init; }
        public int PeerCount { get; init; }
        public bool IsInFailHole { get; init; }

        public DateTime Started { get; init; }

        /// <summary>Null until it finishes</summary>
        public DateTime? Finished { get; set; }

        /// <summary>When its next try starts, or null if it isn't waiting for one</summary>
        public DateTime? RetryAt { get; set; }

        /// <summary>It's waiting for a person to answer its question</summary>
        public bool IsAsking { get; set; }

        /// <summary>What it was given. Null if it hasn't been run</summary>
        public DataSnapshot Model { get; init; }

        /// <summary>Its result, even if it then failed. Null unless something is going to use it, to save the memory</summary>
        public DataSnapshot Result { get; set; }
        public Dictionary<string, DataSnapshot> NewVariables { get; } = new Dictionary<string, DataSnapshot>();

        public List<NoteRecord> Notes { get; } = new List<NoteRecord>();
        /// <summary>None unless something is going to use them, the same as the result</summary>
        public List<PictureRecord> Pictures { get; } = new List<PictureRecord>();
        /// <summary>With repeat_until, only those of the latest go</summary>
        public List<AttemptRecord> Attempts { get; } = new List<AttemptRecord>();

        /// <summary>The other recipe's run, if it's a recipe or fork step that has got that far. Otherwise null</summary>
        public SideRunRecord SideRun { get; set; }

        /// <summary>How many goes it has had so far, if it has repeat_until. Otherwise 0</summary>
        public int Go { get; set; }

        /// <summary>How many goes to keep everything about, before the latest. More would make the web pages very big, as each is a whole page in a frame</summary>
        internal const int MostEarlierGoes = 2;

        /// <summary>If the other recipe is repeated, the last few goes before <see cref="SideRun"/>, in order. All of them have finished</summary>
        public List<SideRunRecord> EarlierGoes { get; } = new List<SideRunRecord>();

        /// <summary>What the recipe says about it, if this is only the recipe's shape. Otherwise null</summary>
        public ShapeRecord Shape { get; init; }

        /// <summary>It went off on its own trail, and the steps after it carried on from the one before. Whether it's drawn that way is up to <see cref="DrawnSteps"/></summary>
        public bool IsFork { get; init; }

        public bool IsFail { get; set; }

        /// <summary>It was partway through when the run was stopped, so it neither succeeded nor failed</summary>
        public bool IsStopped { get; set; }
        public string FailMessage { get; set; }
    }

    /// <summary>A run of another recipe, as part of a step</summary>
    public class SideRunRecord
    {
        public SideRunRecord(string file, RunRecord run, string livePath = null, int go = 0) => (File, Run, LivePath, Go) = (file, run, livePath, go);

        /// <summary>Which go this is, starting at 1, if the step is repeating it. Otherwise 0</summary>
        public int Go { get; }

        /// <summary>Where to watch it while it runs, on the same site as the main run's --live page, or null</summary>
        public string LivePath { get; }

        /// <summary>As it is in the step's settings</summary>
        public string File { get; }

        /// <summary>Only read it once <see cref="IsFinished"/>, as until then it can change at any time</summary>
        public RunRecord Run { get; }
        public bool IsFinished { get; set; }
    }

    /// <param name="Go">Which go it's from, if the step has repeat_until. Otherwise 0</param>
    public record NoteRecord(SequenceProgressLogLevel Level, string Text, int Go = 0);

    /// <param name="Go">Which go it's from, if the step has repeat_until. Otherwise 0</param>
    /// <param name="Image">Null if there is a problem instead</param>
    /// <param name="Problem">Why it can't be shown, or null</param>
    public record PictureRecord(string Name, ImageData Image, string Problem, int Go = 0);

    /// <param name="FailMessage">Null if it succeeded</param>
    public record AttemptRecord(DateTime Started, DateTime Finished, string FailMessage);
}
