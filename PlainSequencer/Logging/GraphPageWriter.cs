using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Draws a run as an interactive graph, in a web page that needs nothing else. The page draws <see cref="DotWriter"/>'s notation itself, in the browser that opens it. How it looks is in GraphPage.html.
    /// The --live page is the same one, but it starts empty and is sent updates as the run goes on
    /// </summary>
    public class GraphPageWriter : HtmlDetailsWriter
    {
        private GraphPageWriter(RunRecord run, SecretHider secrets) : base(run, secrets) { }

        /// <param name="dot">Already has its secrets hidden</param>
        public static string Write(RunRecord run, SecretHider secrets, string dot) => new GraphPageWriter(run, secrets).Write(dot);

        /// <summary>What has changed since an update. The notation is always all of it</summary>
        /// <param name="Details">The html about each step that has changed, by its id in the notation</param>
        public record Update(int Version, string Heading, string Dot, IReadOnlyDictionary<string, string> Details, bool IsFinished);

        /// <param name="address">The page's path, which the others it asks for start with</param>
        public static string WriteLive(RunRecord run, SecretHider secrets, string address)
        {
            var writer = new GraphPageWriter(run, secrets);
            return writer.FillPage(" connect-src 'self';", $" data-live=\"{Encode(address)}\"", "", "", "");
        }

        /// <param name="version">The version of the last update, or -1 for everything</param>
        public static Update WriteUpdate(RunRecord run, SecretHider secrets, int version)
        {
            var writer = new GraphPageWriter(run, secrets);
            var details = DrawnSteps.Of(run).Where(step => step.Version > version)
                .ToDictionary(step => DotWriter.StepId(step.Number), step => writer.Take(() => writer.WriteStep(step, DotWriter.StepId(step.Number))));

            if (run.Result is not null)
                details[DotWriter.ResultId] = writer.Take(writer.WriteResult);

            return new Update(run.Version, writer.Take(writer.WriteHeading), DotWriter.Write(run, secrets, isNumbered: true), details, !run.IsRunning);
        }

        private string Take(Action write)
        {
            html.Clear();
            write();
            return html.ToString();
        }

        /// <summary>The run's data is only ever put in the page as encoded html, never in a script, so that it can't become part of one</summary>
        private string Write(string dot)
        {
            var heading = Take(WriteHeading);
            html.Clear();

            // By its place in all of the steps, drawn or not, the same as in the notation
            for (var index = 0; index < run.Steps.Count; index++)
            {
                if (DrawnSteps.IsDrawn(run.Steps[index]))
                    WriteStep(run.Steps[index], DotWriter.StepId(index + 1));
            }

            // The notation has one too
            if (run.Result is not null || run.IsShape)
                WriteResult();

            return FillPage("", "", heading, html.ToString(), Encode(dot));
        }

        private string FillPage(string canConnect, string live, string heading, string details, string dot)
        {
            var page = ReadResource("PlainSequencer.Logging.GraphPage.html").Split(new[] { "<!--can-connect-->", "<!--title-->", "<!--live-->", "<!--heading-->", "<!--details-->", "<!--dot-->", "<!--licences-->", "<!--d3-->", "<!--d3-graphviz-->" }, StringSplitOptions.None);

            return string.Concat(
                page[0], canConnect,
                page[1], Encode(Hide(Title)),
                page[2], live,
                page[3], heading,
                page[4], details,
                page[5], dot,
                page[6], ReadLibrary("LICENSES.txt"),
                page[7], ReadLibrary("d3.min.js"),
                page[8], ReadLibrary("d3-graphviz.min.js"),
                page[9]);
        }

        private void WriteResult()
        {
            html.Append($"<section id=\"about-{DotWriter.ResultId}\" hidden><h2 tabindex=\"-1\">Result</h2>");
            WriteResultDetails();
            html.Append("</section>");
        }

        private void WriteStep(StepRecord step, string id)
        {
            var item = step.PeerIndex > 0 ? $"{step.PeerIndex} of {step.PeerCount}, " : "";
            var took = step.IsSkipped ? "skipped" : Duration((step.Finished ?? finished) - step.Started);
            var about = run.IsShape ? (step.Shape.ForEach is string forEach ? $", for each of {Encode(DataSnapshot.Shorten(Hide(forEach)))}" : "") + Conditions(step)
                : Doing(run, step) is string doing ? $", {doing}" : $"{GoesAndTries(step)}, {took}";
            var cssClass = step.IsFail ? "failed" : DoingClass(run, step);
            var side = step.SideRun is null ? "" : $", {Encode(DataSnapshot.Shorten(Hide(SideRunSummary(step.SideRun))))}";
            var failHole = step.IsInFailHole ? ", in the fail hole" : "";

            html.Append($"<section id=\"about-{id}\"{(cssClass is null ? "" : $" class=\"{cssClass}\"")} hidden><h2 tabindex=\"-1\">{EncodedName(step)}</h2>");
            html.Append($"<p class=\"when\">{NameIfTitled(step)}{item}{Encode(step.Kind)}{side}{about}{failHole}</p>");
            WriteStepDetails(step);
            html.Append("</section>");
        }

        private static string ReadLibrary(string name) => ReadResource($"PlainSequencer.Graphs.d3-graphviz.{name}");
    }
}
