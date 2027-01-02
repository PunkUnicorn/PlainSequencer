using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Draws a run as sequence diagram notation, for SequenceDiagram.org
    /// </summary>
    public static class SequenceDiagramWriter
    {
        private class Arrow
        {
            public string From { get; init; }
            public string To { get; init; }
            public bool IsFail { get; init; }
            /// <summary>It leads to a fork, and nothing comes back, so its end is open</summary>
            public bool IsFork { get; init; }
            /// <summary>It leads to a step that was skipped, so it's dashed</summary>
            public bool IsSkipped { get; init; }
            public DataSnapshot Data { get; init; }
            /// <summary>The recipe's own title for the data, or null</summary>
            public string DataTitle { get; init; }
            public NoteRecord[] Notes { get; init; } = Array.Empty<NoteRecord>();
        }

        private const string FanOutPrefix = "//Fan out ";

        /// <param name="isExpandable">True to put notes and data in SequenceDiagram.org's expandable groups, which start collapsed</param>
        public static string Write(RunRecord run, string title, SequenceProgressLogLevel level, bool isExpandable)
        {
            var retval = new StringBuilder();

            if (title is not null)
                retval.AppendLine($"title {OnOneLine(title)}\n");

            var steps = DrawnSteps.Of(run);
            if (run.IsShape)
                return retval.AppendJoin('\n', WriteShape(steps)).ToString();

            var arrows = steps.Select(MakeArrow).ToList();
            if (run.Result is not null)
                arrows.Add(new Arrow { From = CleanName(DrawnSteps.Nearest(run.Result.From)?.Name), To = "Result", IsFail = !run.Result.IsSuccess, Data = run.Result.Data });

            var participants = arrows
                .Where(arrow => string.IsNullOrWhiteSpace(arrow.To) || string.IsNullOrWhiteSpace(arrow.From))
                .Select(arrow => arrow.To)
                .Distinct();

            // SequenceDiagram.org puts them in the order that it reads them, so if any need to be written here for their icon, they all do
            var icons = FindIcons(steps);
            if (icons.Any())
                participants = participants.Concat(arrows.Select(arrow => arrow.To)).Distinct();

            retval.AppendJoin('\n', participants.Select(name => WriteParticipant(name, icons)).Concat(arrows.SelectMany(arrow => WriteArrow(arrow, level, isExpandable))));

            return retval.ToString();
        }

        /// <summary>By the steps' names here. Steps with the same name are the same participant, which has the first icon that any of them have</summary>
        private static Dictionary<string, string> FindIcons(StepRecord[] steps) => steps
            .Where(step => step.Icon is not null && !string.IsNullOrWhiteSpace(CleanName(step.Name)))
            .GroupBy(step => CleanName(step.Name), step => step.Icon)
            .ToDictionary(icons => icons.Key, icons => icons.First());

        /// <summary>The arrows still use the name without its icon</summary>
        private static string WriteParticipant(string name, Dictionary<string, string> icons)
            => name is not null && icons.TryGetValue(name, out var icon) ? $"participant \"{DataSnapshot.Shorten(icon)} {name}\" as {name}" : $"participant {name}";

        /// <summary>A recipe that hasn't been run, so its arrows have no data. A fan out is a loop around the rest of the steps, as they all run for each item</summary>
        private static IEnumerable<string> WriteShape(StepRecord[] steps)
        {
            var icons = FindIcons(steps);
            foreach (var name in steps.Select(step => CleanName(step.Name)).Append("Result").Distinct())
                yield return WriteParticipant(name, icons);

            var line = steps.Where(step => !step.IsInFailHole).ToArray();
            foreach (var text in WriteShapeLine(line))
                yield return text;

            if (line.Any())
                yield return $"{CleanName(DrawnSteps.Nearest(line[^1]).Name)}->Result:";

            var failHole = steps.Where(step => step.IsInFailHole).ToArray();
            if (!failHole.Any())
                yield break;

            yield return "group Fail hole";
            foreach (var text in WriteShapeLine(failHole))
                yield return text;
            yield return "end";
        }

        private static IEnumerable<string> WriteShapeLine(StepRecord[] steps)
        {
            foreach (var step in steps)
            {
                var name = CleanName(step.Name);
                if (step.Shape.ForEach is string forEach)
                    yield return $"loop for each of {DataSnapshot.Shorten(forEach)}";
                if (step.Shape.SkipIf is string skipIf)
                    yield return $"opt skipped if {DataSnapshot.Shorten(skipIf)}";

                if (DrawnSteps.Parent(step) is StepRecord from)
                    yield return $"{CleanName(from.Name)}{(DrawnSteps.IsBesideLine(step) ? "->>" : "->")}{name}:";
                if (step.Shape.RepeatUntil is string repeatUntil)
                    yield return $"loop repeated until {DataSnapshot.Shorten(repeatUntil)}";
                yield return $"note over {name}:{step.Kind}{(step.SideRun is null ? "" : $" {HtmlDetailsWriter.SideRunSummary(step.SideRun)}")}";

                if (step.Shape.RepeatUntil is not null)
                    yield return "end";
                if (step.Shape.SkipIf is not null)
                    yield return "end";
            }

            foreach (var _ in steps.Where(step => step.Shape.ForEach is not null))
                yield return "end";
        }

        private static Arrow MakeArrow(StepRecord step)
        {
            var notes = new List<NoteRecord>(step.Notes);
            if (step.Go > 0)
                notes.Insert(0, new NoteRecord(SequenceProgressLogLevel.Brief, HtmlDetailsWriter.CountGoes(step.Go)));
            if (step.Title is not null)
                notes.Insert(0, new NoteRecord(SequenceProgressLogLevel.Diagnostic, DataSnapshot.Shorten(step.Title)));
            if (step.IsSkipped)
                notes.Insert(0, new NoteRecord(SequenceProgressLogLevel.Brief, "Skipped"));
            if (step.PeerIndex > 0)
                notes.Insert(0, new NoteRecord(SequenceProgressLogLevel.Diagnostic, $"{FanOutPrefix}{step.PeerIndex}//"));
            if (step.SideRun is { IsFinished: true } side)
                notes.Add(new NoteRecord(SequenceProgressLogLevel.Brief, $"Ran {HtmlDetailsWriter.SideRunSummary(side)}"));
            if (step.IsFail)
                notes.Add(new NoteRecord(SequenceProgressLogLevel.Brief, $"Error: {step.FailMessage}"));

            return new Arrow { From = CleanName(DrawnSteps.Parent(step)?.Name), To = CleanName(step.Name), IsFail = step.IsFail, IsSkipped = step.IsSkipped, IsFork = DrawnSteps.IsBesideLine(step), Data = step.Model, DataTitle = step.ModelTitle, Notes = notes.ToArray() };
        }

        private static IEnumerable<string> WriteArrow(Arrow arrow, SequenceProgressLogLevel level, bool isExpandable)
        {
            var isDiagnostic = level == SequenceProgressLogLevel.Diagnostic;

            if (!string.IsNullOrWhiteSpace(arrow.From))
            {
                var data = isDiagnostic ? OnOneLine(arrow.Data.Text) : $"//{arrow.Data.JsonLength} bytes//";
                var title = MakeTitle(arrow.DataTitle ?? arrow.Data.Title);

                // The arrow stays in view, and only its data collapses. Data that is no longer than the arrow's title doesn't need its own group
                var isDataGroup = isExpandable && isDiagnostic && data != title;
                yield return $"{arrow.From}{(arrow.IsFail ? "-x" : arrow.IsSkipped ? "--" : "-")}{(arrow.IsFail ? "" : arrow.IsFork ? ">>" : ">")}{arrow.To}:{(isDataGroup ? title : data)}";

                if (isDataGroup)
                {
                    yield return $"expandable+ {title}";
                    yield return $"note over {arrow.To}:{data}";
                    yield return "end";
                }
            }

            var notes = arrow.Notes.Where(note => isDiagnostic || note.Level == level).Select(note => note.Text).ToArray();
            if (!notes.Any())
                yield break;

            if (isExpandable)
                yield return $"expandable+ {MakeTitle(notes)}";

            yield return $"note over {arrow.To}:{OnOneLine(string.Join("\n", notes))}";

            if (isExpandable)
                yield return "end";
        }

        /// <summary>Without what SequenceDiagram.org would take to be part of an arrow, or the end of the name. A comma would make it two names</summary>
        private static string CleanName(string name) => name is null ? null : Regex.Replace(name, @"[-<>:,\s]+", " ").Trim();

        private static string OnOneLine(string text) => text.Replace("\n", "\\n").Replace("\r", "");

        private static string MakeTitle(string title) => string.IsNullOrWhiteSpace(title) ? "empty" : DataSnapshot.Shorten(QuoteColour(title));

        /// <summary>Without quotes, a group would take text such as '#red' to be its colour</summary>
        private static string QuoteColour(string title) => title.TrimStart().StartsWith("#") ? $"\"{title.Trim()}\"" : title;

        /// <summary>A title for a step's notes: which fan out it is, if any, then the first thing the step did</summary>
        private static string MakeTitle(IEnumerable<string> notes)
        {
            static bool IsFanOut(string note) => note.StartsWith(FanOutPrefix);

            var lines = notes.Select(DataSnapshot.FirstLine).ToArray();
            var fanOut = lines.Where(IsFanOut).Select(line => line.Trim('/'));
            var firstNote = lines.Where(line => !IsFanOut(line)).Take(1).Select(line => line.Trim().TrimEnd('.'));

            return DataSnapshot.Shorten(QuoteColour(string.Join(" - ", fanOut.Concat(firstNote))));
        }
    }
}
