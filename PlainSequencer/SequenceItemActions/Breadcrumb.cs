using PlainSequencer.Scriban;
using PlainSequencer.Script;
using Scriban;
using Scriban.Parsing;
using Scriban.Runtime;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// The lines in the progress output for when a step starts, and when it succeeds or fails, such as:
    /// my run - [2 of 3] get cat fact https://catfact.ninja/fact - Started
    /// </summary>
    internal class Breadcrumb
    {
        private readonly SequenceItem item;
        private readonly Dictionary<string, object> breadcrumbModel;

        /// <param name="scribanModel">What the step's templates can see</param>
        public Breadcrumb(ISequenceItemActionHierarchy step, IDictionary<string, object> scribanModel)
        {
            item = step.SequenceItem;
            breadcrumbModel = new Dictionary<string, object>(scribanModel) { ["sequence_item"] = FilledIn.From(item, scribanModel) };

            // Worked out once, so that the lines for a step match
            var (template, defaultTemplate) = GetTemplate(item);
            breadcrumbModel["breadcrumb"] = FanOutPosition(step) + (Parse(template, defaultTemplate) ?? item.name);
        }

        public string Started => Line(item.start_breadcrumb, new SequenceItem().start_breadcrumb);
        public string Failed => Line(item.fail_breadcrumb, new SequenceItem().fail_breadcrumb);
        public string Success => Line(item.success_breadcrumb, new SequenceItem().success_breadcrumb);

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

        /// <summary>Which item this is of each fan out it is in, outermost first, or blank if it isn't in one</summary>
        private static string FanOutPosition(ISequenceItemActionHierarchy step)
        {
            var positions = new[] { step }.Concat(step.GetParents())
                .Where(item => item.PeerIndex > 0)
                .Select(item => $"{item.PeerIndex} of {item.Parent?.Children.Count ?? item.PeerIndex}")
                .Reverse()
                .ToArray();

            return positions.Length == 0 ? "" : $"[{string.Join(", ", positions)}] ";
        }

        /// <summary>In the same order of precedence as the steps themselves</summary>
        private static (string Template, string Default) GetTemplate(SequenceItem item) => item switch
        {
            { http: not null } => (item.http.breadcrumb, new Http().breadcrumb),
            { run: not null } => (item.run.breadcrumb, new Run().breadcrumb),
            { check: not null } => (item.check.breadcrumb, new Check().breadcrumb),
            { load: not null } => (item.load.breadcrumb, new Load().breadcrumb),
            { transform: not null } => (item.transform.breadcrumb, new Transform().breadcrumb),
            _ => (item.save?.breadcrumb, new Save().breadcrumb)
        };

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
                foreach (var section in retval.Where(setting => setting.Value is Http or Run or Check or Load or Transform or Save).ToArray())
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
