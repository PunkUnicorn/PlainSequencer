using System;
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

        private readonly RunRecord run;
        private readonly SecretHider secrets;
        private readonly StringBuilder dot = new StringBuilder();

        private DotWriter(RunRecord run, SecretHider secrets)
        {
            this.run = run;
            this.secrets = secrets;
        }

        public static string Write(RunRecord run, SecretHider secrets) => new DotWriter(run, secrets).Write();

        private string Write()
        {
            var steps = run.Steps.Where(step => !step.IsInFailHole).ToArray();
            var failHole = run.Steps.Where(step => step.IsInFailHole).ToArray();

            Line("digraph run {");
            Line($"  graph [label={Quote(Heading(steps))}, labelloc=t, ordering=out, fontname=\"Helvetica\"];");
            Line("  node [shape=box, style=\"rounded,filled\", fillcolor=\"#edf1f7\", color=\"#0b57b0\", fontname=\"Helvetica\"];");
            Line("  edge [color=\"#5b6b85\", fontname=\"Helvetica\", fontsize=10];");
            Line("");

            foreach (var step in steps)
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
            foreach (var step in run.Steps.Where(step => step.Parent is not null))
                Line($"  {Id(step.Parent)} -> {Id(step)} [label={ArrowLabel(step.Model)}];");

            foreach (var step in failHole.Where(step => step.Parent is null))
                if (FindCause(step) is StepRecord cause)
                    Line($"  {Id(cause)} -> {Id(step)} [style=dashed, color=\"{FailColour}\"];");

            WriteResult(steps);
            Line("}");

            return dot.ToString();
        }

        private string Heading(StepRecord[] steps)
        {
            var fails = steps.Count(step => step.IsFail);
            var took = HtmlWriter.Duration(run.Finished - run.Started);
            var count = HtmlWriter.Count(steps.Length, "step");

            return Lines(
                string.IsNullOrWhiteSpace(run.Name) ? "PlainSequencer run" : Shorten(run.Name),
                run.IsSuccess ? $"Succeeded in {took}, after {count}" : $"Failed after {took}. {fails} of {count} failed",
                run.Error is null ? null : ShortenLines(run.Error));
        }

        private void WriteStep(StepRecord step, string indent)
        {
            var item = step.PeerIndex > 0 ? $"{step.PeerIndex} of {step.PeerCount}, " : "";
            var tries = step.Attempts.Count > 1 ? $", {step.Attempts.Count} tries" : "";
            var took = HtmlWriter.Duration((step.Finished ?? run.Finished) - step.Started);

            var label = Lines(Shorten(step.Name), $"{item}{step.Kind}{tries}, {took}", step.IsFail ? ShortenLines(step.FailMessage) : null);
            var colours = step.IsFail ? $", color=\"{FailColour}\", fillcolor=\"#fdeaec\", penwidth=2" : "";

            Line($"{indent}{Id(step)} [label={Quote(label)}{colours}];");
        }

        /// <summary>A run has one result, which every line of steps ends at</summary>
        private void WriteResult(StepRecord[] steps)
        {
            if (run.Result is null)
                return;

            Line("");
            Line($"  result [label={Quote(Lines("Result", Title(run.Result.Data)))}, peripheries=2];");

            var parents = steps.Select(step => step.Parent).ToHashSet();
            foreach (var last in steps.Where(step => !parents.Contains(step)))
                Line($"  {Id(last)} -> result [label={ArrowLabel(last.Result)}{(last.IsFail ? $", color=\"{FailColour}\"" : "")}];");
        }

        /// <summary>The fail hole runs as soon as a step fails, so it was the last one to fail before this</summary>
        private StepRecord FindCause(StepRecord failHoleStep)
            => run.Steps.TakeWhile(step => step != failHoleStep).LastOrDefault(step => step.IsFail && !step.IsInFailHole);

        /// <summary>Not its name, as a fan out has many steps with the same one</summary>
        private string Id(StepRecord step) => StepId(run.Steps.IndexOf(step));

        /// <summary>What a step is called in the notation, from its place in the run's steps</summary>
        internal static string StepId(int index) => $"step{index + 1}";

        /// <summary>The space keeps it from touching the arrow</summary>
        private string ArrowLabel(DataSnapshot data) => Quote(data is null ? "" : $" {Title(data)}");

        private string Title(DataSnapshot data) => Shorten(data.Title);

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
