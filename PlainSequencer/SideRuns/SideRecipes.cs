using PlainSequencer.Recipe;
using PlainSequencer.SequenceRecipeLoader;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PlainSequencer.SideRuns
{
    /// <summary>
    /// Loads the files of recipe and fork steps, and those that they use, before anything runs. So a missing file, or a mistake in one, is found first
    /// </summary>
    public class SideRecipes
    {
        private static readonly StringComparer filenames = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        /// <summary>A file that several steps use is only loaded once, and shared. Nothing changes a recipe while it runs</summary>
        private readonly Dictionary<string, SequenceRecipe> loaded = new(filenames);
        private readonly List<string> problems = new();
        private readonly ILoadRecipe loader;

        private SideRecipes(ILoadRecipe loader) => this.loader = loader;

        /// <param name="filename">The main recipe's file, or null if it didn't come from one. Side recipes are then looked for in the folder PlainSequencer was started in</param>
        /// <returns>Everything wrong with the files, or null</returns>
        public static string Load(SequenceRecipe recipe, string filename, ILoadRecipe loader)
        {
            var sides = new SideRecipes(loader);
            var chain = string.IsNullOrWhiteSpace(filename) ? Array.Empty<string>() : new[] { Path.GetFullPath(filename) };
            sides.LoadFor(recipe, chain, chain.Length == 0 ? "the recipe" : Path.GetFileName(chain[0]));

            return sides.problems.Any() ? string.Join("\n", sides.problems.Distinct()) : null;
        }

        /// <summary>This recipe, and every one that it uses, once each</summary>
        public static IEnumerable<SequenceRecipe> All(SequenceRecipe recipe)
        {
            var found = new HashSet<SequenceRecipe>();
            void Add(SequenceRecipe next)
            {
                if (next is null || !found.Add(next))
                    return;

                foreach (var step in StepsWithSides(next))
                    Add(step.GetSideRecipe().Loaded);
            }

            Add(recipe);
            return found;
        }

        /// <summary>The recipe and fork steps in one recipe, including its fail hole</summary>
        internal static IEnumerable<SequenceItem> StepsWithSides(SequenceRecipe recipe)
            => (recipe.sequence ?? new()).Concat(recipe.fail_hole?.sequence ?? new()).Where(step => step?.GetSideRecipe() is not null);

        /// <param name="chain">The files that led to this recipe, and its own last</param>
        private void LoadFor(SequenceRecipe recipe, string[] chain, string recipeName)
        {
            foreach (var step in StepsWithSides(recipe))
            {
                var side = step.GetSideRecipe();
                // RecipeChecker has already said so
                if (string.IsNullOrWhiteSpace(side.file) || side.file.Contains("{{"))
                    continue;

                var place = $"'{step.name}' in {recipeName}";
                var filename = Path.GetFullPath(side.file.Trim(), chain.Length == 0 ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(chain[^1]));
                if (chain.Contains(filename, filenames))
                {
                    var circle = chain.SkipWhile(earlier => !filenames.Equals(earlier, filename)).Append(filename).Select(Path.GetFileName);
                    problems.Add($"{place} would go round in circles: {string.Join(" -> ", circle)}");
                    continue;
                }

                if (!loaded.TryGetValue(filename, out var sideRecipe))
                {
                    loaded[filename] = sideRecipe = TryLoad(filename, side.file.Trim(), place);
                    if (sideRecipe is not null)
                        LoadFor(sideRecipe, chain.Append(filename).ToArray(), Path.GetFileName(filename));
                }

                side.Loaded = sideRecipe;
            }
        }

        private SequenceRecipe TryLoad(string filename, string file, string place)
        {
            if (!File.Exists(filename))
            {
                problems.Add($"{place} uses {file}, which isn't there: {filename}");
                return null;
            }

            try
            {
                var recipe = loader.ConvertUnknownContents(File.ReadAllText(filename));
                if (recipe?.sequence is not { Count: > 0 })
                {
                    problems.Add($"{place} uses {file}, which has no steps");
                    return null;
                }

                if (RecipeChecker.FindProblems(recipe) is string mistakes)
                    problems.Add($"In {file}: {mistakes}");

                return recipe;
            }
            catch (Exception e)
            {
                problems.Add($"Couldn't load {file}, which {place} uses. {e.GetBaseException().Message}");
                return null;
            }
        }
    }
}
