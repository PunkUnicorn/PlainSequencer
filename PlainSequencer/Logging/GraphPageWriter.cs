using System;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Draws a run as an interactive graph, in a web page that needs nothing else. The page draws <see cref="DotWriter"/>'s notation itself, in the browser that opens it. How it looks is in GraphPage.html
    /// </summary>
    public class GraphPageWriter : HtmlDetailsWriter
    {
        private GraphPageWriter(RunRecord run, SecretHider secrets) : base(run, secrets) { }

        /// <param name="dot">Already has its secrets hidden</param>
        public static string Write(RunRecord run, SecretHider secrets, string dot) => new GraphPageWriter(run, secrets).Write(dot);

        /// <summary>The run's data is only ever put in the page as encoded html, never in a script, so that it can't become part of one</summary>
        private string Write(string dot)
        {
            var page = ReadResource("PlainSequencer.Logging.GraphPage.html").Split(new[] { "<!--title-->", "<!--heading-->", "<!--details-->", "<!--dot-->", "<!--licences-->", "<!--d3-->", "<!--d3-graphviz-->" }, StringSplitOptions.None);

            WriteHeading();
            var heading = html.ToString();
            html.Clear();

            for (var index = 0; index < run.Steps.Count; index++)
                WriteStep(run.Steps[index], DotWriter.StepId(index + 1));

            if (run.Result is not null)
            {
                html.Append($"<section id=\"about-{DotWriter.ResultId}\" hidden><h2 tabindex=\"-1\">Result</h2>");
                WriteResultDetails();
                html.Append("</section>");
            }

            return string.Concat(
                page[0], Encode(Hide(Title)),
                page[1], heading,
                page[2], html,
                page[3], Encode(dot),
                page[4], ReadLibrary("LICENSES.txt"),
                page[5], ReadLibrary("d3.min.js"),
                page[6], ReadLibrary("d3-graphviz.min.js"),
                page[7]);
        }

        private void WriteStep(StepRecord step, string id)
        {
            var item = step.PeerIndex > 0 ? $"{step.PeerIndex} of {step.PeerCount}, " : "";
            var took = Duration((step.Finished ?? finished) - step.Started);
            var about = Doing(run, step) is string doing ? $", {doing}" : $"{Tries(step)}, {took}";
            var cssClass = step.IsFail ? "failed" : DoingClass(run, step);
            var failHole = step.IsInFailHole ? ", in the fail hole" : "";

            html.Append($"<section id=\"about-{id}\"{(cssClass is null ? "" : $" class=\"{cssClass}\"")} hidden><h2 tabindex=\"-1\">{Encode(Hide(step.Name))}</h2>");
            html.Append($"<p class=\"when\">{item}{Encode(step.Kind)}{about}{failHole}</p>");
            WriteStepDetails(step);
            html.Append("</section>");
        }

        private static string ReadLibrary(string name) => ReadResource($"PlainSequencer.Graphs.d3-graphviz.{name}");
    }
}
