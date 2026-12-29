using Newtonsoft.Json;
using Scriban;
using Scriban.Runtime;
using Scriban.Syntax;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Scriban
{
    public static class ScribanUtil
    {
		private static string ScribanCleanName(dynamic m) { return m.Name; }
		public static string ScribanParse(string template, object model, MemberRenamerDelegate f = null)
		{
			try
			{
				return ScribanRawParse(template, model, f);
			}
			catch (Exception e)
			{
				var modelStr = "unserializable";
				try
				{
					modelStr = JsonConvert.SerializeObject(model, Formatting.Indented);
				}
				catch (Exception) {/*eat*/}

				var msg = $"Template:\n{template}\nModel:\n{modelStr}\n\n{e.Message}";
				throw new InvalidOperationException(msg, e.InnerException);

			};
		}

		/// <summary>
		/// Like <see cref="ScribanParse"/>, except that a template which is one expression, such as {{model.items}}, gives
		/// the actual value, so lists, objects and numbers stay as they are. Anything else gives text
		/// </summary>
		public static object ScribanEvaluate(string template, object model)
		{
			var parsed = Template.Parse(template);
			if (parsed.HasErrors)
				return ScribanParse(template, model);

			// The {{ and }} are statements too
			var statements = parsed.Page.Body.Statements.Where(statement => statement is not ScriptEscapeStatement).ToArray();
			if (statements.Length != 1 || statements[0] is not ScriptExpressionStatement { Expression: not ScriptAssignExpression } only)
				return ScribanParse(template, model);

			try
			{
				// The same context that Template.Render makes
				var globals = new ScriptObject();
				globals.Import(model, renamer: ScribanCleanName);
				var context = new TemplateContext { MemberRenamer = ScribanCleanName };
				context.PushGlobal(globals);

				var value = context.Evaluate(only.Expression);

				// Scriban's lists can be worked out lazily, so get all of it now
				return value is IEnumerable<object> list and not IList and not IDictionary<string, object>
					? list.ToList()
					: value;
			}
			catch (Exception e)
			{
				throw new InvalidOperationException($"Template:\n{template}\n\n{e.Message}", e);
			}
		}

		private static string ScribanRawParse(string template, object model, MemberRenamerDelegate f = null) => Template.Parse(template).Render(model, f ?? ScribanCleanName);

		private static LogMessageBag ScribanErrors(string template, object model, MemberRenamerDelegate f = null) => Template.Parse(template).Messages;

	}
}
