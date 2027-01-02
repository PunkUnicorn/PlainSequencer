using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>What some data was at the time, as text, so that nothing can change it afterwards</summary>
    public class DataSnapshot
    {
        private const int MaxTitleLength = 60;

        /// <summary>Instead of pages of garbled characters</summary>
        private const string BinaryNote = "Binary data, which isn't shown here";

        private DataSnapshot() { }

        /// <summary>Text as it is, or anything else as json. Any binary data is only a note to say so</summary>
        public string Text { get; private init; }

        /// <summary>The first field of an object, how many items are in a list, or the first line of text. It can be blank, or long</summary>
        public string Title { get; private init; }

        public bool IsJson { get; private init; }

        /// <summary>The text is only a note to say so</summary>
        public bool IsBinary { get; private init; }

        /// <summary>How long it is as json, without any spacing</summary>
        public int JsonLength => jsonLength ?? CountWithoutSpacing(Text);
        /// <summary>Only if it can't be worked out from the text. Otherwise it's left until it's wanted, which is hardly ever, as the data can be very big</summary>
        private int? jsonLength;

        /// <summary>What the data is a picture of, if it's an image and was asked for. Otherwise null</summary>
        public ImageData Image { get; private init; }

        public static DataSnapshot Of(object data) => Of(data, null);

        private static DataSnapshot Of(object data, ImageData image)
        {
            var isBinary = LooksBinary(data);
            var isJson = data is not string && !isBinary;
            var converter = new BinaryConverter();
            var text = isBinary ? BinaryNote : data as string ?? JsonConvert.SerializeObject(data, Formatting.Indented, converter);

            return new DataSnapshot
            {
                Image = image,
                Text = text,
                Title = MakeTitle(data),
                IsBinary = isBinary,
                IsJson = isJson,
                jsonLength = isJson && !converter.HasFoundBinary ? null : JsonConvert.SerializeObject(data).Length
            };
        }

        /// <summary>How long json is without the spaces and new lines between its parts</summary>
        private static int CountWithoutSpacing(string json)
        {
            var count = 0;
            var isInText = false;
            for (var i = 0; i < json.Length; i++)
            {
                if (isInText || !char.IsWhiteSpace(json[i]))
                    count++;

                if (isInText && json[i] == '\\')
                {
                    // Whatever is after it is part of the text, even a quote
                    i++;
                    count++;
                }
                else if (json[i] == '"')
                    isInText = !isInText;
            }
            return count;
        }

        /// <summary>For data that may not be possible to show, which shouldn't stop a run</summary>
        /// <param name="isImageKept">Whether to look for an image</param>
        /// <param name="bytes">The exact bytes that the data was made from, if there are any, as an image can't be got back from text</param>
        public static DataSnapshot TryOf(object data, bool isImageKept = false, byte[] bytes = null)
        {
            try
            {
                return Of(data, isImageKept ? ImageData.Find(bytes ?? data as byte[]) ?? ImageData.Find(data as string) : null);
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

        /// <summary>Binary data that was read as text has both of these. Either can be in real text, such as zeros between filenames</summary>
        private static bool LooksBinary(object data) => data is byte[] || data is string text && text.Contains('\0') && text.Contains('\uFFFD');

        /// <summary>For binary data that is inside other data, such as a list of downloads</summary>
        private class BinaryConverter : JsonConverter
        {
            public bool HasFoundBinary { get; private set; }

            public override bool CanRead => false;

            public override bool CanConvert(Type type) => type == typeof(string) || type == typeof(byte[]);

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                var isBinary = LooksBinary(value);
                HasFoundBinary |= isBinary;
                writer.WriteValue(isBinary ? BinaryNote : (string)value);
            }

            public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer) => throw new NotSupportedException();
        }

        private static string MakeTitle(object data)
        {
            static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

            static string ShortenValue(object value) => value switch
            {
                JArray list => Count(list.Count, "item"),
                JObject obj => Count(obj.Count, "field"),
                JToken other => other.ToString(Formatting.None),
                // These are counted as they are, as turning all of them into json only for this can take a while
                IDictionary<string, object> obj => Count(obj.Count, "field"),
                IList list and not byte[] => Count(list.Count, "item"),
                _ => ShortenValue(ToToken(value))
            };

            static JToken ToToken(object value) => value is null ? JValue.CreateNull() : JToken.FromObject(value, JsonSerializer.Create(new JsonSerializerSettings { Converters = { new BinaryConverter() } }));

            if (data is null)
                return "null";

            if (LooksBinary(data))
                return BinaryNote;

            if (data is IDictionary<string, object> { Count: > 0 } fields)
                return $"\"{fields.First().Key}\": {ShortenValue(fields.First().Value)}";

            if (data is IList { Count: > 0 } and not JToken)
                return ShortenValue(data);

            var token = data is string text ? new JValue(text) : ToToken(data);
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
