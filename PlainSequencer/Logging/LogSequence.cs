using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PlainSequencer.Logging
{
    public class LogSequence : ILogSequence
    {
        private readonly IConsoleOutputter outputter;

        /// <param name="outputter">Where to show progress as it happens, or null to only record it for the sequence diagram</param>
        public LogSequence(IConsoleOutputter outputter = null) => this.outputter = outputter;

        private string CleanName(string pname) => pname?.Trim()?.Replace("-", " ");

        public class SequenceArrow
        {
            public List<string> NotesFollowing { get; set; } = new List<string>();
            public string From { get; set; }
            public string ArrowNotation { get; set; } = "->";
            public string To { get; set; }
            public string Description { get; set; }
            public string ShortDescription { get; set; }
            public int JsonBytes { get; set; }
        }

        private readonly Dictionary<ISequenceItemAction, SequenceArrow> itemArrows = new Dictionary<ISequenceItemAction, SequenceArrow>();

        /// <summary>
        /// All the arrows, in the order they happened
        /// </summary>
        private readonly List<SequenceArrow> sequenceArrows = new List<SequenceArrow>();

        public void Fail(ISequenceItemAction item, string message)
        {
            itemArrows[item].ArrowNotation = "-x";
            itemArrows[item].NotesFollowing.Add($"<{SequenceProgressLogLevel.Brief}>Error: {message}");

            outputter?.VerboseLine(message);
        }

        public void Fail(ISequenceItemAction item, Exception e)
        {
            itemArrows[item].ArrowNotation = "-x";
            itemArrows[item].NotesFollowing.Add($"<{SequenceProgressLogLevel.Brief}>Error: {e.Message}");

            outputter?.VerboseLine(e.Message);
        }

        public void Breadcrumb(string breadcrumb) => outputter?.ProgressLine(breadcrumb);

        public void Progress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            itemArrows[item].NotesFollowing.Add($"<{level}>{message}");

            outputter?.VerboseLine(message);
        }

        public void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            itemArrows[item].NotesFollowing.Add($"<{level}>{message}");

            outputter?.VerboseLine(message);
        }

        public void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            itemArrows[item].NotesFollowing.Add($"<{level}>{message}");

            outputter?.VerboseLine(message);
        }

        public void FinishedItem(ISequenceItemAction item)
        {
        }

        public void StartItem(ISequenceItemAction item)
        {
            if (item is not ISequenceItemActionHierarchy) throw new InvalidOperationException(nameof(item));
            var itemH = item as ISequenceItemActionHierarchy;

            Func<ISequenceItemActionHierarchy, ISequenceItemAction> castHiToAction = (a) => (ISequenceItemAction)a;
            var sa = new SequenceArrow
            {
                From = CleanName(castHiToAction(itemH.Parent)?.SequenceDiagramKey),
                To = CleanName(item.SequenceDiagramKey),
                Description = CleanModel(item.Model),
                ShortDescription = ShortenModel(item.Model),
                JsonBytes = JsonConvert.SerializeObject(item.Model).Length
            };

            itemArrows.Add(item, sa);
            sequenceArrows.Add(sa);
            
            if (itemH.PeerIndex > 0)
                sa.NotesFollowing.Add($"<{SequenceProgressLogLevel.Diagnostic}>{FanOutPrefix}{itemH.PeerIndex}//");

        }

        private static string CleanModel(object model)
        {
            Func<string, string> cleanFunc = (string s) => s.Replace("\n", "\\n")?.Replace("\r", "");

            if (model is null)
                return "null";

            if (model is string)
                return cleanFunc(model.ToString());

            var jsonFormatted = cleanFunc(JsonConvert.SerializeObject(model, Formatting.Indented));
            //var desc = new String(jsonFormatted.Take(50).ToArray());
            //if (jsonFormatted.Length > 50)
            //    desc += "\\n...";
            //return desc;
            return jsonFormatted;
        }

        private const int MaxTitleLength = 60;

        /// <summary>One line, short enough to be a title</summary>
        private static string Shorten(string text)
        {
            var line = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            return line.Length <= MaxTitleLength
                ? line
                : line.Substring(0, MaxTitleLength - 3) + "...";
        }

        private static string FirstLine(string text) => text.Split('\n').FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? "";

        /// <summary>
        /// A title for a model: the first field of an object, how many items are in a list, or the first line of text
        /// </summary>
        private static string ShortenModel(object model)
        {
            static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

            static string ShortenValue(JToken value) => value switch
            {
                JArray list => Count(list.Count, "item"),
                JObject obj => Count(obj.Count, "field"),
                _ => value.ToString(Formatting.None)
            };

            if (model is null)
                return "null";

            var token = model is string text ? new JValue(text) : JToken.FromObject(model);
            var title = token switch
            {
                JObject obj when obj.Count > 0 => $"\"{obj.Properties().First().Name}\": {ShortenValue(obj.Properties().First().Value)}",
                JArray list when list.Count > 0 => ShortenValue(list),
                JContainer => "",
                JValue value when value.Type == JTokenType.String => FirstLine((string)value),
                _ => ShortenValue(token)
            };

            // Without quotes, a group would take text such as '#red' to be its colour
            if (title.TrimStart().StartsWith("#"))
                title = $"\"{title.Trim()}\"";

            return string.IsNullOrWhiteSpace(title) ? "empty" : Shorten(title);
        }

        /// <summary>A title for a step's notes: which fan out it is, if any, then the first thing the step did</summary>
        private static string ShortenNotes(IEnumerable<string> notes)
        {
            var lines = notes.Select(FirstLine).ToArray();
            var fanOut = lines.Where(IsFanOut).Select(line => line.Trim('/'));
            var firstNote = lines.Where(line => !IsFanOut(line)).Take(1).Select(line => line.Trim().TrimEnd('.'));

            return Shorten(string.Join(" - ", fanOut.Concat(firstNote)));
        }

        private static bool IsFanOut(string note) => note.StartsWith(FanOutPrefix);

        private const string FanOutPrefix = "//Fan out ";

        public void SequenceComplete(bool isSuccess, object model)
        {
            var hierarchy = itemArrows.Keys.Cast<ISequenceItemActionHierarchy>().ToArray();
            var top = hierarchy.FirstOrDefault();
            if (top is null)
                return;

            // The result comes from the furthest step reached. Fail hole sequences start with a different step, so don't count
            var furthest = hierarchy
                .Where(item => (item.GetParents().LastOrDefault() ?? item).SequenceItem == top.SequenceItem)
                .OrderByDescending(item => item.GetParents().Length)
                .First();

            var newArrow = new SequenceArrow
            {
                To = "Result",
                From = CleanName(((ISequenceItemAction)furthest).SequenceDiagramKey),
                Description = CleanModel(model),
                ShortDescription = ShortenModel(model),
                JsonBytes = JsonConvert.SerializeObject(model).Length
            };
            newArrow.ArrowNotation = isSuccess ? newArrow.ArrowNotation : "-x";
            sequenceArrows.Add(newArrow);
        }

        public string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic, bool isExpandable = false)
        {
            var retval = new StringBuilder();

            if (title is not null)
                retval.AppendLine($"title {title}\n");

            var participantsOnly = sequenceArrows
                .Where(item => string.IsNullOrWhiteSpace(item.To) || string.IsNullOrWhiteSpace(item.From));

            Func<string, bool> LevelOK = (s) => level == SequenceProgressLogLevel.Diagnostic || s.StartsWith($"<{level}>");
            Func<string, int, string> StripLevel = (s, i) => s.Substring(s.IndexOf('>')+1);
            Func<string, int, SequenceProgressLogLevel, string> GetDesc = (s, b, l) => l == SequenceProgressLogLevel.Diagnostic ? s : $"//{b} bytes//";

            var sequenceNotation = new List<string>();
            foreach (var item in sequenceArrows)
            {
                var description = GetDesc(item.Description, item.JsonBytes, level);
                if (!string.IsNullOrWhiteSpace(item.From))
                {
                    // The arrow stays in view, and only its data collapses. Data that is no longer than the arrow's title doesn't need its own group
                    var isDataGroup = isExpandable && level == SequenceProgressLogLevel.Diagnostic && description != item.ShortDescription;
                    sequenceNotation.Add($"{item.From}{item.ArrowNotation}{item.To}:{(isDataGroup ? item.ShortDescription : description)}");

                    if (isDataGroup)
                        sequenceNotation.AddRange(new[] { $"expandable+ {item.ShortDescription}", $"note over {item.To}:{description}", "end" });
                }

                var notes = item.NotesFollowing.Where(LevelOK).Select(StripLevel).ToArray();
                if (notes.Any())
                {
                    var note = $"note over {item.To}:{string.Join("\\n", notes).Replace("\n", "\\n").Replace("\r", "")}";
                    sequenceNotation.AddRange(isExpandable
                        ? new[] { $"expandable+ {ShortenNotes(notes)}", note, "end" }
                        : new[] { note });
                }
            }

            var participantsNotation = participantsOnly
                .Select(item => $"participant {item.To}")
                .Distinct();

            retval.AppendJoin('\n', participantsNotation.Concat(sequenceNotation));

            return retval.ToString();
        }
    }
}
