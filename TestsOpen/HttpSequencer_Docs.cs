using DocsToHtml;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using Scriban.Runtime;
using SharpYaml.Serialization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// Checks README.md, README-AI.md and docs/steps.md: that their examples work, that no setting is missing, and that they can be made into a web page.
    /// An example can have a comment on the line above it, which GitHub doesn't show, such as <!-- example: fails -->. See <see cref="Example"/>
    /// </summary>
    public class HttpSequencer_Docs : IDisposable
    {
        private const string Readme = "README.md", Steps = "docs/steps.md", ForAI = "README-AI.md";

        private static readonly string project = FindProject();

        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Docs() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private static string FindProject()
        {
            var found = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(found.FullName, "PlainSequencer.sln")))
                found = found.Parent;
            return found.FullName;
        }

        private static string Read(string file) => File.ReadAllText(Path.Combine(project, file)).Replace("\r", "");

        /// <param name="Mark">
        /// What its comment says, or blank:
        ///   part of http: only some of that section's settings. The same goes for the other kinds, and "a step"
        ///   wrong: a mistake, on purpose
        ///   fails: a whole recipe with a step that fails, on purpose
        ///   needs a model: a whole recipe that can't run without --stdin-model
        ///   needs Windows: a whole recipe with a command that is only there
        ///   args a=1 b=2: what a whole recipe is run with
        ///   file people.csv: what is in a file that the examples load
        ///   gives: the result of the recipe before it
        /// </param>
        private record Example(string File, int Line, string Language, string Mark, string Text)
        {
            public bool IsWhole => Regex.IsMatch(Text, "^sequence:", RegexOptions.Multiline);

            /// <summary>Such as invite.yml, from a comment on its first line</summary>
            public string Name => Regex.Match(Text, @"\A# (\S+\.yml)\n").Groups[1].Value;

            public IEnumerable<string> SideFiles => Regex.Matches(Text, @"\bfile: (\S+\.yml)").Select(match => match.Groups[1].Value);

            public string ToRecipe()
            {
                if (Mark.StartsWith("part of "))
                {
                    var section = Mark["part of ".Length..];
                    // A body by itself would have a hint that it's sent as a get
                    var needed = section == "http" ? "      method: post\n      url: https://example.com\n" : "";
                    return section == "a step"
                        ? $"sequence:\n  - name: a\n    transform: {{ new_model_template: b }}\n{Indent(4)}"
                        : $"sequence:\n  - name: a\n    {section}:\n{needed}{Indent(6)}";
                }

                if (Regex.IsMatch(Text, @"\A(\s*#.*\n)*\s*- "))
                    return $"sequence:\n{Text}";

                return IsWhole ? Text : $"{Text}\nsequence:\n  - name: a\n    transform: {{ new_model_template: b }}\n";
            }

            private string Indent(int spaces)
            {
                var lines = Text.Split('\n');
                var already = lines.Where(line => line.Trim().Length > 0).Min(line => line.Length - line.TrimStart().Length);
                return string.Join("\n", lines.Select(line => line.Trim().Length == 0 ? "" : new string(' ', spaces) + line[already..]));
            }
        }

        private static readonly Example[] examples = new[] { Readme, Steps, ForAI }.SelectMany(FindExamples).ToArray();

        private static IEnumerable<Example> FindExamples(string file)
        {
            var lines = Read(file).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("```"))
                    continue;

                var start = i;
                for (i++; lines[i] != "```"; i++) { }
                var mark = start == 0 ? "" : Regex.Match(lines[start - 1], "^<!-- example: (.*) -->$").Groups[1].Value;
                yield return new Example(file, start + 1, lines[start][3..], mark, string.Join("\n", lines[(start + 1)..i]) + "\n");
            }
        }

        private static IEnumerable<Example> Recipes => examples.Where(example => example.Language == "yaml");

        /// <summary>Needs nothing from outside, such as an API, a person or a file that the guide doesn't have</summary>
        private static bool CanRun(Example example)
        {
            if (!example.IsWhole || example.File == ForAI || example.Mark is "wrong" or "needs a model" or "needs Windows" || IsSideRecipe(example))
                return false;

            var all = WithSides(example).ToArray();
            return !all.Contains(null)
                && !all.Any(each => Regex.IsMatch(each.Text, @"^\s*(http|browser|ask):", RegexOptions.Multiline))
                && (!example.Text.Contains("args.") || example.Mark.StartsWith("args ") || example.SideFiles.Any())
                && all.SelectMany(each => Regex.Matches(each.Text, @"^\s*(?:csv|json|text|binary): (\S+)$", RegexOptions.Multiline)).All(load => FindFile(example, load.Groups[1].Value) is not null);
        }

        private static bool IsSideRecipe(Example example) => example.Name != "" && Recipes.Any(other => other.File == example.File && other.SideFiles.Contains(example.Name));

        /// <returns>Null for each that the guide doesn't have</returns>
        private static IEnumerable<Example> WithSides(Example example)
            => example is null ? new Example[] { null } : example.SideFiles.SelectMany(name => WithSides(FindSide(example, name))).Prepend(example);

        /// <summary>The next one with the name, as a recipe's others come after it</summary>
        private static Example FindSide(Example example, string name)
        {
            var found = Recipes.Where(other => other.File == example.File && other.Name == name && other.Line != example.Line).ToArray();
            return found.FirstOrDefault(other => other.Line > example.Line) ?? found.LastOrDefault();
        }

        private static Example FindFile(Example example, string name) => examples.FirstOrDefault(other => other.File == example.File && other.Mark == $"file {name}");

        private static Example Find(string file, int line) => examples.Single(example => example.File == file && example.Line == line);

        public static IEnumerable<object[]> AllRecipes => Recipes.Select(example => new object[] { example.File, example.Line });
        public static IEnumerable<object[]> RecipesToRun => Recipes.Where(CanRun).Select(example => new object[] { example.File, example.Line });

        /// <summary>Writes the recipe and everything that it uses</summary>
        private CommandLineOptions Write(Example example, string recipe)
        {
            foreach (var side in example.SideFiles.Distinct())
                WriteSide(example, side);

            foreach (var file in examples.Where(other => other.File == example.File && other.Mark.StartsWith("file ")))
                File.WriteAllText(Path.Combine(folder, file.Mark["file ".Length..]), file.Text);

            var filename = Path.Combine(folder, "the example.yml");
            File.WriteAllText(filename, recipe);
            return new CommandLineOptions { YamlFile = filename, Args = example.Mark.StartsWith("args ") ? example.Mark["args ".Length..].Split(' ') : Array.Empty<string>() };
        }

        private void WriteSide(Example example, string name)
        {
            var side = FindSide(example, name);
            File.WriteAllText(Path.Combine(folder, name), side?.Text ?? "sequence:\n  - name: a\n    transform: { new_model_template: b }\n");
            foreach (var next in side?.SideFiles ?? Enumerable.Empty<string>())
                WriteSide(side, next);
        }

        [Theory]
        [MemberData(nameof(AllRecipes))]
        public void Example_HasNoMistakesOrHints(string file, int line)
        {
            var example = Find(file, line);
            var options = Write(example, example.ToRecipe());
            options.IsCheckRecipe = true;

            var result = RecipeRunner.Run(options, new CannedApis());

            if (example.Mark == "wrong")
            {
                result.Error.Should().NotBeEmpty("it's there to show a mistake");
                return;
            }

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            // Part of a recipe can use a variable that an earlier step would make
            result.Output.Split('\n').Where(hint => hint.StartsWith("  "))
                .Where(hint => example.IsWhole || !hint.Contains("but nothing in the recipe has that name"))
                .Should().BeEmpty();
        }

        [Theory]
        [MemberData(nameof(RecipesToRun))]
        public void Example_Runs(string file, int line)
        {
            var example = Find(file, line);
            // Otherwise it would save in the folder that the tests are run from
            var place = folder.Replace('\\', '/');
            var recipe = Regex.IsMatch(example.Text, "^working_directory: '", RegexOptions.Multiline)
                ? Regex.Replace(example.Text, "^working_directory: '", $"working_directory: '{place}/", RegexOptions.Multiline)
                : $"working_directory: '{place}'\n{example.Text}";

            var result = RecipeRunner.Run(Write(example, recipe));

            result.IsSuccess.Should().Be(example.Mark != "fails", result.Error);
            if (FindGives(example) is Example gives)
                JToken.DeepEquals(JToken.Parse(result.Output), JToken.Parse(gives.Text)).Should().BeTrue($"the guide says it gives {gives.Text}, but it gave {result.Output}");
        }

        private static Example FindGives(Example example)
            => examples.SkipWhile(other => other != example).Skip(1).FirstOrDefault() is { Mark: "gives" } gives ? gives : null;

        [Fact]
        public void ExamplesWithAResult_AreRun()
        {
            examples.Count(example => example.Mark == "gives").Should().BeGreaterThan(0)
                .And.Be(Recipes.Count(example => CanRun(example) && FindGives(example) is not null));
            examples.Where(example => example.Mark is "fails" || example.Mark.StartsWith("args ")).Should().OnlyContain(example => CanRun(example));
        }

        /// <summary>The names of the settings in a section of a recipe</summary>
        private static Dictionary<string, Type> SettingsOf(Type section)
            => section.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(field => (field.Name, Type: field.FieldType))
                .Concat(section.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.SetMethod?.IsPublic ?? false).Select(property => (property.Name, Type: property.PropertyType)))
                .ToDictionary(setting => setting.Name, setting => setting.Type);

        private static bool IsSection(Type type) => type.IsClass && type.Namespace == typeof(SequenceRecipe).Namespace && !typeof(IEnumerable).IsAssignableFrom(type);

        /// <summary>A heading's text, up to the next one of the same level</summary>
        private static string SectionOf(string file, string heading)
        {
            var found = Regex.Match(Read(file), $@"^## {Regex.Escape(heading)}\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline);
            found.Success.Should().BeTrue($"{file} needs a section called {heading}");
            return found.Groups[1].Value;
        }

        /// <summary>The rows of its tables of settings, by the name in the first column</summary>
        private static ILookup<string, string> RowsOf(string section)
            => Regex.Matches(section, @"^\| (?:Setting|Action) \|.*\n\|[-|]+\|\n((?:\|.*\n)+)", RegexOptions.Multiline)
                .SelectMany(table => table.Groups[1].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                .ToLookup(row => Regex.Match(row, @"^\| `(\w+)` \|").Groups[1].Value);

        public static IEnumerable<object[]> Sections => new (string Heading, Type[] Settings)[]
            {
                ("The top of a recipe", new[] { typeof(SequenceRecipe) }),
                ("Any step", new[] { typeof(SequenceItem) }),
                ("Saving a result", new[] { typeof(Save) }),
                ("The fail hole", new[] { typeof(SequenceRecipe.FailHole) })
            }
            .Concat(StepType.All.Select(type => ($"`{type.Name}`", type.Name switch
            {
                "http" => new[] { type.SettingsClass, typeof(FormEntry) },
                "browser" => new[] { type.SettingsClass, typeof(BrowserAction) },
                _ => new[] { type.SettingsClass }
            })))
            .Select(section => new object[] { section.Item1, section.Item2 });

        [Theory]
        [MemberData(nameof(Sections))]
        public void Steps_HasEverySetting(string heading, Type[] settings)
        {
            var section = SectionOf(Steps, heading);
            var rows = RowsOf(section);
            // These are explained once for all of the steps, so each only says whether it has them
            var shared = typeof(IStepSettings).IsAssignableFrom(settings[0]) ? new[] { "breadcrumb", "save", "saves" } : StepType.All.Select(type => type.Name).ToArray();
            if (settings[0] == typeof(SequenceRecipe) || settings[0] == typeof(SequenceRecipe.FailHole))
                shared = Array.Empty<string>();

            settings.SelectMany(type => SettingsOf(type).Keys.Except(type == typeof(BrowserAction) ? Array.Empty<string>() : shared))
                .Where(name => !rows.Contains(name)).Should().BeEmpty($"'{heading}' in {Steps} needs them in a table");

            if (settings[0] != typeof(Save) && shared.Contains("save") && shared.Contains("saves"))
            {
                section.Should().Contain("`breadcrumb`");
                section.Contains("It can have a [`save` and `saves`]").Should().Be(typeof(IStepSettingsWithSaves).IsAssignableFrom(settings[0]));
            }

            foreach (var action in settings.Where(type => type == typeof(BrowserAction)).SelectMany(SettingsOf).Where(action => IsSection(action.Value)))
                foreach (var name in SettingsOf(action.Value).Keys)
                    rows[action.Key].First().Should().Contain($"`{name}`");
        }

        [Fact]
        public void Steps_HasNoSettingsThatDoNotExist()
        {
            var real = AllSections(typeof(SequenceRecipe), new HashSet<Type>()).SelectMany(section => SettingsOf(section).Keys).ToHashSet();

            new[] { Readme, Steps }.SelectMany(file => RowsOf(Read(file))).Select(row => row.Key).Where(name => name != "")
                .Except(real).Should().BeEmpty();
        }

        private static IEnumerable<Type> AllSections(Type section, HashSet<Type> seen)
            => !seen.Add(section) ? Enumerable.Empty<Type>() : SettingsOf(section).Values.Select(ItemOf).Where(IsSection).SelectMany(type => AllSections(type, seen)).Prepend(section);

        private static Type ItemOf(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? type.GetGenericArguments()[0] : type;

        /// <summary>Its one long recipe has every setting somewhere</summary>
        [Fact]
        public void ForAI_HasEverySetting()
        {
            var recipe = new Serializer().Deserialize(Recipes.First(example => example.File == ForAI).Text);
            var found = new Dictionary<Type, HashSet<string>>();
            AddSettings(recipe, typeof(SequenceRecipe), found);
            // They can't both be in one recipe
            Read(ForAI).Should().Contain("Instead of `browser_channel`, there's `browser_executable_path`");
            found[typeof(SequenceRecipe)].Add("browser_executable_path");
            // Explained as being the same for every kind
            foreach (var section in found.Keys.Where(type => typeof(IStepSettings).IsAssignableFrom(type)))
                found[section].UnionWith(new[] { "breadcrumb", "save", "saves" });

            AllSections(typeof(SequenceRecipe), new HashSet<Type>())
                .SelectMany(section => SettingsOf(section).Keys.Except(found.GetValueOrDefault(section) ?? new()).Select(name => $"{section.Name}.{name}"))
                .Should().BeEmpty();
        }

        private static void AddSettings(object value, Type type, Dictionary<Type, HashSet<string>> found)
        {
            if (!IsSection(ItemOf(type)))
                return;

            if (value is IDictionary<object, object> section)
            {
                found.TryAdd(type, new());
                var settings = SettingsOf(type);
                foreach (var (name, inside) in section)
                {
                    found[type].Add((string)name);
                    AddSettings(inside, settings[(string)name], found);
                }
            }
            else if (value is IEnumerable<object> list)
                foreach (var item in list)
                    AddSettings(item, ItemOf(type), found);
        }

        [Fact]
        public void ForAI_HasEveryBuiltInName()
        {
            var section = SectionOf(ForAI, "What templates have");

            BuiltInNames.All.Where(name => !Regex.IsMatch(section, $@"`{name}[`.]")).Should().BeEmpty();
        }

        /// <summary>Everything that templates can see inside these. What an http step adds is there too</summary>
        [Theory]
        [InlineData("Inside <code>step</code>", typeof(SequenceItemAbstract), typeof(SequenceItemHttp))]
        [InlineData("Inside <code>response</code>", typeof(HttpReply), typeof(HttpReply))]
        [InlineData("Inside <code>command_args</code>", typeof(CommandLineOptions), typeof(CommandLineOptions))]
        public void Readme_HasEverythingInside(string summary, Type type, Type alsoHas)
        {
            var list = Regex.Match(Read(Readme), $@"{Regex.Escape(summary)}.*?</details>", RegexOptions.Singleline).Value;
            var types = StepType.All.Select(kind => kind.StepClass).Where(step => step.IsSubclassOf(type) && step != alsoHas).Append(alsoHas).ToArray();

            var names = types.SelectMany(each => each.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                // Only for the program itself
                .Where(property => property.Name != nameof(SequenceItemBrowser.JitBrowserStep))
                .Select(property => StandardMemberRenamer.Rename(property)).Distinct().ToArray();
            names.Should().NotBeEmpty();
            names.Where(name => !Regex.IsMatch(list, $@"`\.?{name}`")).Should().BeEmpty();

            var listed = Regex.Matches(list, @"^\| (`.*?) \|", RegexOptions.Multiline).SelectMany(row => Regex.Matches(row.Groups[1].Value, @"`\.(\w+)[.`]")).Select(match => match.Groups[1].Value);
            listed.Except(names).Should().BeEmpty("these aren't there any more");
        }

        /// <summary>It also checks every link, as one that goes nowhere is an error</summary>
        [Fact]
        public void WebPage_HasBothGuides()
        {
            var page = DocsPage.Make(project);

            page.Should().Contain("id=\"guide-running-a-recipe\"").And.Contain("id=\"steps-http\"").And.Contain("href=\"#steps-http\"")
                .And.Contain("src=\"data:image/png;base64,").And.NotContain("<!-- example").And.NotContain("href=\"docs/").And.NotContain("<!--body-->");
        }

        [Theory]
        [InlineData("[a](#gone)", "no heading")]
        [InlineData("[a](gone.md)", "no gone.md")]
        [InlineData("[a](docs/steps.md#gone)", "no heading")]
        public void WebPage_BrokenLink_IsAnError(string link, string why)
        {
            Directory.CreateDirectory(Path.Combine(folder, "docs"));
            File.WriteAllText(Path.Combine(folder, Steps), "# Steps\n");
            File.WriteAllText(Path.Combine(folder, Readme), $"# Guide\n\n{link}\n");

            Action make = () => DocsPage.Make(folder);

            make.Should().Throw<BrokenLinkException>().WithMessage($"*{why}*");
        }
    }
}
