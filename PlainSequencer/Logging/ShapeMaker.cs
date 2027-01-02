using Newtonsoft.Json.Linq;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlainSequencer.Logging
{
    /// <summary>What is known about a step before it runs</summary>
    public class ShapeRecord
    {
        /// <summary>The template for the list it fans out over, or null if it doesn't</summary>
        public string ForEach { get; init; }

        /// <summary>The template for when to skip it, or null</summary>
        public string SkipIf { get; init; }

        /// <summary>The template for when to stop repeating it, or null if it doesn't</summary>
        public string RepeatUntil { get; init; }

        /// <summary>Its settings as they are in the recipe, without those that are only the defaults</summary>
        public DataSnapshot Settings { get; init; }
    }

    /// <summary>
    /// Makes a record of a recipe that hasn't been run, for --draw-recipe. So that the same writers can draw it, each step is there once, in order, and has a <see cref="StepRecord.Shape"/> instead of its data
    /// </summary>
    public class ShapeMaker
    {
        /// <summary>A recipe that several steps use is only made once</summary>
        private readonly Dictionary<SequenceRecipe, RunRecord> made = new();

        private ShapeMaker() { }

        /// <param name="recipe">With its side recipes loaded</param>
        /// <param name="name">What to call it, or null</param>
        public static RunRecord Make(SequenceRecipe recipe, string name) => new ShapeMaker().MakeRun(recipe, name);

        private RunRecord MakeRun(SequenceRecipe recipe, string name)
        {
            if (made.TryGetValue(recipe, out var run))
                return run;

            var now = DateTime.Now;
            made[recipe] = run = new RunRecord { Name = name, IsShape = true, IsSuccess = true, Started = now, Finished = now };
            AddSteps(run, recipe.sequence, isInFailHole: false);

            if (recipe.fail_hole?.is_fail_to_sequence ?? false)
                AddSteps(run, recipe.fail_hole.sequence, isInFailHole: true);

            return run;
        }

        private void AddSteps(RunRecord run, List<SequenceItem> sequence, bool isInFailHole)
        {
            StepRecord parent = null;
            foreach (var item in sequence ?? new())
            {
                var side = item.GetSideRecipe();
                var step = new StepRecord
                {
                    Name = item.name ?? "unnamed",
                    Icon = string.IsNullOrWhiteSpace(item.display_icon) ? null : item.display_icon.Trim(),
                    IsDisplayOff = item.is_display_off,
                    IsFork = item.fork is not null,
                    Kind = StepType.Of(item).Name,
                    Parent = parent,
                    IsInFailHole = isInFailHole,
                    Started = run.Started,
                    Finished = run.Finished,
                    Shape = new ShapeRecord
                    {
                        ForEach = !item.is_fan_out ? null : string.IsNullOrWhiteSpace(item.fan_out_model) ? "{{model}}" : item.fan_out_model.Trim(),
                        SkipIf = string.IsNullOrWhiteSpace(item.skip_if) ? null : item.skip_if.Trim(),
                        RepeatUntil = string.IsNullOrWhiteSpace(item.repeat_until) ? null : item.repeat_until.Trim(),
                        Settings = DataSnapshot.Of(WithoutTyping(WithoutDefaults(JObject.FromObject(item), typeof(SequenceItem))))
                    },
                    // Its own name can be a template, which needs args that aren't known yet
                    SideRun = side is null ? null : new SideRunRecord(side.file.Trim(), MakeRun(side.Loaded, side.file.Trim())) { IsFinished = true }
                };

                run.AddStep(step);
                parent = step;
            }
        }

        /// <summary>What a browser step types could be a password, so it's only shown if it's a template, such as {{args.password}}</summary>
        private static JObject WithoutTyping(JObject settings)
        {
            foreach (var text in settings.SelectTokens("browser.actions[*].fill.text").ToArray())
                if (!Regex.IsMatch((string)text ?? "", @"^\s*\{\{[^{}]*\}\}\s*$"))
                    text.Replace("(not shown, as it could be a password)");
            return settings;
        }

        /// <summary>The recipe's own text has gone by now, but anything different from a new step's settings must have been in it</summary>
        private static JObject WithoutDefaults(JObject settings, Type type)
        {
            var defaults = JObject.FromObject(Activator.CreateInstance(type));
            foreach (var setting in settings.Properties().ToArray())
            {
                if (setting.Value.Type == JTokenType.Null || JToken.DeepEquals(setting.Value, defaults[setting.Name]))
                    setting.Remove();
                else if (setting.Value is JObject section && type.GetProperty(setting.Name)?.PropertyType is { } sectionType && typeof(IStepSettings).IsAssignableFrom(sectionType))
                    WithoutDefaults(section, sectionType);
            }

            // Such as the entries of a form, which hardly ever have all of their settings
            foreach (var leftOut in settings.Properties().Select(setting => setting.Value).OfType<JArray>()
                .SelectMany(list => list.OfType<JObject>()).SelectMany(entry => entry.Properties()).Where(setting => setting.Value.Type == JTokenType.Null).ToArray())
                leftOut.Remove();

            return settings;
        }
    }
}
