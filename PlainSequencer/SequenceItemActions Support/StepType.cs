using PlainSequencer.Script;
using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceItemSupport
{
    /// <summary>
    /// A kind of step: its section in the script, and the class that runs it
    /// </summary>
    public class StepType
    {
        /// <summary>Every kind of step. If a step has the sections of more than one, the first here is the one that runs</summary>
        public static IReadOnlyList<StepType> All { get; } = new[]
        {
            Make<Http, SequenceItemHttp>(item => item.http),
            Make<Run, SequenceItemRun>(item => item.run),
            Make<Check, SequenceItemCheck>(item => item.check),
            Make<Load, SequenceItemLoad>(item => item.load),
            Make<Transform, SequenceItemTransform>(item => item.transform),
            Make<Save, SequenceItemSave>(item => item.save)
        };

        private readonly Func<SequenceItem, IStepSettings> getSettings;

        private StepType(Type settingsClass, Type stepClass, string defaultBreadcrumb, Func<SequenceItem, IStepSettings> getSettings)
        {
            SettingsClass = settingsClass;
            StepClass = stepClass;
            DefaultBreadcrumb = defaultBreadcrumb;
            this.getSettings = getSettings;
        }

        private static StepType Make<TSettings, TStep>(Func<SequenceItem, TSettings> getSettings)
            where TSettings : class, IStepSettings, new()
            where TStep : SequenceItemAbstract
            => new StepType(typeof(TSettings), typeof(TStep), new TSettings().breadcrumb, getSettings);

        public Type SettingsClass { get; }
        public Type StepClass { get; }
        public string DefaultBreadcrumb { get; }

        /// <summary>The step's section for this kind of step, or null if it doesn't have one</summary>
        public IStepSettings GetSettings(SequenceItem item) => getSettings(item);

        public static StepType Of(SequenceItem item)
            => All.FirstOrDefault(type => type.GetSettings(item) is not null)
                ?? throw new ArgumentException($"Unknown sequence item type sequence item named: '{item.name}'");
    }
}
