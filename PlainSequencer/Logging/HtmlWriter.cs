using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Draws a run as a web page, in one file that needs nothing else. How it looks is in HtmlPage.html
    /// </summary>
    public class HtmlWriter
    {
        /// <summary>More than this of any one thing is left out, with a note to say so, as browsers struggle with very big pages</summary>
        private const int MostCharacters = 200_000;

        private const int MostTryCharacters = 500;

        /// <summary>A fan out with more items than this starts with them closed, except for any that failed</summary>
        private const int MostOpenItems = 3;

        private const int LineColours = 6;

        private readonly RunRecord run;
        private readonly SecretHider secrets;
        private readonly ILookup<StepRecord, StepRecord> nextSteps;
        private readonly HashSet<StepRecord> leadToFail = new HashSet<StepRecord>();
        private readonly StringBuilder html = new StringBuilder();
        private int lastColour;

        private HtmlWriter(RunRecord run, SecretHider secrets)
        {
            this.run = run;
            this.secrets = secrets;
            nextSteps = run.Steps.ToLookup(step => step.Parent);

            foreach (var fail in run.Steps.Where(step => step.IsFail))
                for (var step = fail; step is not null && leadToFail.Add(step); step = step.Parent) ;
        }

        public static string Write(RunRecord run, SecretHider secrets) => new HtmlWriter(run, secrets).Write();

        private string Write()
        {
            using var stream = typeof(HtmlWriter).Assembly.GetManifestResourceStream("PlainSequencer.Logging.HtmlPage.html");
            using var reader = new StreamReader(stream);
            var page = reader.ReadToEnd().Split(new[] { "<!--title-->", "<!--body-->" }, StringSplitOptions.None);

            WriteHeading();
            WriteLines(run.Steps.Where(step => step.Parent is null && !step.IsInFailHole).ToArray(), isMain: true);

            var failHole = run.Steps.Where(step => step.Parent is null && step.IsInFailHole).ToArray();
            if (failHole.Any())
            {
                html.Append("<h2>Fail hole</h2>");
                foreach (var first in FailHoleRuns(failHole))
                    WriteLines(first, isMain: false);
            }

            return page[0] + Encode(Title) + page[1] + html + page[2];
        }

        private string Title => string.IsNullOrWhiteSpace(run.Name) ? "PlainSequencer run" : run.Name;

        private void WriteHeading()
        {
            var steps = run.Steps.Where(step => !step.IsInFailHole).ToArray();
            var fails = steps.Count(step => step.IsFail);
            var took = Duration(run.Finished - run.Started);

            html.Append($"<h1>{Encode(Title)}</h1>");
            html.Append(run.IsSuccess
                ? $"<p class=\"outcome\">Succeeded in {took}, after {Count(steps.Length, "step")}</p>"
                : $"<p class=\"outcome\"><span class=\"fail-text\">Failed</span> after {took}. {fails} of {Count(steps.Length, "step")} failed</p>");
            html.Append($"<p class=\"when\">Run {Encode(run.RunId)}, started {run.Started.ToString("d MMMM yyyy 'at' HH:mm:ss", CultureInfo.InvariantCulture)}</p>");

            if (run.Error is not null)
                WriteText("What stopped it", run.Error, "error");

            html.Append("<div class=\"tools\"><button type=\"button\" id=\"open\">Open all</button><button type=\"button\" id=\"close\">Close all</button>");
            if (run.Steps.Any(step => step.IsFail))
                html.Append("<button type=\"button\" id=\"fail\">Show next fail</button>");
            html.Append("</div>");
        }

        /// <summary>The fail hole runs once for each fail, and each of those can be a fan out</summary>
        private static IEnumerable<StepRecord[]> FailHoleRuns(StepRecord[] firstSteps)
        {
            var current = new List<StepRecord>();
            foreach (var step in firstSteps)
            {
                if (current.Any() && step.PeerIndex <= 1)
                {
                    yield return current.ToArray();
                    current.Clear();
                }
                current.Add(step);
            }
            yield return current.ToArray();
        }

        private void WriteLines(StepRecord[] firstSteps, bool isMain)
        {
            html.Append("<ol class=\"line first\" style=\"--colour: var(--line-0)\">");
            WriteSteps(firstSteps);

            if (isMain)
                WriteResult();
            html.Append("</ol>");
        }

        /// <summary>Follows a line until it ends, or splits</summary>
        private void WriteSteps(StepRecord[] steps)
        {
            while (steps.Any())
            {
                if (steps[0].PeerIndex > 0)
                {
                    WriteFanOut(steps);
                    return;
                }

                WriteStep(steps[0]);
                steps = nextSteps[steps[0]].ToArray();
            }
        }

        private void WriteFanOut(StepRecord[] items)
        {
            html.Append($"<li class=\"split\"><p>Once for each of {Count(items[0].PeerCount, "item")}</p>");
            foreach (var item in items)
            {
                var isFail = leadToFail.Contains(item);
                var colour = lastColour = lastColour % (LineColours - 1) + 1;

                html.Append($"<details class=\"item\" style=\"--colour: var(--line-{colour})\"{(isFail || items.Length <= MostOpenItems ? " open" : "")}>");
                html.Append($"<summary><span class=\"name\"><b>{item.PeerIndex} of {item.PeerCount}</b><span>{Encode(DataSnapshot.Shorten(Hide(item.Model.Title)))}</span></span>");
                html.Append(isFail ? "<span class=\"fail-text\">Failed</span></summary>" : "</summary>");
                html.Append("<ol class=\"line\">");
                WriteStep(item);
                WriteSteps(nextSteps[item].ToArray());
                html.Append("</ol></details>");
            }
            html.Append("</li>");
        }

        private void WriteStep(StepRecord step)
        {
            var finished = step.Finished ?? run.Finished;
            var fail = step.IsFail ? $"<span class=\"fail-text\">{Encode(DataSnapshot.Shorten(DataSnapshot.FirstLine(Hide(step.FailMessage ?? ""))))}</span>" : "";

            html.Append($"<li class=\"stop{(step.IsFail ? " failed" : "")}\"><details><summary>");
            html.Append($"<span class=\"name\"><b>{Encode(Hide(step.Name))}</b><span>{Encode(step.Kind)}{Tries(step)}</span>{fail}</span>");
            html.Append($"<span class=\"time\">{Duration(finished - step.Started)}</span>{TimeSpanBar(step.Started, finished)}</summary><div class=\"inside\">");

            if (step.IsFail)
                WriteText("Why it failed", step.FailMessage, "error");

            WriteTries(step);
            WriteData("Given", step.Model);

            if (step.Notes.Any())
                WriteText("What it did", string.Join("\n", step.Notes.Select(note => note.Text.Trim('\r', '\n'))));

            foreach (var picture in step.Pictures)
            {
                var name = Encode(Hide(picture.Name));
                html.Append($"<h3>{name}</h3><img alt=\"{name}\" src=\"data:image/png;base64,{Convert.ToBase64String(picture.Png)}\">");
            }

            if (step.Result is not null)
                WriteData("Result", step.Result);

            foreach (var variable in step.NewVariables)
                WriteData($"New variable {variable.Key}", variable.Value);

            html.Append("</div></details></li>");
        }

        private static string Tries(StepRecord step) => step.Attempts.Count > 1 ? $", {step.Attempts.Count} tries" : "";

        private void WriteTries(StepRecord step)
        {
            if (step.Attempts.Count < 2)
                return;

            html.Append("<h3>Tries</h3><ol class=\"tries\">");
            foreach (var attempt in step.Attempts)
            {
                // A template's error has all of its data, which the last one shows in full above
                var outcome = Hide(attempt.FailMessage ?? "Succeeded").Trim();
                if (outcome.Length > MostTryCharacters)
                    outcome = $"{outcome[..MostTryCharacters]}...";

                html.Append($"<li>{Encode(outcome)} ({Duration(attempt.Finished - attempt.Started)})</li>");
            }
            html.Append("</ol>");
        }

        private void WriteResult()
        {
            var isFail = !run.IsSuccess;
            html.Append($"<li class=\"stop end{(isFail ? " failed" : "")}\"><details open><summary><span class=\"name\"><b>Result</b></span></summary><div class=\"inside\">");

            if (run.Result is not null)
                WriteText(null, run.Result.Data.Text);
            else
                html.Append("<p>There is no result, because the run failed. To have whatever it got to, set is_output_after_failure in the script</p>");

            html.Append("</div></details></li>");
        }

        private void WriteData(string heading, DataSnapshot data) => WriteText(heading, data.Text);

        private void WriteText(string heading, string text, string cssClass = "")
        {
            // Hidden first, as cutting it short could leave part of a secret
            text = Hide(text ?? "");

            if (heading is not null)
                html.Append($"<h3>{Encode(Hide(heading))}</h3>");

            html.Append($"<pre class=\"{cssClass}\" tabindex=\"0\">\n{Encode(text.Length > MostCharacters ? text[..MostCharacters] : text)}</pre>");

            if (text.Length > MostCharacters)
                html.Append($"<p class=\"cut\">This is the first {MostCharacters:N0} of {text.Length:N0} characters. Use a save in the script to get all of it</p>");
        }

        /// <summary>When a step ran, as part of the whole run</summary>
        private string TimeSpanBar(DateTime started, DateTime finished)
        {
            var total = Math.Max(1, (run.Finished - run.Started).TotalMilliseconds);
            string Percent(TimeSpan time) => Math.Clamp(time.TotalMilliseconds / total * 100, 0, 100).ToString("0.##", CultureInfo.InvariantCulture);

            return $"<span class=\"span\"><i style=\"left: min({Percent(started - run.Started)}%, 100% - 3px); width: {Percent(finished - started)}%\"></i></span>";
        }

        internal static string Duration(TimeSpan time) => time.TotalSeconds switch
        {
            < 1 => $"{Math.Max(0, (int)time.TotalMilliseconds)} ms",
            < 60 => $"{time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s",
            _ => $"{(int)time.TotalMinutes} min {time.Seconds} s"
        };

        internal static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

        private string Hide(string text) => secrets.Hide(text);

        private static string Encode(string text) => WebUtility.HtmlEncode(text);
    }
}
