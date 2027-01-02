using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceRecipeLoader
{
    /// <summary>
    /// Finds settings that can't be used together, steps with nothing to do, a fail hole that never runs, variables with a built-in name, and broken templates, before any of the recipe runs. Otherwise some of the recipe would be ignored
    /// </summary>
    public static class RecipeChecker
    {
        internal const string InTheFailHole = " in the fail hole";

        /// <summary>The most that dotnet's HttpClient can have, which is nearly 25 days</summary>
        private const int MostTimeoutSeconds = int.MaxValue / 1000;

        /// <returns>All of the mistakes, or null if there are none</returns>
        public static string FindProblems(SequenceRecipe recipe)
        {
            var problems = FindSettingProblems(recipe)
                .Concat(FindProblems(recipe.sequence, ""))
                .Concat(FindProblems(recipe.fail_hole?.sequence, InTheFailHole))
                .ToArray();

            return problems.Any()
                ? $"Mistakes in the recipe:\n{string.Join("\n", problems.Select(problem => $"  {problem}"))}"
                : null;
        }

        private static IEnumerable<string> FindSettingProblems(SequenceRecipe recipe)
        {
            if (recipe.sequence is not { Count: > 0 })
                yield return "The recipe has no steps. They go in its sequence";

            if (!string.IsNullOrWhiteSpace(recipe.browser_channel) && !string.IsNullOrWhiteSpace(recipe.browser_executable_path))
                yield return "The recipe has browser_channel and browser_executable_path. They both choose the browser, so only use one";

            if (recipe.client_timeout_seconds is < 1 or > MostTimeoutSeconds)
                yield return $"The recipe has a client_timeout_seconds of {recipe.client_timeout_seconds}. It must be from 1 to {MostTimeoutSeconds}";

            // With is_fail_to_sequence: false it's a choice, as is_fan_out: false is
            if (recipe.fail_hole is { sequence.Count: > 0 } hole && hole.IsFailToSequenceLeftOut())
                yield return "The fail_hole has a sequence, but not is_fail_to_sequence: true";

            foreach (var problem in FindTemplateProblems(recipe))
                yield return $"The recipe {problem}";
        }

        private static IEnumerable<string> FindProblems(List<SequenceItem> sequence, string place)
            => FindInSteps(sequence, place, FindProblems);

        /// <param name="find">What to say about a step, which goes after the step's name</param>
        internal static IEnumerable<string> FindInSteps(List<SequenceItem> sequence, string place, Func<SequenceItem, IEnumerable<string>> find)
            => (sequence ?? new()).SelectMany((item, index) => find(item)
                .Select(problem => $"{(string.IsNullOrWhiteSpace(item?.name) ? $"Step {index + 1}" : $"'{item.name}'")}{place} {problem}"));

        private static IEnumerable<string> FindProblems(SequenceItem item)
        {
            var kinds = StepType.All.Where(type => item is not null && type.GetSettings(item) is not null).ToArray();

            if (kinds.Length == 0 && !HasPointWithoutKind(item))
                yield return $"has nothing to do. It needs one of {string.Join(", ", StepType.All.Select(type => type.Name))}. Without one, it needs is_fan_out or new_variables";

            if (kinds.Length > 1)
                yield return $"has {JoinWithAnd(kinds.Select(type => type.Name))}. A step can only be one kind, so make each a step of its own{SaveHint(item, kinds)}";

            var loads = FindLoads(item?.load).ToArray();
            if (loads.Length > 1)
                yield return $"has a load with {JoinWithAnd(loads)}. A load can only be of one file, so make each a step of its own";

            if (FindMethodProblem(item?.http) is string methodProblem)
                yield return methodProblem;

            // What a template gives is checked when the step runs
            if (ExpectedStatus.FindProblem((item?.http?.expect_status ?? new()).Where(text => !(text ?? "").Contains("{{"))) is string statusProblem)
                yield return statusProblem;

            foreach (var problem in FindBodyProblems(item?.http))
                yield return problem;

            if (IsOnlyText(item?.skip_if))
                yield return $"has a skip_if of {item.skip_if.Trim()}, which is only text. Put it in braces, as in '{{{{model.total == 0}}}}'";

            foreach (var problem in FindRepeatProblems(item, kinds))
                yield return problem;

            if (item?.max_retries < 0)
                yield return $"has a max_retries of {item.max_retries}. It can't be less than 0, which is no retries";

            if (item?.take_only_n < 0)
                yield return $"has a take_only_n of {item.take_only_n}. It can't be less than 0";

            if (item?.fan_out_max_at_once < 1)
                yield return $"has a fan_out_max_at_once of {item.fan_out_max_at_once}. It must be at least 1, which is one at a time";

            if (item is not null && item.is_fan_out && item.is_display_off)
                yield return "has is_fan_out and is_display_off. A step that fans out is where the picture splits, so it has to be drawn";

            foreach (var problem in FindAskProblems(item?.ask))
                yield return problem;

            foreach (var problem in FindSideRecipeProblems(item?.GetSideRecipe()))
                yield return problem;

            // With is_fan_out: false it's a choice, such as to try the step without its fan out
            var fanOutSettings = FindFanOutSettings(item).ToArray();
            if (fanOutSettings.Any() && item.IsFanOutLeftOut())
                yield return $"has a {JoinWithAnd(fanOutSettings)}, but not is_fan_out: true";

            foreach (var problem in FindVariableNames(item).Select(BuiltInNames.FindProblem).Where(problem => problem is not null).Distinct())
                yield return $"has {problem}";

            foreach (var problem in FindTemplateProblems(item))
                yield return problem;
        }

        /// <summary>A mistake in one that is only for show never fails a step, so it doesn't stop the recipe either</summary>
        private static IEnumerable<string> FindTemplateProblems(object settings)
            => RecipeTemplates.In(settings)
                .Where(template => !template.IsOnlyForShow)
                .Select(template => (template.Setting, Mistake: ScribanUtil.FindMistake(template.Text)))
                .Where(found => found.Mistake is not null)
                .Select(found => $"has a broken template in {found.Setting}, at {found.Mistake}");

        /// <summary>Without the braces it's only text, which is easy to forget in a condition</summary>
        private static bool IsOnlyText(string condition)
            => !string.IsNullOrWhiteSpace(condition) && !condition.Contains("{{") && !bool.TryParse(condition.Trim(), out _);

        /// <summary>
        /// Whether a step with no kind still does something, rather than being one whose kind was forgotten.
        /// With is_fan_out: false it's a fan out that is turned off. Leaving is_fan_out out has a mistake of its own
        /// </summary>
        private static bool HasPointWithoutKind(SequenceItem item)
            => item is not null && (!item.IsFanOutLeftOut() || FindFanOutSettings(item).Any() || item.new_variables is { Count: > 0 });

        private static IEnumerable<string> FindRepeatProblems(SequenceItem item, StepType[] kinds)
        {
            if (item is null)
                yield break;

            var isRepeated = !string.IsNullOrWhiteSpace(item.repeat_until);
            if (isRepeated && kinds.Length <= 1 && !StepType.Of(item).CanRepeat)
                yield return $"{(kinds.Length == 0 ? "has no kind," : $"is a {kinds[0].Name}")} with a repeat_until. Only {JoinWithAnd(StepType.All.Where(type => type.CanRepeat).Select(type => type.Name))} steps can repeat";

            if (IsOnlyText(item.repeat_until))
                yield return $"has a repeat_until of {item.repeat_until.Trim()}, which is only text. Put it in braces, as in '{{{{this_model.status == \"ready\"}}}}'";

            if (item.max_repeats < 1)
                yield return $"has a max_repeats of {item.max_repeats}. It must be at least 1, which is only the first go";

            if (item.repeat_wait_seconds < 0)
                yield return $"has a repeat_wait_seconds of {item.repeat_wait_seconds}. It can't be less than 0, which is no wait";

            var details = new[]
                {
                    (Name: nameof(item.repeat_model), IsSet: !string.IsNullOrWhiteSpace(item.repeat_model)),
                    (Name: nameof(item.max_repeats), IsSet: item.max_repeats is not null),
                    (Name: nameof(item.repeat_wait_seconds), IsSet: item.repeat_wait_seconds is not null)
                }
                .Where(setting => setting.IsSet).Select(setting => setting.Name).ToArray();
            if (details.Any() && !isRepeated)
                yield return $"has a {JoinWithAnd(details)}, but no repeat_until";
        }

        /// <summary>What a template gives is checked when the step runs</summary>
        private static IEnumerable<string> FindAskProblems(Ask ask)
        {
            if (ask is null)
                yield break;

            if (string.IsNullOrWhiteSpace(ask.question))
                yield return "has an ask with no question";

            if (ask.max_wait_seconds < 1)
                yield return $"has a max_wait_seconds of {ask.max_wait_seconds}. It must be at least 1. To wait for as long as it takes, leave it out";

            if (ask.choices is null)
                yield break;

            if (ask.choices.All(string.IsNullOrWhiteSpace))
                yield return "has choices with nothing in them. For an answer that can be any text, leave them out";
            else if (!string.IsNullOrWhiteSpace(ask.default_answer) && !ask.choices.Append(ask.default_answer).Any(text => text?.Contains("{{") ?? false)
                && !ask.choices.Any(choice => choice?.Trim() == ask.default_answer.Trim()))
                yield return $"has a default_answer of {ask.default_answer.Trim()}, which isn't one of its choices: {string.Join(", ", ask.choices)}";
        }

        /// <summary>Whether its file is there, and any good, is for SideRecipes</summary>
        private static IEnumerable<string> FindSideRecipeProblems(SideRecipe side)
        {
            if (side is null)
                yield break;

            if (string.IsNullOrWhiteSpace(side.file))
                yield return "has no file. It needs the filename of the other recipe";
            else if (side.file.Contains("{{"))
                yield return $"has a file of {side.file.Trim()}. It can't be a template, as the other recipe is checked before anything runs. To choose between recipes, give a step for each of them a skip_if";

            var names = (side.args ?? new()).Select(arg => arg.Key?.Trim() ?? "").ToArray();
            if (names.Contains(""))
                yield return "has args with a blank key";
            foreach (var name in names.Where(name => name.Contains('=')))
                yield return $"has args with a key of {name}. It can't have a = in it";
            foreach (var name in names.GroupBy(name => name).Where(same => same.Key != "" && same.Count() > 1))
                yield return $"has args with two values for {name.Key}";
        }

        /// <summary>A method can be a template. What those give is checked when the step runs</summary>
        private static string FindMethodProblem(Http http)
            => http is null || http.method.Contains("{{") ? null : SequenceItemHttp.FindMethodProblem(http.method);

        private static IEnumerable<string> FindBodyProblems(Http http)
        {
            if (http is null)
                yield break;

            var bodies = FindBodies(http).ToArray();
            if (bodies.Length > 1)
                yield return $"has an http with {JoinWithAnd(bodies)}. Only one of them can be sent";

            if (!SequenceItemHttp.HasForm(http))
                yield break;

            if (!string.IsNullOrWhiteSpace(http.content_type))
                yield return "has an http with content_type and form. A form is always multipart/form-data, so leave out the content_type. Each entry of the form can have one of its own";

            foreach (var (entry, index) in http.form.Select((entry, index) => (entry, index)))
            {
                var place = $"has {(string.IsNullOrWhiteSpace(entry?.key) ? $"entry {index + 1}" : $"'{entry.key.Trim()}'")} in its form";
                var hasFile = !string.IsNullOrWhiteSpace(entry?.file);
                if (hasFile && !string.IsNullOrEmpty(entry.value))
                    yield return $"{place} with value and file. It can only have one of them";
                else if (!hasFile && entry?.value is null)
                    yield return $"{place} with no value or file. If it's meant to be blank, use value: ''";
                else if (!hasFile && !string.IsNullOrWhiteSpace(entry.filename))
                    yield return $"{place} with a filename but no file. The file is what to upload, and the filename is only what to call it";
            }
        }

        /// <summary>The settings that say what an http step sends. In these, blank is the same as leaving it out</summary>
        internal static IEnumerable<string> FindBodies(Http http)
        {
            if (!string.IsNullOrWhiteSpace(http?.body))
                yield return nameof(Http.body);

            if (http is not null && SequenceItemHttp.HasBodyFile(http))
                yield return nameof(Http.body_file);

            if (http is not null && SequenceItemHttp.HasForm(http))
                yield return nameof(Http.form);
        }

        /// <summary>A name in new_variables can be a template. What those give is checked when the step runs</summary>
        private static IEnumerable<string> FindVariableNames(SequenceItem item)
            => (item?.new_variables?.Select(variable => variable.Key?.Trim()) ?? Enumerable.Empty<string>())
                .Append(item?.load?.variable_name)
                .Where(name => name is not null);

        internal static IEnumerable<string> FindFanOutSettings(SequenceItem item)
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
        internal static IEnumerable<string> FindLoads(Load load) => new[]
            {
                (Name: nameof(Load.csv), Filename: load?.csv),
                (Name: nameof(Load.json), Filename: load?.json),
                (Name: nameof(Load.text), Filename: load?.text),
                (Name: nameof(Load.binary), Filename: load?.binary)
            }
            .Where(file => !string.IsNullOrWhiteSpace(file.Filename))
            .Select(file => file.Name);

        internal static string JoinWithAnd(IEnumerable<string> names)
        {
            var all = names.ToArray();
            return all.Length == 1 ? all[0] : $"{string.Join(", ", all[..^1])} and {all[^1]}";
        }
    }
}
