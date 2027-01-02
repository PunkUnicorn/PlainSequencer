using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceRecipeLoader
{
    /// <summary>The recipe has settings that don't exist, such as typos. The message lists all of them</summary>
    public class UnknownSettingsException : Exception
    {
        public UnknownSettingsException(string message) : base(message) { }
    }

    public static class StrictDeserializer
    {
        // The same names that Newtonsoft matches when it deserialises, so whatever isn't found here would have been ignored
        private static readonly IContractResolver contracts = new DefaultContractResolver();

        /// <summary>
        /// Deserialises json, and throws an <see cref="UnknownSettingsException"/> if any of it doesn't belong to T.
        /// Names starting with an underscore are left alone, so recipes can use them for notes
        /// </summary>
        public static T Deserialize<T>(string json)
        {
            T result;
            try
            {
                result = JsonConvert.DeserializeObject<T>(json);
            }
            catch (JsonSerializationException) when (FindNotLists(JToken.Parse(json), typeof(T)).FirstOrDefault() is { Property: not null } notList)
            {
                var example = notList.ItemType == typeof(KeyValuePair<string, string>) ? ", such as - { key: city, value: Rome }" : "";
                throw new JsonSerializationException($"{Describe(notList.Property).Trim()} has to be a list. In yaml each item starts with a dash{example}");
            }

            if (result is null)
                return result;

            var unknown = FindUnknown(JToken.Parse(json), typeof(T)).Select(Describe).ToArray();
            if (unknown.Any())
                throw new UnknownSettingsException($"Unknown settings in the recipe:\n{string.Join("\n", unknown)}");

            return result;
        }

        /// <summary>Settings that have to be a list, but aren't written as one. Newtonsoft's error for it is long, and is about C# types</summary>
        private static IEnumerable<(JProperty Property, Type ItemType)> FindNotLists(JToken token, Type type)
        {
            var contract = contracts.ResolveContract(type);

            if (token is JArray array && contract is JsonArrayContract arrayContract)
                return array.SelectMany(item => FindNotLists(item, arrayContract.CollectionItemType));

            if (token is not JObject obj || contract is not JsonObjectContract objectContract)
                return Enumerable.Empty<(JProperty, Type)>();

            return obj.Properties()
                .Select(property => (Property: property, Setting: objectContract.Properties.GetClosestMatchProperty(property.Name)))
                .Where(found => found.Setting is not null)
                .SelectMany(found =>
                    // One with a converter can be written in other ways too
                    contracts.ResolveContract(found.Setting.PropertyType) is JsonArrayContract { Converter: null } list && found.Property.Value is not (JArray or JValue { Value: null })
                        ? new[] { (found.Property, list.CollectionItemType) }
                        : FindNotLists(found.Property.Value, found.Setting.PropertyType));
        }

        private static IEnumerable<JProperty> FindUnknown(JToken token, Type type)
        {
            var contract = contracts.ResolveContract(type);

            if (token is JArray array && contract is JsonArrayContract arrayContract)
                return array.SelectMany(item => FindUnknown(item, arrayContract.CollectionItemType));

            if (token is JObject obj && contract is JsonObjectContract objectContract)
                return obj.Properties()
                    .Where(property => !property.Name.StartsWith("_"))
                    .SelectMany(property =>
                    {
                        var setting = objectContract.Properties.GetClosestMatchProperty(property.Name);
                        return setting is null
                            ? new[] { property }
                            : FindUnknown(property.Value, setting.PropertyType);
                    });

            return Enumerable.Empty<JProperty>();
        }

        private static string Describe(JProperty property)
        {
            // The nearest thing in a sequence is the step it belongs to
            var step = property.Ancestors().OfType<JObject>()
                .FirstOrDefault(ancestor => ancestor.Parent?.Parent is JProperty list && list.Name.Equals("sequence", StringComparison.OrdinalIgnoreCase));
            var stepName = step?.GetValue("name", StringComparison.OrdinalIgnoreCase);

            return stepName is null
                ? $"  {property.Path}"
                : $"  {property.Path} (in step '{stepName}')";
        }
    }
}
