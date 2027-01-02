using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Stuff
{
    /// <summary>A setting that can be some text or a list of it. It's written the same way that it was read, apart from a list of one</summary>
    [JsonConverter(typeof(Converter))]
    public class OneOrMore : List<string>
    {
        private class Converter : JsonConverter<OneOrMore>
        {
            public override OneOrMore ReadJson(JsonReader reader, Type type, OneOrMore existing, bool hasExisting, JsonSerializer serializer)
            {
                var path = reader.Path;
                var token = JToken.Load(reader);
                if (token.Type == JTokenType.Null)
                    return null;

                var retval = new OneOrMore();
                foreach (var item in token is JArray list ? list : Enumerable.Repeat(token, 1))
                    retval.Add(item is JValue value ? value.ToString() : throw new JsonSerializationException($"{path} has to be text, or a list of text"));
                return retval;
            }

            public override void WriteJson(JsonWriter writer, OneOrMore value, JsonSerializer serializer)
            {
                if (value.Count == 1)
                    writer.WriteValue(value[0]);
                else
                    JToken.FromObject(value.ToArray()).WriteTo(writer);
            }
        }
    }
}
