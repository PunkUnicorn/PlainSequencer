using PlainSequencer.Recipe;
using PlainSequencer.Scriban;
using PlainSequencer.SideRuns;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlainSequencer.SequenceRecipeLoader
{
    /// <summary>
    /// Finds things in a recipe that work but might not be meant, for --check-recipe. Mistakes, which stop a recipe, are for <see cref="RecipeChecker"/>.
    /// A hint is only worth having if it's nearly always right, so when one of these isn't sure, it says nothing
    /// </summary>
    public class RecipeHints
    {
        // At the top of a recipe, before any step has started
        private static readonly string[] atTheStart = { "args", "command_args", "start_directory", "is_windows", "now" };

        /// <summary>Scriban's own functions that don't always give the same</summary>
        private const string CanChange = @"\b(date|random|uuid)\b";

        private readonly SequenceRecipe recipe;
        private readonly HashSet<string> variables;
        /// <summary>A variable's name can be a template, and then there's no telling what it is</summary>
        private readonly bool isEveryVariableKnown;
        private readonly Regex missingBrace;

        private RecipeHints(SequenceRecipe recipe)
        {
            this.recipe = recipe;

            var steps = (recipe.sequence ?? new()).Concat(recipe.fail_hole?.sequence ?? new()).Where(step => step is not null).ToArray();
            var names = steps.SelectMany(FindVariables).ToArray();
            variables = names.ToHashSet();
            isEveryVariableKnown = !names.Any(name => name.Contains("{{"));

            // Such as {model.x}}. JSON has }} too, but never straight after a name
            var starts = BuiltInNames.All.Concat(variables).Select(Regex.Escape);
            missingBrace = new Regex($@"\{{\s*(?:{string.Join("|", starts)})\b(?!\s*:)[^{{}}]*\}}\}}");
        }

        /// <summary>Includes the other recipes that this one uses, if they have been loaded</summary>
        public static IReadOnlyList<string> Find(SequenceRecipe recipe)
        {
            var all = SideRecipes.All(recipe).ToArray();
            var files = new Dictionary<SequenceRecipe, string>();
            foreach (var side in all.SelectMany(SideRecipes.StepsWithSides).Select(step => step.GetSideRecipe()).Where(side => side.Loaded is not null))
                files.TryAdd(side.Loaded, side.file.Trim());

            return all.SelectMany(each => new RecipeHints(each).Find()
                .Select(hint => files.TryGetValue(each, out var file) ? $"In {file}: {hint}" : hint)).ToArray();
        }

        private IEnumerable<string> Find()
            => FindInTemplates(recipe, item: null).Select(hint => $"The recipe {hint}")
                .Concat(FindInFailHole(recipe.fail_hole))
                .Concat(RecipeChecker.FindInSteps(recipe.sequence, "", FindInStep))
                .Concat(RecipeChecker.FindInSteps(recipe.fail_hole?.sequence, RecipeChecker.InTheFailHole, FindInStep));

        private static IEnumerable<string> FindInFailHole(SequenceRecipe.FailHole hole)
        {
            if (hole is { sequence.Count: > 0, is_fail_to_sequence: false } && !hole.IsFailToSequenceLeftOut())
                yield return "The fail_hole has is_fail_to_sequence: false, so its sequence is ignored";
        }

        private IEnumerable<string> FindInStep(SequenceItem item)
        {
            if (item is null)
                yield break;

            var fanOutSettings = RecipeChecker.FindFanOutSettings(item).ToArray();
            if (fanOutSettings.Any() && !item.is_fan_out && !item.IsFanOutLeftOut())
                yield return $"has is_fan_out: false, so its {RecipeChecker.JoinWithAnd(fanOutSettings)} {(fanOutSettings.Length > 1 ? "are" : "is")} ignored";

            if (RecipeChecker.FindBodies(item.http).FirstOrDefault() is string body && item.http.IsMethodLeftOut())
                yield return $"has an http {body} but no method, so it's sent as a get. To send it as a post, add method: post";

            // If it has anything else in it, that could be what changes, such as the time
            var until = item.repeat_until ?? "";
            if (string.IsNullOrWhiteSpace(item.repeat_model) && ScribanUtil.FindNames(until).Used.Distinct().ToArray() is ["model"] && !Regex.IsMatch(until, CanChange))
                yield return $"uses only model in repeat_until, which every go has the same of, so the answer is the same after every go. For what each go gives, use this_model";

            var template = item.transform?.new_model_template ?? "";
            var used = ScribanUtil.FindNames(template).Used.ToArray();
            if (until.Length > 0 && string.IsNullOrWhiteSpace(item.repeat_model) && used.Any() && !used.Intersect(new[] { "repeat_no", "now", "step" }).Any() && !Regex.IsMatch(template, CanChange))
                yield return "is a transform with a repeat_until but no repeat_model, so every go gives the same result. For each go to carry on from the last, add repeat_model: '{{this_model}}'";

            foreach (var name in FindVariables(item).Where(ScribanUtil.IsScribansOwn).Distinct())
                yield return $"has a variable called {name}, which replaces Scriban's own {name} in later steps";

            if (FindArgsNotGiven(item.GetSideRecipe()) is { Length: > 0 } notGiven)
                yield return $"doesn't give {item.GetSideRecipe().file.Trim()} a value for {RecipeChecker.JoinWithAnd(notGiven.Select(name => $"args.{name}"))}, so {(notGiven.Length > 1 ? "they're" : "it's")} blank there";

            foreach (var hint in FindInTemplates(item, item))
                yield return hint;
        }

        private static IEnumerable<string> FindVariables(SequenceItem item)
        {
            foreach (var variable in item.new_variables ?? new())
                yield return variable.Key?.Trim() ?? "";

            if (item.load is null)
                yield break;

            if (!string.IsNullOrWhiteSpace(item.load.variable_name))
                yield return item.load.variable_name;
            else
                foreach (var name in RecipeChecker.FindLoads(item.load))
                    yield return name;
        }

        /// <summary>The args that another recipe uses as if they're always there</summary>
        private static string[] FindArgsNotGiven(SideRecipe side)
        {
            if (side?.Loaded is null)
                return Array.Empty<string>();

            // A blank one of these is the same as leaving it out, so that it can come from an arg that wasn't given
            string[] canBeBlank = { nameof(SequenceItem.skip_if), nameof(SequenceRecipe.run_id), nameof(SequenceRecipe.name), nameof(SequenceRecipe.working_directory),
                nameof(SequenceRecipe.command_directory), nameof(SequenceRecipe.python_exec), nameof(SequenceRecipe.browser_channel), nameof(SequenceRecipe.browser_executable_path) };

            return new object[] { side.Loaded }.Concat(side.Loaded.sequence ?? new()).Concat(side.Loaded.fail_hole?.sequence ?? new())
                .SelectMany(RecipeTemplates.In)
                .Where(template => !template.IsOnlyForShow && !canBeBlank.Contains(template.Setting))
                .SelectMany(template => ScribanUtil.FindNames(template.Text).ArgsNeeded)
                .Except((side.args ?? new()).Select(arg => arg.Key?.Trim()))
                .ToArray();
        }

        private IEnumerable<string> FindInTemplates(object settings, SequenceItem item)
        {
            foreach (var template in RecipeTemplates.In(settings))
            {
                if (template.IsOnlyForShow && ScribanUtil.FindMistake(template.Text) is string mistake)
                    yield return $"has a broken template in {template.Setting}, so {(IsDisplayImage(template.Setting) || IsAskPicture(template.Setting) ? "there's no image to show" : "its default is used instead")}. It's at {mistake}";

                foreach (var text in ScribanUtil.FindPlainText(template.Text).SelectMany(text => missingBrace.Matches(text)).Select(match => match.Value).Distinct())
                    yield return $"has {text} in {template.Setting}, which is only text. It needs another {{ at the start to be a template";

                var has = item is not null ? InAStep(item, template.Setting) : InTheRecipe(template.Setting);
                foreach (var name in ScribanUtil.FindNames(template.Text).Used.Where(name => !has.Contains(name)))
                {
                    if (BuiltInNames.All.Contains(name))
                        yield return $"uses {name} in {template.Setting}, which doesn't have it, so it's always blank there";
                    else if (isEveryVariableKnown)
                        yield return $"uses {name} in {template.Setting}, but nothing in the recipe has that name, so it's always blank";
                }
            }
        }

        /// <summary>The names that a setting at the top of the recipe has</summary>
        private IEnumerable<string> InTheRecipe(string setting) => setting switch
        {
            nameof(SequenceRecipe.run_id) => atTheStart,
            nameof(SequenceRecipe.name) or nameof(SequenceRecipe.working_directory) => atTheStart.Append("run_id"),
            nameof(SequenceRecipe.command_directory) => atTheStart.Append("run_id").Append("working_directory"),
            _ => Usual
        };

        private IEnumerable<string> Usual => BuiltInNames.All.Except(BuiltInNames.OnlyInSome).Concat(variables);

        /// <summary>Each one in the list is a setting of its own</summary>
        private static bool IsDisplayImage(string setting) => setting.StartsWith($"{nameof(SequenceItem.display_image)}[");

        private static bool IsAskPicture(string setting) => setting.StartsWith($"{nameof(SequenceItem.ask)}.{nameof(Ask.picture)}[");

        /// <summary>The names that a step's setting has, such as http.saves[0].filename</summary>
        private IEnumerable<string> InAStep(SequenceItem item, string setting)
        {
            // Not a step that is only a save, which has no result of its own yet
            var isSaveInside = Regex.IsMatch(setting, @"^\w+\.saves?\b") && !setting.EndsWith(".breadcrumb");
            var isForTheLine = Regex.IsMatch(setting, @"^(\w+_breadcrumb|display_title|display_model_title)$");

            var isAfterResult = isSaveInside || setting.StartsWith("new_variables[") || IsDisplayImage(setting) || setting is nameof(SequenceItem.repeat_until) or nameof(SequenceItem.repeat_model);

            return Usual
                .Concat(isAfterResult ? new[] { "this_model" } : Array.Empty<string>())
                .Concat(isAfterResult && item.http is not null ? new[] { "response" } : Array.Empty<string>())
                .Concat(setting.StartsWith("browser.actions[") || (isSaveInside && setting.StartsWith("browser.")) ? new[] { "read" } : Array.Empty<string>())
                .Concat(isForTheLine ? new[] { "breadcrumb" } : Array.Empty<string>());
        }
    }
}
