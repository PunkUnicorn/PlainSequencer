using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Draws a run as DOT notation, for Graphviz. It is an overview, so data and errors are cut short
    /// </summary>
    public class DotWriter
    {
        /// <summary>A check's error has its message on the third line</summary>
        private const int MostFailLines = 4;

        /// <summary>What the result is called in the notation</summary>
        internal const string ResultId = "result";

        private const string FailColour = "#c4122f";
        private const string BusyColour = "#a86400";
        private const string SkippedColour = "#5a6880";

        private readonly RunRecord run;
        private readonly SecretHider secrets;
        private readonly Dictionary<StepRecord, string> ids;
        private readonly StringBuilder dot = new StringBuilder();

        private DotWriter(RunRecord run, SecretHider secrets, bool isNumbered)
        {
            this.run = run;
            this.secrets = secrets;
            ids = run.Steps.Select((step, index) => (step, index)).ToDictionary(place => place.step, place => StepId(isNumbered ? place.step.Number : place.index + 1));
        }

        /// <param name="isNumbered">True to name steps by their <see cref="StepRecord.Number"/>, so that a step keeps its id while the run adds more.
        /// Otherwise it's by their place, which is the same every time a recipe runs</param>
        public static string Write(RunRecord run, SecretHider secrets, bool isNumbered = false) => new DotWriter(run, secrets, isNumbered).Write();

        /// <summary>What a file has until the run ends, which is all it ever has if the run is killed</summary>
        public static string WriteUnfinished(string name, SecretHider secrets)
        {
            var writer = new DotWriter(new RunRecord { Name = name }, secrets, false);
            writer.Line("digraph run {");
            writer.Line($"  graph [label={Quote(Lines(writer.Title, "This run didn't finish"))}, labelloc=t, fontname=\"Helvetica\"];");
            writer.Line("}");
            return writer.dot.ToString();
        }

        private string Title => string.IsNullOrWhiteSpace(run.Name) ? "PlainSequencer run" : Shorten(run.Name);

        private string Write()
        {
            var steps = run.Steps.Where(step => !step.IsInFailHole).ToArray();
            var drawn = DrawnSteps.Of(run);
            var failHole = drawn.Where(step => step.IsInFailHole).ToArray();

            Line("digraph run {");
            Line($"  graph [label={Quote(Heading(steps))}, labelloc=t, ordering=out, fontname=\"Helvetica\"];");
            Line("  node [shape=box, style=\"rounded,filled\", fillcolor=\"#edf1f7\", color=\"#0b57b0\", fontname=\"Helvetica\"];");
            Line("  edge [color=\"#5b6b85\", fontname=\"Helvetica\", fontsize=10];");
            Line("");

            foreach (var step in drawn.Where(step => !step.IsInFailHole))
                WriteStep(step, "  ");

            if (failHole.Any())
            {
                Line("");
                Line("  subgraph cluster_fail_hole {");
                Line("    label=\"Fail hole\"; labeljust=l; style=dashed;");
                foreach (var step in failHole)
                    WriteStep(step, "    ");
                Line("  }");
            }

            Line("");
            // An open arrow leaves the line for good. It can't be dashed, as that is for the fail hole
            foreach (var step in drawn.Where(step => DrawnSteps.Parent(step) is not null))
                Line($"  {Id(DrawnSteps.Parent(step))} -> {Id(step)} [label={ArrowLabel(step.ModelTitle ?? step.Model?.Title)}{(DrawnSteps.IsBesideLine(step) ? ", arrowhead=vee" : "")}];");

            foreach (var step in failHole.Where(step => DrawnSteps.CausedBy(step) is not null))
                Line($"  {Id(DrawnSteps.CausedBy(step))} -> {Id(step)} [style=dashed, color=\"{FailColour}\"];");

            WriteResult(steps);
            Line("}");

            return dot.ToString();
        }

        private string Heading(StepRecord[] steps)
        {
            var fails = steps.Count(step => step.IsFail);
            var took = HtmlWriter.Duration((run.Finished ?? DateTime.Now) - run.Started);
            var count = HtmlWriter.Count(steps.Length, "step");
            var leftOut = DrawnSteps.CountLeftOut(steps);

            return Lines(
                Title,
                run.IsShape ? $"The recipe's shape, before it runs. {count}{leftOut}"
                    : run.IsRunning ? HtmlDetailsWriter.RunningSummary(steps)
                    : run.IsStopped ? HtmlDetailsWriter.StoppedSummary(steps, took)
                    : run.IsSuccess ? $"Succeeded in {took}, after {count}{leftOut}" : $"Failed after {took}. {fails} of {count} failed{leftOut}",
                run.Error is null ? null : ShortenLines(run.Error));
        }

        private void WriteStep(StepRecord step, string indent)
        {
            if (step.Shape is { } shape)
            {
                Line($"{indent}{Id(step)} [label={Quote(Lines(
                    Shorten(HtmlDetailsWriter.ShownName(step)),
                    step.Kind,
                    step.SideRun is null ? null : Shorten(HtmlDetailsWriter.SideRunSummary(step.SideRun)),
                    shape.ForEach is null ? null : Shorten($"for each of {shape.ForEach}"),
                    shape.SkipIf is null ? null : Shorten($"skipped if {shape.SkipIf}"),
                    shape.RepeatUntil is null ? null : Shorten($"repeated until {shape.RepeatUntil}")))}];");
                return;
            }

            var item = step.PeerIndex > 0 ? $"{step.PeerIndex} of {step.PeerCount}, " : "";
            var tries = HtmlDetailsWriter.GoesAndTries(step);
            var doing = HtmlDetailsWriter.Doing(run, step);
            var took = step.IsSkipped ? "skipped" : HtmlWriter.Duration((step.Finished ?? run.Finished ?? DateTime.Now) - step.Started);

            var label = Lines(Shorten(HtmlDetailsWriter.ShownName(step)), doing is null ? $"{item}{step.Kind}{tries},{(step.IsStopped ? " stopped after" : "")} {took}" : $"{item}{step.Kind}, {doing}", step.SideRun is null ? null : Shorten(HtmlDetailsWriter.SideRunSummary(step.SideRun)), step.IsFail ? ShortenLines(step.FailMessage) : null);
            var colours = step.IsFail ? $", color=\"{FailColour}\", fillcolor=\"#fdeaec\", penwidth=2" : "";
            if (doing is not null && !step.IsFail)
                colours = $", class={HtmlDetailsWriter.DoingClass(run, step)}, color=\"{BusyColour}\", fillcolor=\"#fdf3e1\", penwidth=2{(step.RetryAt is null ? "" : ", style=\"rounded,filled,dashed\"")}";

            if (step.IsStopped)
                colours = $", class=stopped, color=\"{BusyColour}\", fillcolor=\"#ffffff\", style=\"rounded,filled,dashed\"";

            if (step.IsSkipped)
                colours = $", class=skipped, color=\"{SkippedColour}\", fontcolor=\"{SkippedColour}\", fillcolor=\"#ffffff\", style=\"rounded,filled,dashed\"";

            Line($"{indent}{Id(step)} [label={Quote(label)}{colours}];");
        }

        /// <summary>A run has one result, which every line of steps ends at</summary>
        private void WriteResult(StepRecord[] steps)
        {
            if (run.Result is null && !run.IsShape)
                return;

            Line("");
            Line($"  result [label={Quote(Lines("Result", run.IsShape ? null : Shorten(run.Result.Data.Title)))}, peripheries=2];");

            var parents = steps.Select(step => step.Parent).ToHashSet();
            foreach (var last in steps.Where(step => !parents.Contains(step)))
            {
                // The data is from the last step, even if the arrow has to come from one before it
                if (DrawnSteps.Nearest(last) is StepRecord from)
                    Line($"  {Id(from)} -> result [label={ArrowLabel(last.Result?.Title)}{(from.IsFail ? $", color=\"{FailColour}\"" : "")}];");
            }
        }

        /// <summary>Not its name, as a fan out has many steps with the same one</summary>
        private string Id(StepRecord step) => ids[step];

        /// <summary>What a step is called in the notation, from its number or its place in the run's steps, starting at 1</summary>
        internal static string StepId(int number) => $"step{number}";

        /// <summary>The space keeps it from touching the arrow</summary>
        private string ArrowLabel(string title) => Quote(title is null ? "" : $" {Shorten(title)}");

        /// <summary>Hidden first, as cutting it short could leave part of a secret</summary>
        private string Shorten(string text) => DataSnapshot.Shorten(secrets.Hide(text ?? ""));

        private string ShortenLines(string text)
            => Lines(secrets.Hide(text ?? "").Split('\n').Select(DataSnapshot.Shorten).Where(line => line.Length > 0).Take(MostFailLines).ToArray());

        private static string Lines(params string[] lines) => string.Join("\n", lines.Where(line => !string.IsNullOrEmpty(line)));

        /// <summary>Graphviz reads backslashes, and html's &amp;names;, even inside quotes</summary>
        private static string Quote(string text)
        {
            var escaped = text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("&", "&amp;").Replace("\n", "\\n");
            return $"\"{string.Concat(escaped.Where(letter => !char.IsControl(letter)))}\"";
        }

        private void Line(string text) => dot.Append(text).Append('\n');
    }
}
