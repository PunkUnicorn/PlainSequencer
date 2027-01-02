using System.Collections.Generic;

namespace PlainSequencer.Scriban
{
    /// <summary>
    /// The names that templates always have a meaning for, which a recipe's variables can't use. Otherwise a variable would replace one in every later step
    /// </summary>
    public static class BuiltInNames
    {
        /// <summary>Only some templates have these, which RecipeHints.cs knows</summary>
        public static IReadOnlySet<string> OnlyInSome { get; } = new HashSet<string> { "this_model", "response", "read", "breadcrumb" };

        /// <summary>A test checks that none are missing. What each one is, is explained in SequenceRecipe.cs</summary>
        public static IReadOnlySet<string> All { get; } = new HashSet<string>(OnlyInSome)
        {
            // Every step's templates have these, from MakeScribanModel in SequenceItemAbstract
            "now", "run_id", "working_directory", "command_directory", "start_directory", "is_windows", "command_args", "args",
            "model", "settings", "step", "peer_index", "fan_out_no", "repeat_no", "prev_settings", "prev_step", "next_settings", "unique_no"
        };

        /// <returns>What is wrong with a variable's name, or null if it's fine</returns>
        public static string FindProblem(string variableName) => All.Contains(variableName)
            ? $"a variable called {variableName}, which is the name of something that templates already have. Call it something else"
            : null;
    }
}
