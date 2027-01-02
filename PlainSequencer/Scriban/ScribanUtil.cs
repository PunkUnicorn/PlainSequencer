using Newtonsoft.Json;
using PlainSequencer.SequenceItemActions;
using Scriban;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace PlainSequencer.Scriban
{
    public static class ScribanUtil
    {
		/// <summary>Snake case, so FailMessage is fail_message in templates. The settings are already like that</summary>
		private static string ScribanCleanName(MemberInfo m) => StandardMemberRenamer.Rename(m);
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
		/// the actual value, so lists, objects and numbers stay as they are. Spaces and new lines around it are ignored, as they are easy to add
		/// without noticing, such as the new line at the end of a yaml block. Anything else gives text, exactly as written
		/// </summary>
		public static object ScribanEvaluate(string template, object model)
		{
			var parsed = Template.Parse(template.Trim());
			// A blank one has no body
			if (parsed.HasErrors || parsed.Page.Body == null)
				return ScribanParse(template, model);

			// The {{ and }} are statements too
			var statements = parsed.Page.Body.Statements.Where(statement => statement is not ScriptEscapeStatement).ToArray();
			if (statements.Length != 1 || statements[0] is not ScriptExpressionStatement { Expression: not ScriptAssignExpression } only)
				return ScribanParse(template, model);

			try
			{
				var value = MakeContext(model, ScribanCleanName).Evaluate(only.Expression);

				// Scriban's lists can be worked out lazily, so get all of it now
				return ToPlain(value is IEnumerable<object> list and not IList and not IDictionary<string, object>
					? list.ToList()
					: value);
			}
			catch (Exception e)
			{
				throw new InvalidOperationException($"Template:\n{template}\n\n{e.Message}", e);
			}
		}

		/// <summary>
		/// Objects and lists that a template made itself, such as {{ { page: 1 } }}, as the same types that come from json.
		/// Otherwise Scriban's own types are written as json with its workings in them, so a 1 would be { "Value": 1, "IsReadOnly": false }
		/// </summary>
		private static object ToPlain(object value)
		{
			// One can be inside itself. That's an exception, rather than a crash
			RuntimeHelpers.EnsureSufficientExecutionStack();

			return value switch
			{
				ScriptObject made when made.GetType() == typeof(ScriptObject) => made.ToDictionary(member => member.Key, member => ToPlain(member.Value)),
				ScriptArray or List<object> => ((IEnumerable<object>)value).Select(ToPlain).ToList(),
				_ => value
			};
		}

		private static string ScribanRawParse(string template, object model, MemberRenamerDelegate f = null) => Template.Parse(template).Render(MakeContext(model, f ?? ScribanCleanName));

		/// <summary>
		/// What a template runs in. Scriban limits loops to 1000 items, and cuts text short at about a million characters without an error.
		/// Those protect a server from other people's templates, but would lose data here, so they are turned off
		/// </summary>
		private static TemplateContext MakeContext(object model, MemberRenamerDelegate renamer)
		{
			var globals = new ScriptObject();
			globals.Import(model, renamer: renamer);

			var context = new DataContext { MemberRenamer = renamer, LoopLimit = 0, LimitToString = 0, TryGetMember = FailForCSharpName };
			context.PushGlobal(globals);
			return context;
		}

		/// <summary>
		/// Lets Scriban's date functions take a date that is text, as json has no dates of its own, such as {{model.created | date.to_string "%F"}}.
		/// Also writes objects and lists as json, such as {{model}}. Scriban's own way looks like json, but isn't
		/// </summary>
		private class DataContext : TemplateContext
		{
			public override object ToObject(SourceSpan span, object value, Type destinationType)
				=> value is string text && (Nullable.GetUnderlyingType(destinationType) ?? destinationType) == typeof(DateTime)
					&& DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
					? date
					: base.ToObject(span, value, destinationType);

			/// <summary>Only for what ends up as text. Text and numbers are left as they are, so that they can be part of something else, such as a url</summary>
			/// <param name="nested">It's inside something that Scriban is writing in its own way</param>
			public override string ObjectToString(object value, bool nested = false)
			{
				if (nested || !IsData(value))
					return base.ObjectToString(value, nested);

				try
				{
					return JsonConvert.SerializeObject(ToPlain(value));
				}
				catch (Exception e) when (e is JsonException or InsufficientExecutionStackException)
				{
					// Such as an object that is inside itself
					return base.ObjectToString(value, nested);
				}
			}

			/// <summary>Not Scriban's groups of functions, such as date, as those have their own ways to be written</summary>
			private static bool IsData(object value) => value switch
			{
				byte[] => false,
				ScriptObject => value.GetType() == typeof(ScriptObject),
				IDictionary or IDictionary<string, object> or IList or ScriptRange or HttpReply => true,
				_ => false
			};
		}

		/// <summary>
		/// Scriban calls this for a name it can't find, which is usually blank. But a C# name, such as .FailMessage, is an error that says the right one,
		/// because templates used to have those. Names in data, such as from an API, are left alone
		/// </summary>
		private static bool FailForCSharpName(TemplateContext context, SourceSpan span, object target, string member, out object value)
		{
			value = null;
			var name = StandardMemberRenamer.Rename(member);
			if (name != member && target is not (null or IDictionary or IDictionary<string, object> or IScriptObject)
				&& context.GetMemberAccessor(target).HasMember(context, span, target, name))
				throw new ScriptRuntimeException(span, $"There is no .{member}, it is .{name}");

			return false;
		}

		/// <summary>
		/// Checks a template without running it, so it can't find a wrong name. Scriban lets the last }} be left out, which is an error here,
		/// because everything after the {{ is then code
		/// </summary>
		/// <returns>What is wrong with it and where, or null if it's fine. Only the first mistake, as Scriban often then finds others because of it</returns>
		public static string FindMistake(string template)
		{
			var braces = new Lexer(template).Where(token => token.Type is TokenType.CodeEnter or TokenType.CodeExit).ToArray();
			if (braces.Length > 0 && braces[^1].Type == TokenType.CodeEnter)
				return $"{Describe(braces[^1].Start)}: this {{{{ has no }}}} to end it, or has a quote inside it that isn't closed";

			var mistake = Template.Parse(template).Messages.FirstOrDefault(message => message.Type == ParserMessageType.Error);
			return mistake is null ? null : $"{Describe(mistake.Span.Start)}: {mistake.Message}";
		}

		/// <summary>The names that a template uses, for a hint about those that will be blank. Nothing if it's broken, which <see cref="FindMistake"/> explains</summary>
		public static TemplateNames FindNames(string template) => FindMistake(template) is null ? TemplateNames.In(Template.Parse(template).Page) : TemplateNames.None;

		/// <summary>The parts of a template that are only text, such as "Hello " in Hello {{model}}</summary>
		public static IEnumerable<string> FindPlainText(string template)
			=> new Lexer(template).Where(token => token.Type == TokenType.Raw).Select(token => template[token.Start.Offset..(token.End.Offset + 1)]).ToArray();

		/// <summary>Whether Scriban has something of its own with this name, such as its date functions</summary>
		public static bool IsScribansOwn(string name) => scribansOwn.Contains(name);

		private static readonly HashSet<string> scribansOwn = new(TemplateContext.GetDefaultBuiltinObject().Keys);

		private static string Describe(TextPosition position) => $"line {position.Line + 1}, column {position.Column + 1}";
	}
}
