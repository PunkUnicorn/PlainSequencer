using FluentAssertions;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceRecipeLoader;
using PlainSequencer.Stuff;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// Templates that could never work, such as those with no end, which are found before the recipe runs. These run whole recipes
    /// </summary>
    public class HttpSequencer_BrokenTemplates : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_BrokenTemplates() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private RecipeRunner.Result Run(string yaml, bool isDrawRecipe = false)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            return RecipeRunner.Run(new CommandLineOptions { YamlFile = filename, IsDrawRecipe = isDrawRecipe });
        }

        private const string GoodStep = "sequence:\n  - name: first\n    transform: { new_model_template: 1 }\n";

        private static void ShouldStop(RecipeRunner.Result result, params string[] mistakes)
        {
            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().BeEmpty();
            result.Output.Should().BeEmpty();
            result.Error.Replace("\r", "").TrimEnd('\n').Should().Be($"Mistakes in the recipe:\n{string.Join("\n", mistakes.Select(mistake => $"  {mistake}"))}");
        }

        [Theory]
        [InlineData("{{model.x", "line 1, column 1: this {{ has no }} to end it, or has a quote inside it that isn't closed")]
        [InlineData("a {{model.x} b", "line 1, column 3: this {{ has no }} to end it, or has a quote inside it that isn't closed")]
        [InlineData("{{model.x}} {{\"a}}", "line 1, column 13: this {{ has no }} to end it, or has a quote inside it that isn't closed")]
        [InlineData("a\\n{{if model.x}}yes", "line 2, column 15: *<end>*")]
        [InlineData("{{model.x}}\\n{{end}}", "line 2, column *<end>*")]
        [InlineData("{{model.}}", "line 1, column *")]
        public void BrokenTemplate_StopsTheRecipeBeforeItDoesAnything(string template, string expected)
        {
            var result = Run($"{GoodStep}  - name: last\n    transform: {{ new_model_template: \"{template.Replace("\"", "\\\"")}\" }}\n");

            result.Progress.Should().BeEmpty();
            result.Error.Replace("\r", "").TrimEnd('\n').Should().Match($"Mistakes in the recipe:\n  'last' has a broken template in transform.new_model_template, at {expected}");
        }

        [Fact]
        public void EveryBrokenTemplate_IsListed_WithTheOtherMistakes()
        {
            const string why = "line 1, column 1: this {{ has no }} to end it, or has a quote inside it that isn't closed";

            ShouldStop(Run(@"
name: '{{args.a'
fail_hole:
  is_fail_to_sequence: true
  stderr_template: '{{step.name'
  sequence:
    - name: tell
      save: { filename: '{{run_id' }
sequence:
  - name: get
    fan_out_max_at_once: 0
    http:
      url: '{{args.url'
      header: [ { key: '{{args.key', value: '{{args.value' } ]
      saves: [ { filename: a }, { filename: '{{fan_out_no' } ]
  - new_variables: [ { key: a, value: '{{this_model' } ]
    transform: { new_model_template: '{{model}}' }
"),
                $"The recipe has a broken template in fail_hole.stderr_template, at {why}",
                $"The recipe has a broken template in name, at {why}",
                "'get' has a fan_out_max_at_once of 0. It must be at least 1, which is one at a time",
                "'get' has a fan_out_max_at_once, but not is_fan_out: true",
                $"'get' has a broken template in http.url, at {why}",
                $"'get' has a broken template in http.header[0].key, at {why}",
                $"'get' has a broken template in http.header[0].value, at {why}",
                $"'get' has a broken template in http.saves[1].filename, at {why}",
                $"Step 2 has a broken template in new_variables[0].value, at {why}",
                $"'tell' in the fail hole has a broken template in save.filename, at {why}");
        }

        [Fact]
        public void BrokenTemplate_IsFoundWhenDrawingToo()
            => Run(GoodStep + "  - name: last\n    skip_if: '{{model'\n    transform: { new_model_template: 1 }\n", isDrawRecipe: true)
                .Error.Should().Contain("'last' has a broken template in skip_if");

        [Fact]
        public void BrokenTemplate_IsFoundInAnotherRecipe()
        {
            File.WriteAllText(Path.Combine(folder, "side.yaml"), "sequence:\n  - name: aside\n    check: { pass_template: '{{model' }\n");

            var result = Run(GoodStep + "  - name: last\n    recipe: { file: side.yaml }\n");

            result.Progress.Should().BeEmpty();
            result.Error.Should().Contain("In side.yaml: Mistakes in the recipe:").And.Contain("'aside' has a broken template in check.pass_template");
        }

        [Fact]
        public void WhatOnlyLooksBroken_StillRuns()
        {
            // The first is only for show, so it has its default. The rest are names, code that isn't a template, and templates with braces as text
            var result = Run(@"
sequence:
  - name: '{{first'
    start_breadcrumb: '{{if'
    display_title: '{{if'
    transform:
      breadcrumb: '{{if'
      is_new_model_plain_text: true
      new_model_template: '{{ ""}}"" }}{{# a note }} { {%{{{}%}'
");

            result.Error.Should().BeEmpty();
            result.Output.Trim().Should().Be("\"}} { {{\"");
        }

        /// <summary>Puts text in every setting there is, so that a new one is either checked or has to be added here</summary>
        [Fact]
        public void EveryTextSetting_IsChecked_ApartFromThese()
        {
            var all = new List<string>();
            var recipe = (SequenceRecipe)Fill(typeof(SequenceRecipe), "", all);
            var found = RecipeTemplates.In(recipe)
                .Concat(RecipeTemplates.In(recipe.sequence[0]).Select(template => template with { Setting = $"sequence[0].{template.Setting}" }))
                .Concat(RecipeTemplates.In(recipe.fail_hole.sequence[0]).Select(template => template with { Setting = $"fail_hole.sequence[0].{template.Setting}" }))
                .ToArray();

            found.Select(template => template.Setting).Should().OnlyHaveUniqueItems().And.BeSubsetOf(all);

            string[] InAStep(IEnumerable<string> settings) => settings.Where(setting => setting.StartsWith("sequence[0].")).Select(setting => setting["sequence[0].".Length..]).ToArray();

            all.Except(found.Select(template => template.Setting)).Where(setting => !setting.Contains("sequence[0].")).Should().BeEmpty();
            InAStep(all.Except(found.Select(template => template.Setting))).Should().BeEquivalentTo(
                "name", "display_icon", "retry_type", "load.variable_name", "python.code",
                "browser.actions[0].read.name", "browser.actions[0].read_all.name",
                "recipe.file", "recipe.args[0].key", "fork.file", "fork.args[0].key");

            InAStep(found.Where(template => template.IsOnlyForShow).Select(template => template.Setting))
                .Where(setting => !setting.EndsWith(".breadcrumb"))
                .Should().BeEquivalentTo("display_title", "display_model_title", "display_image[0]", "ask.picture[0]", "start_breadcrumb", "fail_breadcrumb", "success_breadcrumb", "skip_breadcrumb");
        }

        private static object Fill(Type type, string path, List<string> all)
        {
            if (type == typeof(string))
            {
                all.Add(path);
                return "text";
            }

            if (type == typeof(NamedStringList))
                return new NamedStringList { new((string)Fill(typeof(string), $"{path}[0].key", all), (string)Fill(typeof(string), $"{path}[0].value", all)) };

            if (type == typeof(OneOrMore))
                return new OneOrMore { (string)Fill(typeof(string), $"{path}[0]", all) };

            if (typeof(IList).IsAssignableFrom(type))
            {
                var list = (IList)Activator.CreateInstance(type);
                list.Add(Fill(type.GetGenericArguments()[0], $"{path}[0]", all));
                return list;
            }

            if (type.Namespace != typeof(SequenceRecipe).Namespace)
                return type.IsValueType ? Activator.CreateInstance(type) : throw new NotSupportedException($"{path} is a {type}, which the check for broken templates may not look inside");

            var section = Activator.CreateInstance(type);
            string PathTo(string name) => path.Length == 0 ? name : $"{path}.{name}";
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                field.SetValue(section, Fill(field.FieldType, PathTo(field.Name), all));
            foreach (var property in type.GetProperties())
                property.SetValue(section, Fill(property.PropertyType, PathTo(property.Name), all));
            return section;
        }
    }
}
