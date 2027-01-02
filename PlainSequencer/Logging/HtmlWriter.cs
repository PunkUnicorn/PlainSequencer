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
            nextSteps = DrawnSteps.Of(run).ToLookup(DrawnSteps.Parent);

            foreach (var fail in run.Steps.Where(step => step.IsFail))
                for (var step = fail; step is not null && leadToFail.Add(step); step = step.Parent) ;
        }

        public static string Write(RunRecord run, SecretHider secrets) => new HtmlWriter(run, secrets).Write();

        /// <summary>What the page says until the run ends. If it's killed, nothing can write any more, so this is what is left</summary>
        public static string WriteUnfinished(string name, string runId, SecretHider secrets)
            => new HtmlWriter(new RunRecord { Name = name, RunId = runId, Started = DateTime.Now }, secrets).WriteUnfinished();

        private string WriteUnfinished()
        {
            WriteTitle();
            html.Append("<p class=\"outcome\">This run didn't finish</p>");
            WriteWhen();
            html.Append("<p>PlainSequencer writes what happened here when a run ends. Either it's still going, or something ended PlainSequencer before it could, such as Task Manager or a power cut</p>");
            return FillPage();
        }

        private string Write()
        {
            WriteHeading();
            WriteTools();
            WriteLines(nextSteps[null].Where(step => !step.IsInFailHole).ToArray(), isMain: true);

            var failHole = nextSteps[null].Where(step => step.IsInFailHole).ToArray();
            if (failHole.Any())
            {
                html.Append("<h2>Fail hole</h2>");
                // It runs once for each fail, and each of those can be a fan out
                foreach (var first in failHole.GroupBy(DrawnSteps.CausedBy))
                    WriteLines(first.ToArray(), isMain: false);
            }

            return FillPage();
        }

        private string FillPage()
        {
            var page = ReadResource("PlainSequencer.Logging.HtmlPage.html").Split(new[] { "<!--title-->", "<!--body-->" }, StringSplitOptions.None);
            return page[0] + Encode(Hide(Title)) + page[1] + html + page[2];
        }

        private void WriteTools()
        {
            html.Append("<div class=\"tools\"><button type=\"button\" id=\"open\">Open all</button><button type=\"button\" id=\"close\">Close all</button>");
            if (run.Steps.Any(step => step.IsFail))
                html.Append("<button type=\"button\" id=\"fail\">Show next fail</button>");
            html.Append("</div>");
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
                // These leave the line here, and it carries on without them
                foreach (var fork in steps.Where(DrawnSteps.IsBesideLine))
                    WriteStep(fork);

                steps = steps.Where(step => !DrawnSteps.IsBesideLine(step)).ToArray();
                if (!steps.Any())
                    return;

                if (steps[0].Shape?.ForEach is string forEach)
                {
                    WriteForEach(steps[0], forEach);
                    return;
                }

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
                html.Append($"<summary><span class=\"name\"><b>{item.PeerIndex} of {item.PeerCount}</b><span>{Encode(DataSnapshot.Shorten(Hide(item.ModelTitle ?? item.Model.Title)))}</span></span>");
                html.Append(isFail ? "<span class=\"fail-text\">Failed</span></summary>" : "</summary>");
                html.Append("<ol class=\"line\">");
                WriteStep(item);
                WriteSteps(nextSteps[item].ToArray());
                html.Append("</ol></details>");
            }
            html.Append("</li>");
        }

        /// <summary>A fan out that hasn't happened, so there is no telling how many items it has</summary>
        private void WriteForEach(StepRecord step, string forEach)
        {
            var colour = lastColour = lastColour % (LineColours - 1) + 1;
            html.Append($"<li class=\"split\"><p>Once for each of {Encode(DataSnapshot.Shorten(Hide(forEach)))}</p><details class=\"item\" style=\"--colour: var(--line-{colour})\" open>");
            html.Append("<summary><span class=\"name\"><b>Each item</b></span></summary><ol class=\"line\">");
            WriteStep(step);
            WriteSteps(nextSteps[step].ToArray());
            html.Append("</ol></details></li>");
        }

        private void WriteStep(StepRecord step)
        {
            var stepFinished = step.Finished ?? finished;
            var fail = step.IsFail ? $"<span class=\"fail-text\">{Encode(DataSnapshot.Shorten(DataSnapshot.FirstLine(Hide(step.FailMessage ?? ""))))}</span>" : "";

            var side = step.SideRun is null ? "" : $", {Encode(DataSnapshot.Shorten(Hide(SideRunSummary(step.SideRun))))}";

            html.Append($"<li class=\"stop{(DrawnSteps.IsBesideLine(step) ? " fork" : "")}{(step.IsFail ? " failed" : step.IsSkipped ? " skipped" : step.IsStopped ? " stopped" : "")}\"><details><summary>");
            html.Append($"<span class=\"name\"><b>{EncodedName(step)}</b><span>{NameIfTitled(step)}{Encode(step.Kind)}{side}{Conditions(step)}{GoesAndTries(step)}{(step.IsStopped ? ", stopped" : "")}</span>{fail}</span>");
            html.Append(run.IsShape ? "<span></span><span></span></summary><div class=\"inside\">"
                : $"<span class=\"time\">{(step.IsSkipped ? "Skipped" : Duration(stepFinished - step.Started))}</span>{TimeSpanBar(step.Started, stepFinished)}</summary><div class=\"inside\">");

            WriteStepDetails(step);

            html.Append("</div></details></li>");
        }

        private void WriteResult()
        {
            var isFail = !run.IsSuccess && !run.IsStopped;
            html.Append($"<li class=\"stop end{(isFail ? " failed" : run.IsStopped ? " stopped" : "")}\"><details open><summary><span class=\"name\"><b>Result</b></span></summary><div class=\"inside\">");

            WriteResultDetails();

            html.Append("</div></details></li>");
        }

        /// <summary>When a step ran, as part of the whole run</summary>
        private string TimeSpanBar(DateTime stepStarted, DateTime stepFinished)
        {
            var total = Math.Max(1, (finished - run.Started).TotalMilliseconds);
            string Percent(TimeSpan time) => Math.Clamp(time.TotalMilliseconds / total * 100, 0, 100).ToString("0.##", CultureInfo.InvariantCulture);

            return $"<span class=\"span\"><i style=\"left: min({Percent(stepStarted - run.Started)}%, 100% - 3px); width: {Percent(stepFinished - stepStarted)}%\"></i></span>";
        }
    }
}
