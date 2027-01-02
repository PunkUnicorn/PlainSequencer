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

        /// <summary>Instead of pages of garbled characters</summary>
        private const string BinaryNote = "Binary data, which isn't shown here";

        private static readonly JsonSerializerSettings withoutBinary = new JsonSerializerSettings { Converters = { new BinaryConverter() } };

        private DataSnapshot() { }

        /// <summary>Text as it is, or anything else as json. Any binary data is only a note to say so</summary>
        public string Text { get; private init; }

        /// <summary>The first field of an object, how many items are in a list, or the first line of text. It can be blank, or long</summary>
        public string Title { get; private init; }

        public bool IsJson { get; private init; }

        /// <summary>The text is only a note to say so</summary>
        public bool IsBinary { get; private init; }

        /// <summary>How long it is as json, without any spacing</summary>
        public int JsonLength { get; private init; }

        /// <summary>What the data is a picture of, if it's an image and was asked for. Otherwise null</summary>
        public ImageData Image { get; private init; }

        public static DataSnapshot Of(object data) => Of(data, null);

        private static DataSnapshot Of(object data, ImageData image) => new DataSnapshot
        {
            Image = image,
            Text = LooksBinary(data) ? BinaryNote : data as string ?? JsonConvert.SerializeObject(data, Formatting.Indented, withoutBinary),
            Title = MakeTitle(data),
            IsBinary = LooksBinary(data),
            IsJson = data is not string && !LooksBinary(data),
            JsonLength = JsonConvert.SerializeObject(data).Length
        };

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
            public override bool CanRead => false;

            public override bool CanConvert(Type type) => type == typeof(string) || type == typeof(byte[]);

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => writer.WriteValue(LooksBinary(value) ? BinaryNote : (string)value);

            public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer) => throw new NotSupportedException();
        }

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

            if (LooksBinary(data))
                return BinaryNote;

            var token = data is string text ? new JValue(text) : JToken.FromObject(data, JsonSerializer.Create(withoutBinary));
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
