using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Draws a run as a web page, in one file that needs nothing else. How it looks is in HtmlPage.html
    /// </summary>
    public class HtmlWriter : HtmlDetailsWriter
    {
        /// <summary>A fan out with more items than this starts with them closed, except for any that failed</summary>
        private const int MostOpenItems = 3;

        private const int LineColours = 6;

        private readonly ILookup<StepRecord, StepRecord> nextSteps;
        private readonly HashSet<StepRecord> leadToFail = new HashSet<StepRecord>();
        private int lastColour;

        private HtmlWriter(RunRecord run, SecretHider secrets) : base(run, secrets)
        {
            nextSteps = run.Steps.ToLookup(step => step.Parent);

            foreach (var fail in run.Steps.Where(step => step.IsFail))
                for (var step = fail; step is not null && leadToFail.Add(step); step = step.Parent) ;
        }

        public static string Write(RunRecord run, SecretHider secrets) => new HtmlWriter(run, secrets).Write();

        private string Write()
        {
            var page = ReadResource("PlainSequencer.Logging.HtmlPage.html").Split(new[] { "<!--title-->", "<!--body-->" }, StringSplitOptions.None);

            WriteHeading();
            WriteTools();
            WriteLines(run.Steps.Where(step => step.Parent is null && !step.IsInFailHole).ToArray(), isMain: true);

            var failHole = run.Steps.Where(step => step.Parent is null && step.IsInFailHole).ToArray();
            if (failHole.Any())
            {
                html.Append("<h2>Fail hole</h2>");
                foreach (var first in FailHoleRuns(failHole))
                    WriteLines(first, isMain: false);
            }

            return page[0] + Encode(Hide(Title)) + page[1] + html + page[2];
        }

        private void WriteTools()
        {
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

            WriteStepDetails(step);

            html.Append("</div></details></li>");
        }

        private void WriteResult()
        {
            var isFail = !run.IsSuccess;
            html.Append($"<li class=\"stop end{(isFail ? " failed" : "")}\"><details open><summary><span class=\"name\"><b>Result</b></span></summary><div class=\"inside\">");

            WriteResultDetails();

            html.Append("</div></details></li>");
        }

        /// <summary>When a step ran, as part of the whole run</summary>
        private string TimeSpanBar(DateTime started, DateTime finished)
        {
            var total = Math.Max(1, (run.Finished - run.Started).TotalMilliseconds);
            string Percent(TimeSpan time) => Math.Clamp(time.TotalMilliseconds / total * 100, 0, 100).ToString("0.##", CultureInfo.InvariantCulture);

            return $"<span class=\"span\"><i style=\"left: min({Percent(started - run.Started)}%, 100% - 3px); width: {Percent(finished - started)}%\"></i></span>";
        }
    }
}
