using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;

namespace PlainSequencer.SequenceRecipeLoader
{
    /// <summary>
    /// Finds settings that can't be used together, steps with nothing to do, and variables with a built-in name, before any of the recipe runs. Otherwise some of the recipe would be ignored
    /// </summary>
    public static class RecipeChecker
    {
        /// <returns>All of the mistakes, or null if there are none</returns>
        public static string FindProblems(SequenceRecipe recipe)
        {
            var problems = FindSettingProblems(recipe)
                .Concat(FindProblems(recipe.sequence, ""))
                .Concat(FindProblems(recipe.fail_hole?.sequence, " in the fail hole"))
                .ToArray();

            return problems.Any()
                ? $"Mistakes in the recipe:\n{string.Join("\n", problems.Select(problem => $"  {problem}"))}"
                : null;
        }

        private static IEnumerable<string> FindSettingProblems(SequenceRecipe recipe)
        {
            if (!string.IsNullOrWhiteSpace(recipe.browser_channel) && !string.IsNullOrWhiteSpace(recipe.browser_executable_path))
                yield return "The recipe has browser_channel and browser_executable_path. They both choose the browser, so only use one";
        }

        private static IEnumerable<string> FindProblems(List<SequenceItem> sequence, string place)
            => (sequence ?? new()).SelectMany((item, index) => FindProblems(item)
                .Select(problem => $"{(string.IsNullOrWhiteSpace(item?.name) ? $"Step {index + 1}" : $"'{item.name}'")}{place} {problem}"));

        private static IEnumerable<string> FindProblems(SequenceItem item)
        {
            var kinds = StepType.All.Where(type => item is not null && type.GetSettings(item) is not null).ToArray();

            if (kinds.Length == 0)
                yield return $"has nothing to do. It needs one of {string.Join(", ", StepType.All.Select(type => type.Name))}";

            if (kinds.Length > 1)
                yield return $"has {JoinWithAnd(kinds.Select(type => type.Name))}. A step can only be one kind, so make each a step of its own{SaveHint(item, kinds)}";

            var loads = FindLoads(item?.load).ToArray();
            if (loads.Length > 1)
                yield return $"has a load with {JoinWithAnd(loads)}. A load can only be of one file, so make each a step of its own";

            if (FindMethodProblem(item?.http) is string methodProblem)
                yield return methodProblem;

            if (item?.fan_out_max_at_once < 1)
                yield return $"has a fan_out_max_at_once of {item.fan_out_max_at_once}. It must be at least 1, which is one at a time";

            if (item is not null && item.is_fan_out && item.is_display_off)
                yield return "has is_fan_out and is_display_off. A step that fans out is where the picture splits, so it has to be drawn";

            // With is_fan_out: false it's a choice, such as to try the step without its fan out
            var fanOutSettings = FindFanOutSettings(item).ToArray();
            if (fanOutSettings.Any() && item.IsFanOutLeftOut())
                yield return $"has a {(fanOutSettings.Length > 1 ? JoinWithAnd(fanOutSettings) : fanOutSettings[0])}, but not is_fan_out: true";

            foreach (var problem in FindVariableNames(item).Select(BuiltInNames.FindProblem).Where(problem => problem is not null).Distinct())
                yield return $"has {problem}";
        }

        private static string FindMethodProblem(Http http)
        {
            if (http is null)
                return null;

            if (http.method.Equals("connect", StringComparison.OrdinalIgnoreCase))
                return "has a method of connect. That asks a proxy for a connection, instead of making a request, so a step can't use it";

            try
            {
                _ = new HttpMethod(http.method);
                return null;
            }
            catch (FormatException)
            {
                return $"has a method of '{http.method}', which isn't an http method. It must be one word, such as get or post";
            }
        }

        /// <summary>A name in new_variables can be a template. What those give is checked when the step runs</summary>
        private static IEnumerable<string> FindVariableNames(SequenceItem item)
            => (item?.new_variables?.Select(variable => variable.Key?.Trim()) ?? Enumerable.Empty<string>())
                .Append(item?.load?.variable_name)
                .Where(name => name is not null);

        private static IEnumerable<string> FindFanOutSettings(SequenceItem item)
        {
            if (!string.IsNullOrWhiteSpace(item?.fan_out_model))
                yield return nameof(SequenceItem.fan_out_model);

            if (item?.fan_out_max_at_once is not null)
                yield return nameof(SequenceItem.fan_out_max_at_once);
        }

        /// <summary>A save beside the step's kind, instead of inside it, is an easy mistake to make</summary>
        private static string SaveHint(SequenceItem item, StepType[] kinds)
        {
            var others = kinds.Where(type => type.GetSettings(item) is not Save).ToArray();

            return others.Length == 1 && others[0].GetSettings(item) is IStepSettingsWithSaves
                ? $". To save the result of the {others[0].Name}, put the save inside it"
                : "";
        }

        /// <summary>In these, blank is the same as leaving it out</summary>
        private static IEnumerable<string> FindLoads(Load load) => new[]
            {
                (Name: nameof(Load.csv), Filename: load?.csv),
                (Name: nameof(Load.json), Filename: load?.json),
                (Name: nameof(Load.text), Filename: load?.text),
                (Name: nameof(Load.binary), Filename: load?.binary)
            }
            .Where(file => !string.IsNullOrWhiteSpace(file.Filename))
            .Select(file => file.Name);

        private static string JoinWithAnd(IEnumerable<string> names)
        {
            var all = names.ToArray();
            return $"{string.Join(", ", all[..^1])} and {all[^1]}";
        }
    }
}
