using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Which steps are in a run's pictures, and what each one's arrow comes from, without those that the recipe leaves out with is_display_off, and with forks beside the line instead of on it.
    /// Everything that draws a run uses this, so that they all agree
    /// </summary>
    internal static class DrawnSteps
    {
        /// <summary>A step that fails is always drawn, as hiding that would be misleading</summary>
        public static bool IsDrawn(StepRecord step) => !step.IsDisplayOff || step.IsFail;

        public static StepRecord[] Of(RunRecord run) => run.Steps.Where(IsDrawn).ToArray();

        /// <summary>
        /// A fork that is beside the line of steps, with nothing after it. It's on the line if there is nothing before it to leave from, or if it fans out, as the line splits there
        /// </summary>
        public static bool IsBesideLine(StepRecord step) => step.IsFork && step.PeerIndex == 0 && step.Shape?.ForEach is null && Parent(step) is not null;

        /// <summary>This step, or else the nearest one before it that is drawn and on the line, or null</summary>
        public static StepRecord Nearest(StepRecord step)
        {
            while (step is not null && (!IsDrawn(step) || IsBesideLine(step)))
                step = step.Parent;
            return step;
        }

        /// <summary>The nearest step before it that is drawn and on the line, or null</summary>
        public static StepRecord Parent(StepRecord step) => Nearest(step.Parent);

        /// <summary>The fail that led to it, if it's the first step drawn for a run of the fail hole. Otherwise null</summary>
        public static StepRecord CausedBy(StepRecord step)
        {
            if (Parent(step) is not null)
                return null;

            while (step.Parent is not null)
                step = step.Parent;
            return step.CausedBy;
        }

        /// <summary>To go after a count of these steps, or blank if they all ran and are all drawn</summary>
        public static string CountLeftOut(IEnumerable<StepRecord> steps)
        {
            var skipped = steps.Count(step => step.IsSkipped);
            var leftOut = steps.Count(step => !IsDrawn(step));
            return (skipped > 0 ? $", {skipped} skipped" : "") + (leftOut > 0 ? $", {leftOut} not drawn" : "");
        }
    }
}
