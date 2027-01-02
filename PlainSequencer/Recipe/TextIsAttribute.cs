using System;

namespace PlainSequencer.Recipe
{
    public enum TextKind
    {
        /// <summary>Used as it's written, even if it has braces in it</summary>
        Plain,
        /// <summary>A list of keys and values, where the values are templates but the keys aren't</summary>
        PlainKeys,
        /// <summary>A template that only changes how a run is shown. A mistake in one gives a default, and never fails the step</summary>
        OnlyForShow
    }

    /// <summary>
    /// For a recipe setting that isn't an ordinary scriban template. Any other text in a recipe is one, and is checked before the recipe runs.
    /// So forgetting this on a new setting can only make the check too strict, and never miss a mistake
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public class TextIsAttribute : Attribute
    {
        public TextIsAttribute(TextKind kind) => Kind = kind;

        public TextKind Kind { get; }
    }
}
