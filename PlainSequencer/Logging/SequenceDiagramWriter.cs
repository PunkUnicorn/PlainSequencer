using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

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
            public DataSnapshot Data { get; init; }
            public NoteRecord[] Notes { get; init; } = Array.Empty<NoteRecord>();
        }

        private const string FanOutPrefix = "//Fan out ";

        /// <param name="isExpandable">True to put notes and data in SequenceDiagram.org's expandable groups, which start collapsed</param>
        public static string Write(RunRecord run, string title, SequenceProgressLogLevel level, bool isExpandable)
        {
            var retval = new StringBuilder();

            if (title is not null)
                retval.AppendLine($"title {title}\n");

            var arrows = run.Steps.Select(MakeArrow).ToList();
            if (run.Result is not null)
                arrows.Add(new Arrow { From = CleanName(run.Result.From.Name), To = "Result", IsFail = !run.Result.IsSuccess, Data = run.Result.Data });

            var participants = arrows
                .Where(arrow => string.IsNullOrWhiteSpace(arrow.To) || string.IsNullOrWhiteSpace(arrow.From))
                .Select(arrow => $"participant {arrow.To}")
                .Distinct();

            retval.AppendJoin('\n', participants.Concat(arrows.SelectMany(arrow => WriteArrow(arrow, level, isExpandable))));

            return retval.ToString();
        }

        private static Arrow MakeArrow(StepRecord step)
        {
            var notes = new List<NoteRecord>(step.Notes);
            if (step.PeerIndex > 0)
                notes.Insert(0, new NoteRecord(SequenceProgressLogLevel.Diagnostic, $"{FanOutPrefix}{step.PeerIndex}//"));
            if (step.IsFail)
                notes.Add(new NoteRecord(SequenceProgressLogLevel.Brief, $"Error: {step.FailMessage}"));

            return new Arrow { From = CleanName(step.Parent?.Name), To = CleanName(step.Name), IsFail = step.IsFail, Data = step.Model, Notes = notes.ToArray() };
        }

        private static IEnumerable<string> WriteArrow(Arrow arrow, SequenceProgressLogLevel level, bool isExpandable)
        {
            var isDiagnostic = level == SequenceProgressLogLevel.Diagnostic;

            if (!string.IsNullOrWhiteSpace(arrow.From))
            {
                var data = isDiagnostic ? OnOneLine(arrow.Data.Text) : $"//{arrow.Data.JsonLength} bytes//";
                var title = MakeTitle(arrow.Data);

                // The arrow stays in view, and only its data collapses. Data that is no longer than the arrow's title doesn't need its own group
                var isDataGroup = isExpandable && isDiagnostic && data != title;
                yield return $"{arrow.From}{(arrow.IsFail ? "-x" : "->")}{arrow.To}:{(isDataGroup ? title : data)}";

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

        private static string CleanName(string name) => name?.Replace("-", " ").Trim();

        private static string OnOneLine(string text) => text.Replace("\n", "\\n").Replace("\r", "");

        private static string MakeTitle(DataSnapshot data)
        {
            // Without quotes, a group would take text such as '#red' to be its colour
            var title = data.Title.TrimStart().StartsWith("#")
                ? $"\"{data.Title.Trim()}\""
                : data.Title;

            return string.IsNullOrWhiteSpace(title) ? "empty" : DataSnapshot.Shorten(title);
        }

        /// <summary>A title for a step's notes: which fan out it is, if any, then the first thing the step did</summary>
        private static string MakeTitle(IEnumerable<string> notes)
        {
            static bool IsFanOut(string note) => note.StartsWith(FanOutPrefix);

            var lines = notes.Select(DataSnapshot.FirstLine).ToArray();
            var fanOut = lines.Where(IsFanOut).Select(line => line.Trim('/'));
            var firstNote = lines.Where(line => !IsFanOut(line)).Take(1).Select(line => line.Trim().TrimEnd('.'));

            return DataSnapshot.Shorten(string.Join(" - ", fanOut.Concat(firstNote)));
        }
    }
}
