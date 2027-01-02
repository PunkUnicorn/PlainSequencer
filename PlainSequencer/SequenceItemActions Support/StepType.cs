using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceItemSupport
{
    /// <summary>
    /// A kind of step: its section in the recipe, and the class that runs it
    /// </summary>
    public class StepType
    {
        /// <summary>Every kind of step. RecipeChecker makes sure that a step only has the section of one of them</summary>
        public static IReadOnlyList<StepType> All { get; } = new[]
        {
            Make<Http, SequenceItemHttp>(nameof(SequenceItem.http), item => item.http, canRepeat: true),
            Make<Run, SequenceItemRun>(nameof(SequenceItem.run), item => item.run, canRepeat: true),
            Make<Check, SequenceItemCheck>(nameof(SequenceItem.check), item => item.check),
            Make<Load, SequenceItemLoad>(nameof(SequenceItem.load), item => item.load),
            Make<Transform, SequenceItemTransform>(nameof(SequenceItem.transform), item => item.transform, canRepeat: true),
            Make<Save, SequenceItemSave>(nameof(SequenceItem.save), item => item.save),
            Make<Python, SequenceItemPython>(nameof(SequenceItem.python), item => item.python, canRepeat: true),
            Make<Recipe.Browser, SequenceItemBrowser>(nameof(SequenceItem.browser), item => item.browser, canRepeat: true),
            Make<RecipeStep, SequenceItemRecipe>(nameof(SequenceItem.recipe), item => item.recipe, canRepeat: true),
            Make<Fork, SequenceItemFork>(nameof(SequenceItem.fork), item => item.fork),
            Make<Ask, SequenceItemAsk>(nameof(SequenceItem.ask), item => item.ask, canRepeat: true)
        };

        /// <summary>A step with no kind, which only passes on its model. It isn't in <see cref="All"/>, as it has no section. RecipeChecker makes sure that it has a fan out or new_variables to do</summary>
        public static StepType PassOn { get; } = new StepType("pass on", null, typeof(SequenceItemPassOn), "{{settings.name}}", _ => null, canRepeat: false);

        private readonly Func<SequenceItem, IStepSettings> getSettings;

        private StepType(string name, Type settingsClass, Type stepClass, string defaultBreadcrumb, Func<SequenceItem, IStepSettings> getSettings, bool canRepeat)
        {
            Name = name;
            SettingsClass = settingsClass;
            StepClass = stepClass;
            DefaultBreadcrumb = defaultBreadcrumb;
            this.getSettings = getSettings;
            CanRepeat = canRepeat;
        }

        private static StepType Make<TSettings, TStep>(string name, Func<SequenceItem, TSettings> getSettings, bool canRepeat = false)
            where TSettings : class, IStepSettings, new()
            where TStep : SequenceItemAbstract
            => new StepType(name, typeof(TSettings), typeof(TStep), new TSettings().breadcrumb, getSettings, canRepeat);

        /// <summary>What its section is called in the recipe, and what the pictures say it is</summary>
        public string Name { get; }
        public Type SettingsClass { get; }
        public Type StepClass { get; }
        public string DefaultBreadcrumb { get; }

        /// <summary>Whether it can have a repeat_until. The others would do the same thing each time, or have no result to look at</summary>
        public bool CanRepeat { get; }

        /// <summary>The step's section for this kind of step, or null if it doesn't have one</summary>
        public IStepSettings GetSettings(SequenceItem item) => getSettings(item);

        public static StepType Of(SequenceItem item)
            => All.FirstOrDefault(type => type.GetSettings(item) is not null) ?? PassOn;
    }
}
