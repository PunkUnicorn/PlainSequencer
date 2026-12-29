using Newtonsoft.Json;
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

            outputter?.ProgressLine(message);
        }

        public void Fail(ISequenceItemAction item, Exception e)
        {
            itemArrows[item].ArrowNotation = "-x";
            itemArrows[item].NotesFollowing.Add($"<{SequenceProgressLogLevel.Brief}>Error: {e.Message}");

            outputter?.ProgressLine(e.Message);
        }

        public void Progress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            itemArrows[item].NotesFollowing.Add($"<{level}>{message}");

            outputter?.ProgressLine(message);
        }

        public void DataOutProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            itemArrows[item].NotesFollowing.Add($"<{level}>{message}");

            outputter?.ProgressLine(message);
        }

        public void DataInProgress(ISequenceItemAction item, string message, SequenceProgressLogLevel level)
        {
            itemArrows[item].NotesFollowing.Add($"<{level}>{message}");

            outputter?.ProgressLine(message);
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
                JsonBytes = JsonConvert.SerializeObject(item.Model).Length
            };

            itemArrows.Add(item, sa);
            sequenceArrows.Add(sa);
            
            if (item.SequenceItem.is_model_array)
                sa.NotesFollowing.Add($"<{SequenceProgressLogLevel.Diagnostic}>//Fan out {itemH.PeerIndex}//");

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

        public void SequenceComplete(bool isSuccess, object model)
        {
            var hierarchy = itemArrows.Keys.Cast<ISequenceItemActionHierarchy>().ToArray();
            var top = hierarchy.FirstOrDefault();
            if (top is null)
                return;

            // The result comes from the furthest step reached. Fail hole sequences have a different top, so don't count
            var furthest = hierarchy
                .Where(item => (item.GetParents().LastOrDefault() ?? item) == top)
                .OrderByDescending(item => item.GetParents().Length)
                .First();

            var newArrow = new SequenceArrow
            {
                To = "Result",
                From = CleanName(((ISequenceItemAction)furthest).SequenceDiagramKey),
                Description = CleanModel(model),
                JsonBytes = JsonConvert.SerializeObject(model).Length
            };
            newArrow.ArrowNotation = isSuccess ? newArrow.ArrowNotation : "-x";
            sequenceArrows.Add(newArrow);
        }

        public string GetSequenceDiagramNotation(string title, SequenceProgressLogLevel level = SequenceProgressLogLevel.Diagnostic)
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
                if (!string.IsNullOrWhiteSpace(item.From))
                    sequenceNotation.Add($"{item.From}{item.ArrowNotation}{item.To}:{GetDesc(item.Description, item.JsonBytes, level)}");

                if (item.NotesFollowing.Where(LevelOK).Any())
                    sequenceNotation.Add($"note over {item.To}:{string.Join("\\n", item.NotesFollowing.Where(LevelOK).Select(StripLevel)).Replace("\n", "\\n").Replace("\r", "")}");
            }

            var participantsNotation = participantsOnly
                .Select(item => $"participant {item.To}")
                .Distinct();

            retval.AppendJoin('\n', participantsNotation.Concat(sequenceNotation));

            return retval.ToString();
        }
    }
}
