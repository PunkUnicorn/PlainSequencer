using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using Scriban;
using Scriban.Parsing;
using Scriban.Runtime;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>What a step's display_title and display_model_title came to. Each is null if it was left out, blank, or has a mistake</summary>
    internal record StepTitles(string Title, string ModelTitle);

    /// <summary>
    /// The lines in the progress output for when a step starts, and when it succeeds, fails or is skipped, such as:
    /// my run - [2 of 3] get cat fact https://catfact.ninja/fact - Started.
    /// Also the step's titles for the diagram, web page and graph, which have the same templates
    /// </summary>
    internal class Breadcrumb
    {
        private readonly SequenceItem item;
        private readonly Dictionary<string, object> breadcrumbModel;

        /// <param name="scribanModel">What the step's templates can see</param>
        public Breadcrumb(ISequenceItemActionHierarchy step, IDictionary<string, object> scribanModel)
        {
            item = step.SequenceItem;
            breadcrumbModel = new Dictionary<string, object>(scribanModel) { ["settings"] = FilledIn.From(item, scribanModel) };

            // Worked out once, so that the lines for a step match
            var stepType = StepType.Of(item);
            breadcrumbModel["breadcrumb"] = FanOutPosition(step) + (Parse(stepType.GetSettings(item)?.breadcrumb, stepType.DefaultBreadcrumb) ?? item.name);
        }

        /// <summary>For the lines once a step with repeat_until has finished, as it hadn't had any goes when this was made</summary>
        public int RepeatNo { set => breadcrumbModel["repeat_no"] = value; }

        public string Started => Line(item.start_breadcrumb, new SequenceItem().start_breadcrumb);
        public string Failed => Line(item.fail_breadcrumb, new SequenceItem().fail_breadcrumb);
        public string Success => Line(item.success_breadcrumb, new SequenceItem().success_breadcrumb);
        public string Skipped => Line(item.skip_breadcrumb, new SequenceItem().skip_breadcrumb);

        /// <summary>Not a setting, as it's only for when the whole run is stopped</summary>
        public string Stopped => Line(null, "{{run_id}} - {{breadcrumb}} - Stopped");

        public StepTitles MakeTitles() => new StepTitles(ParseTitle(item.display_title), ParseTitle(item.display_model_title));

        /// <summary>Left as it was written, because changing its spaces could stop a secret in it from being found and hidden</summary>
        private string ParseTitle(string template)
        {
            if (string.IsNullOrWhiteSpace(template))
                return null;

            try
            {
                var title = ScribanUtil.ScribanParse(template, breadcrumbModel);
                return string.IsNullOrWhiteSpace(title) ? null : title;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string Line(string template, string defaultTemplate) => Parse(template, defaultTemplate) ?? Parse(defaultTemplate, defaultTemplate);

        /// <summary>The template on one line, or null if there is something wrong with it. It's only a description, so it shouldn't stop the step</summary>
        private string Parse(string template, string defaultTemplate)
        {
            try
            {
                var text = ScribanUtil.ScribanParse(string.IsNullOrWhiteSpace(template) ? defaultTemplate : template, breadcrumbModel);
                return string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The same, but in a side run it counts the fan outs of the recipe that runs it too, as the question could be seen without that</summary>
        /// <param name="sideRunOf">For a step in a side run, the place of the step that ran it. Otherwise null</param>
        internal static string Position(SequenceItemAbstract step, PlaceInRun sideRunOf)
            => string.IsNullOrEmpty(sideRunOf?.FanOutNo) ? FanOutPosition(step) : $"[item {step.Place.FanOutNo}] ";

        /// <summary>Which item this is of each fan out it is in, outermost first, or blank if it isn't in one</summary>
        private static string FanOutPosition(ISequenceItemActionHierarchy step)
        {
            var positions = new[] { step }.Concat(step.GetParents())
                .Where(item => item.PeerIndex > 0)
                .Select(item => $"{item.PeerIndex} of {item.PeerCount}")
                .Reverse()
                .ToArray();

            return positions.Length == 0 ? "" : $"[{string.Join(", ", positions)}] ";
        }

        /// <summary>
        /// A step's settings, where any that are templates themselves, such as a url, give their filled in value.
        /// Each is only filled in if the breadcrumb uses it
        /// </summary>
        private class FilledIn : ScriptObject
        {
            private readonly object scribanModel;

            private FilledIn(object settings, object scribanModel)
            {
                this.scribanModel = scribanModel;
                this.Import(settings, renamer: member => member.Name);
            }

            public static ScriptObject From(SequenceItem item, object scribanModel)
            {
                // The step's own settings, such as its name, aren't templates. Those in its sections are
                var retval = new ScriptObject();
                retval.Import(item, renamer: member => member.Name);
                foreach (var section in retval.Where(setting => setting.Value is IStepSettings).ToArray())
                    retval[section.Key] = new FilledIn(section.Value, scribanModel);

                return retval;
            }

            public override bool TryGetValue(TemplateContext context, SourceSpan span, string member, out object value)
            {
                var isFound = base.TryGetValue(context, span, member, out value);
                if (value is string template)
                {
                    try
                    {
                        value = ScribanUtil.ScribanParse(template, scribanModel);
                    }
                    catch (Exception)
                    {
                        // Show it as written. The step will report what is wrong with it
                    }
                }

                return isFound;
            }
        }
    }
}
