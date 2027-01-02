using Scriban.Syntax;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Scriban
{
    /// <summary>
    /// The names a template needs something else to give it, worked out without running it. So model in {{model.city}}, but not city
    /// </summary>
    public class TemplateNames
    {
        /// <summary>Scriban's own inside a loop, such as {{for.index}}</summary>
        private static readonly string[] loops = { "for", "tablerow", "while" };

        private readonly HashSet<string> used = new();
        private readonly HashSet<string> madeHere = new();
        private readonly HashSet<string> args = new();
        private readonly HashSet<string> argsThatCanBeBlank = new();
        private bool isUnsure;

        public static TemplateNames None { get; } = new();

        /// <summary>Without those that the template makes itself, such as in {{for cat in model}}, or that are Scriban's own</summary>
        public IEnumerable<string> Used => isUnsure ? Enumerable.Empty<string>() : used.Except(madeHere).Except(loops).Where(name => !ScribanUtil.IsScribansOwn(name));

        /// <summary>The city in {{args.city}}, unless the template copes without it, as in {{args.city ?? 'Rome'}} or {{if args.city}}</summary>
        public IEnumerable<string> ArgsNeeded => args.Except(argsThatCanBeBlank);

        public static TemplateNames In(ScriptNode template)
        {
            var names = new TemplateNames();
            names.Look(template, canBeBlank: false);
            return names;
        }

        /// <param name="canBeBlank">If this is only asking whether something is there</param>
        private void Look(ScriptNode node, bool canBeBlank)
        {
            switch (node)
            {
                case null:
                    return;

                // These can bring in names from data
                case ScriptWithStatement or ScriptImportStatement:
                    isUnsure = true;
                    break;

                case ScriptVariableGlobal variable:
                    used.Add(variable.Name);
                    return;

                // Only what is before the dot is a name, as the rest is in data
                case ScriptMemberExpression member:
                    if (member.Target is ScriptVariableGlobal { Name: "args" })
                        (canBeBlank ? argsThatCanBeBlank : args).Add(member.Member.Name);
                    Look(member.Target, canBeBlank);
                    return;

                case ScriptObjectMember member:
                    Look(member.Value, canBeBlank);
                    return;

                case ScriptNamedArgument argument:
                    Look(argument.Value, canBeBlank);
                    return;

                case ScriptBinaryExpression { Operator: ScriptBinaryOperator.EmptyCoalescing } either:
                    Look(either.Left, true);
                    Look(either.Right, canBeBlank);
                    return;

                case ScriptIfStatement choice:
                    Look(choice.Condition, true);
                    Look(choice.Then, canBeBlank);
                    Look(choice.Else, canBeBlank);
                    return;

                case ScriptConditionalExpression choice:
                    Look(choice.Condition, true);
                    Look(choice.ThenValue, canBeBlank);
                    Look(choice.ElseValue, canBeBlank);
                    return;

                case ScriptAssignExpression assign:
                    Make(assign.Target);
                    break;

                case ScriptForStatement loop:
                    Make(loop.Variable);
                    break;

                case ScriptCaptureStatement capture:
                    Make(capture.Target);
                    break;

                case ScriptFunction function:
                    Make(function.NameOrDoToken);
                    foreach (var parameter in function.Parameters ?? Enumerable.Empty<ScriptParameter>())
                        Make(parameter.Name);
                    break;
            }

            for (var i = 0; i < node.ChildrenCount; i++)
                Look(node.GetChildren(i), canBeBlank);
        }

        private void Make(ScriptNode target)
        {
            if (target is ScriptVariable variable)
                madeHere.Add(variable.Name);
        }
    }
}
