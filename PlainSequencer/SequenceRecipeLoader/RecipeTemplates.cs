using PlainSequencer.Recipe;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace PlainSequencer.SequenceRecipeLoader
{
    /// <param name="Setting">Where it is, such as http.saves[0].filename</param>
    /// <param name="IsOnlyForShow">A mistake in it gives a default, and never fails the step, such as a breadcrumb</param>
    public record RecipeTemplate(string Setting, string Text, bool IsOnlyForShow);

    /// <summary>Finds the settings that are templates. They all are, apart from those with a <see cref="TextIsAttribute"/> that says otherwise</summary>
    public static class RecipeTemplates
    {
        /// <param name="settings">A step, or a recipe. A recipe's steps aren't included, so that each can be named in its own mistakes</param>
        public static IEnumerable<RecipeTemplate> In(object settings) => Find(settings, "", null);

        private static IEnumerable<RecipeTemplate> Find(object value, string path, TextKind? kind) => value switch
        {
            null or List<SequenceItem> => Enumerable.Empty<RecipeTemplate>(),
            string text => kind is TextKind.Plain ? Enumerable.Empty<RecipeTemplate>() : new[] { new RecipeTemplate(path, text, kind is TextKind.OnlyForShow) },
            KeyValuePair<string, string> pair => Find(pair.Key, $"{path}.key", kind is TextKind.PlainKeys ? TextKind.Plain : kind).Concat(Find(pair.Value, $"{path}.value", kind)),
            IEnumerable list => list.Cast<object>().SelectMany((item, index) => Find(item, $"{path}[{index}]", kind)),
            _ when value.GetType().Namespace == typeof(SequenceRecipe).Namespace => FindInSection(value, path),
            _ => Enumerable.Empty<RecipeTemplate>()
        };

        private static IEnumerable<RecipeTemplate> FindInSection(object section, string path)
            => section.GetType().GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(member => member is FieldInfo or PropertyInfo)
                .SelectMany(member => Find(
                    member is FieldInfo field ? field.GetValue(section) : ((PropertyInfo)member).GetValue(section),
                    path.Length == 0 ? member.Name : $"{path}.{member.Name}",
                    member.GetCustomAttribute<TextIsAttribute>()?.Kind));
    }
}
