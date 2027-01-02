using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// What the web pages have in common, which is the heading and everything known about a step. Where those go is up to each page
    /// </summary>
    public abstract class HtmlDetailsWriter
    {
        /// <summary>More than this of any one thing is left out, with a note to say so, as browsers struggle with very big pages</summary>
        private const int MostCharacters = 200_000;

        private const int MostTryCharacters = 500;

        protected readonly RunRecord run;
        /// <summary>When the run finished, or now if it hasn't</summary>
        protected readonly DateTime finished;
        protected readonly StringBuilder html = new StringBuilder();
        private readonly SecretHider secrets;

        protected HtmlDetailsWriter(RunRecord run, SecretHider secrets)
        {
            this.run = run;
            finished = run.Finished ?? DateTime.Now;
            this.secrets = secrets;
        }

        protected static string ReadResource(string name)
        {
            using var stream = typeof(HtmlDetailsWriter).Assembly.GetManifestResourceStream(name);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        protected string Title => string.IsNullOrWhiteSpace(run.Name) ? "PlainSequencer run" : run.Name;

        protected void WriteHeading()
        {
            var steps = run.Steps.Where(step => !step.IsInFailHole).ToArray();
            if (run.IsShape)
            {
                html.Append($"<h1>{Encode(Hide(Title))}</h1><p class=\"outcome\">The recipe's shape, before it runs. {Count(steps.Length, "step")}{DrawnSteps.CountLeftOut(steps)}</p>");
                return;
            }

            var fails = steps.Count(step => step.IsFail);
            var took = Duration(finished - run.Started);

            WriteTitle();
            html.Append(run.IsRunning
                ? $"<p class=\"outcome\">{RunningSummary(steps)}</p>"
                : run.IsStopped
                ? $"<p class=\"outcome\">{StoppedSummary(steps, took)}</p>"
                : run.IsSuccess
                ? $"<p class=\"outcome\">Succeeded in {took}, after {Count(steps.Length, "step")}{DrawnSteps.CountLeftOut(steps)}</p>"
                : $"<p class=\"outcome\"><span class=\"fail-text\">Failed</span> after {took}. {fails} of {Count(steps.Length, "step")} failed{DrawnSteps.CountLeftOut(steps)}</p>");
            WriteWhen();

            if (run.Error is not null)
                WriteText("What stopped it", run.Error, "error");
        }

        protected void WriteTitle() => html.Append($"<h1>{Encode(Hide(Title))}</h1>");

        protected void WriteWhen()
            => html.Append($"<p class=\"when\">Run {Encode(Hide(run.RunId))}, started {run.Started.ToString("d MMMM yyyy 'at' HH:mm:ss", CultureInfo.InvariantCulture)}</p>");

        protected void WriteStepDetails(StepRecord step)
        {
            if (step.Shape is not null)
            {
                WriteSideRun(step);
                WriteData("Its settings", step.Shape.Settings);
                return;
            }

            if (step.IsFail)
                WriteText("Why it failed", step.FailMessage, "error");

            if (step.IsStopped)
                html.Append("<p>The run was stopped while this was partway through</p>");

            if (step.IsSkipped)
                html.Append("<p>Skipped, because its skip_if was true. The next step gets what this one was given</p>");

            if (step.Finished is not null && step.Go > StepRecord.MostEarlierGoes + 1)
                html.Append($"<p>It had {CountGoes(step.Go)}. Only the last {StepRecord.MostEarlierGoes + 1} are here</p>");

            WriteSideRun(step);
            WriteTries(step);
            WriteData("Given", step.Model);

            if (step.Notes.Any())
                WriteText("What it did", string.Join("\n", step.Notes.Select(note => note.Text.Trim('\r', '\n'))));

            foreach (var picture in step.Pictures)
                WritePicture(picture);

            if (step.Result is not null && !step.IsSkipped)
                WriteData("Result", step.Result);

            foreach (var variable in step.NewVariables)
                WriteData($"New variable {variable.Key}", variable.Value);
        }

        protected void WritePicture(PictureRecord picture)
        {
            var name = Encode(Hide(picture.Name));
            html.Append($"<h3>{name}</h3>");
            if (picture.Image is null)
                html.Append($"<p class=\"cut\">{Encode(Hide(picture.Problem))}</p>");
            else
                WriteImage(name, picture.Image);
        }

        /// <summary>The run that the step is on, or for a repeat that has finished, its last few goes</summary>
        private void WriteSideRun(StepRecord step)
        {
            if (step.SideRun is not { } side)
                return;

            if (!side.IsFinished)
            {
                // Only while it's running, as the address has gone by the end, and its frame has the same by then
                if (side.LivePath is not null)
                    html.Append($"<p><a href=\"{Encode(side.LivePath)}\" target=\"_blank\" rel=\"noopener\">Watch {Encode(Hide(side.File))} as it runs</a></p>");
                return;
            }

            if (side.Go == 0)
            {
                WriteFrame(side, $"The {(side.Run.IsShape ? "shape" : "run")} of {side.File}");
                return;
            }

            // Otherwise they would come and go as each go starts and ends
            if (step.Finished is null)
                return;

            // The last one is why it stopped
            foreach (var go in step.EarlierGoes.Append(side).Reverse())
                WriteFrame(go, $"Go {go.Go} of {go.File}");
        }

        /// <summary>A side run's page, in a frame. It's all in this page, as a frame of another file would need that to be kept too, and the page's policy blocks it</summary>
        private void WriteFrame(SideRunRecord side, string title)
        {
            title = Encode(Hide(title));
            // Everything in it has been hidden and encoded already. This is only so that it can be in an attribute
            var page = HtmlWriter.Write(side.Run, secrets).Replace("&", "&amp;").Replace("\"", "&quot;");
            html.Append($"<h3>{title}</h3><iframe class=\"side-run\" title=\"{title}\" sandbox=\"allow-scripts\" loading=\"lazy\" srcdoc=\"{page}\"></iframe>");
        }

        /// <summary>One line about a run of another recipe. It still needs its secrets hidden</summary>
        internal static string SideRunSummary(SideRunRecord side)
        {
            if (!side.IsFinished)
                return side.File;

            var steps = side.Run.Steps.Where(step => !step.IsInFailHole).ToArray();
            return $"{side.File}, {Count(steps.Length, "step")}{DrawnSteps.CountLeftOut(steps)}";
        }

        internal static string CountGoes(int count) => count == 1 ? "1 go" : $"{count} goes";

        /// <summary>Without how long it has taken, so that this only changes when something happens</summary>
        internal static string RunningSummary(StepRecord[] steps)
        {
            var fails = steps.Count(step => step.IsFail);
            return $"Running. {Count(steps.Length, "step")} so far{(fails > 0 ? $", {fails} failed" : "")}{DrawnSteps.CountLeftOut(steps)}";
        }

        internal static string StoppedSummary(StepRecord[] steps, string took)
        {
            var fails = steps.Count(step => step.IsFail);
            return $"Stopped partway, after {took}. {Count(steps.Length, "step")} started{(fails > 0 ? $", {fails} failed" : "")}{DrawnSteps.CountLeftOut(steps)}";
        }

        /// <summary>What a step is doing now, or null if it or the whole run has finished. The same goes for how long it has taken</summary>
        internal static string Doing(RunRecord run, StepRecord step)
        {
            if (!run.IsRunning || step.Finished is not null || step.IsSkipped)
                return null;

            var tries = step.Attempts.Count;
            var go = step.Go > 0 ? $"go {step.Go}, " : "";
            return go + (step.RetryAt is not null
                ? $"waiting to retry, {(tries == 1 ? "1 try" : $"{tries} tries")} so far"
                : step.IsAsking ? "waiting for an answer"
                // Between goes, the last try has finished and isn't being tried again
                : tries > 0 && step.Attempts[^1].FailMessage is not null ? $"running, try {tries + 1}" : "running");
        }

        /// <summary>The class for what a step is doing now, for the page's styles, or null if it or the whole run has finished</summary>
        internal static string DoingClass(RunRecord run, StepRecord step)
            => Doing(run, step) is null ? null : step.RetryAt is not null || step.IsAsking ? "waiting" : "running";

        /// <summary>What to call a step. It still needs its secrets hidden, then shortening if it has a title</summary>
        internal static string ShownName(StepRecord step) => step.Icon is null ? step.Title ?? step.Name : $"{step.Icon} {step.Title ?? step.Name}";

        /// <summary>A name is shown in full, but a title could have any amount of data in it</summary>
        protected string EncodedName(StepRecord step)
        {
            var name = Hide(ShownName(step));
            return Encode(step.Title is null ? name : DataSnapshot.Shorten(name));
        }

        /// <summary>The name to find it by in the recipe, if its title is shown instead</summary>
        protected string NameIfTitled(StepRecord step) => step.Title is null || step.Title == step.Name ? "" : $"{Encode(Hide(step.Name))}, ";

        /// <summary>Such as ", skipped if {{model.total == 0}}", or ", repeated until {{this_model.is_ready}}", or both, or blank</summary>
        protected string Conditions(StepRecord step) => Condition("skipped if", step.Shape?.SkipIf) + Condition("repeated until", step.Shape?.RepeatUntil);

        private string Condition(string what, string template) => template is null ? "" : $", {what} {Encode(DataSnapshot.Shorten(Hide(template)))}";

        /// <summary>Such as ", 5 goes", or ", 2 tries", or both, or blank. The tries are only for the last go</summary>
        internal static string GoesAndTries(StepRecord step)
            => (step.Go > 0 ? $", {CountGoes(step.Go)}" : "") + (step.Attempts.Count > 1 ? $", {step.Attempts.Count} tries{(step.Go > 1 ? " of the last" : "")}" : "");

        private void WriteTries(StepRecord step)
        {
            // One that was waiting to retry still has to say why
            if (step.Attempts.Count < 2 && !(step.IsStopped && step.Attempts.Any(attempt => attempt.FailMessage != "Stopped")))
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

        protected void WriteResultDetails()
        {
            if (run.Result is not null)
                WriteText(null, run.Result.Data.Text);
            else if (run.IsShape)
                html.Append("<p>The recipe hasn't been run, so there is no result</p>");
            else if (run.IsRunning)
                html.Append("<p>There is no result yet</p>");
            else if (run.IsStopped)
                html.Append("<p>There is no result, because the run was stopped partway</p>");
            else
                html.Append("<p>There is no result, because the run failed. To have whatever it got to, set is_output_after_failure in the recipe</p>");
        }

        private void WriteData(string heading, DataSnapshot data)
        {
            if (data.Image is null)
            {
                WriteText(heading, data.Text);
                return;
            }

            var encodedHeading = Encode(Hide(heading));
            html.Append($"<h3>{encodedHeading}</h3>");
            WriteImage(encodedHeading, data.Image, ". Use a save in the recipe to get it");

            // The text of an svg is worth having too, but for the others it only says that it's binary
            if (data.Image.IsSvg && !data.IsBinary)
                WriteText(null, data.Text);
        }

        /// <param name="otherwise">What to add if it's too big, for one that isn't already in a file</param>
        private void WriteImage(string encodedName, ImageData image, string otherwise = "")
        {
            var about = $"{(image.IsSvg ? "svg" : image.Format)}, {image.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes";
            if (image.Bytes is null)
            {
                html.Append($"<p class=\"cut\">An image ({about}), which is too big to show here{otherwise}</p>");
                return;
            }

            // Anything that an svg has in it can be seen in the page's source, as well as in the image
            var bytes = image.IsSvg ? Encoding.UTF8.GetBytes(Hide(Encoding.UTF8.GetString(image.Bytes))) : image.Bytes;
            html.Append($"<p>An image ({about})</p><img alt=\"{encodedName}\" src=\"data:image/{image.Format};base64,{Convert.ToBase64String(bytes)}\">");
        }

        protected void WriteText(string heading, string text, string cssClass = "")
        {
            // Hidden first, as cutting it short could leave part of a secret
            text = Hide(text ?? "");

            if (heading is not null)
                html.Append($"<h3>{Encode(Hide(heading))}</h3>");

            html.Append($"<pre class=\"{cssClass}\" tabindex=\"0\">\n{Encode(text.Length > MostCharacters ? text[..MostCharacters] : text)}</pre>");

            if (text.Length > MostCharacters)
                html.Append($"<p class=\"cut\">This is the first {MostCharacters:N0} of {text.Length:N0} characters. Use a save in the recipe to get all of it</p>");
        }

        internal static string Duration(TimeSpan time) => time.TotalSeconds switch
        {
            < 1 => $"{Math.Max(0, (int)time.TotalMilliseconds)} ms",
            < 60 => $"{time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s",
            _ => $"{(int)time.TotalMinutes} min {time.Seconds} s"
        };

        internal static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

        protected string Hide(string text) => secrets.Hide(text);

        protected static string Encode(string text) => WebUtility.HtmlEncode(text);
    }
}
