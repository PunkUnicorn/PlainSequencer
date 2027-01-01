using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Globalization;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>What some data was at the time, as text, so that nothing can change it afterwards</summary>
    public class DataSnapshot
    {
        private const int MaxTitleLength = 60;

        private DataSnapshot() { }

        /// <summary>Text as it is, or anything else as json</summary>
        public string Text { get; private init; }

        /// <summary>The first field of an object, how many items are in a list, or the first line of text. It can be blank, or long</summary>
        public string Title { get; private init; }

        public bool IsJson { get; private init; }

        /// <summary>How long it is as json, without any spacing</summary>
        public int JsonLength { get; private init; }

        public static DataSnapshot Of(object data) => new DataSnapshot
        {
            Text = data as string ?? JsonConvert.SerializeObject(data, Formatting.Indented),
            Title = MakeTitle(data),
            IsJson = data is not string,
            JsonLength = JsonConvert.SerializeObject(data).Length
        };

        /// <summary>For data that may not be possible to show, which shouldn't stop a run</summary>
        public static DataSnapshot TryOf(object data)
        {
            try
            {
                return Of(data);
            }
            catch (Exception e)
            {
                return Of($"This can't be shown: {e.Message}");
            }
        }

        /// <summary>One line, short enough to be a title</summary>
        public static string Shorten(string text)
        {
            var line = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (line.Length <= MaxTitleLength)
                return line;

            // An emoji can be several characters long, so stop before one that wouldn't all fit. Only the start is looked at, as there can be a lot of text
            var cut = StringInfo.ParseCombiningCharacters(line[..MaxTitleLength]).Last(start => start <= MaxTitleLength - 3);
            return line[..cut] + "...";
        }

        public static string FirstLine(string text) => text.Split('\n').FirstOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? "";

        private static string MakeTitle(object data)
        {
            static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

            static string ShortenValue(JToken value) => value switch
            {
                JArray list => Count(list.Count, "item"),
                JObject obj => Count(obj.Count, "field"),
                _ => value.ToString(Formatting.None)
            };

            if (data is null)
                return "null";

            var token = data is string text ? new JValue(text) : JToken.FromObject(data);
            return token switch
            {
                JObject obj when obj.Count > 0 => $"\"{obj.Properties().First().Name}\": {ShortenValue(obj.Properties().First().Value)}",
                JArray list when list.Count > 0 => ShortenValue(list),
                JContainer => "",
                JValue value when value.Type == JTokenType.String => FirstLine((string)value),
                _ => ShortenValue(token)
            };
        }
    }
}
