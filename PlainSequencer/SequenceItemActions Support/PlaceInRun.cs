using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlainSequencer.SequenceItemSupport
{
    /// <summary>
    /// Where a step is in the run's tree. It goes by the lists' order, so it's the same whatever order the steps really ran in.
    /// A fail hole's steps come just after the step that failed, before any that carried on from it. The steps of a side run come just after the one that ran it, before both
    /// </summary>
    public class PlaceInRun : IComparable<PlaceInRun>
    {
        /// <summary>Two numbers for each step from the first to this one. Whether it starts a side run (-1), a fail hole (0) or neither (1), then its peer index</summary>
        private readonly int[] steps;

        /// <param name="sideRunOf">For a step in a side run, the place of the step that ran it. Otherwise null</param>
        public PlaceInRun(SequenceItemAbstract step, PlaceInRun sideRunOf = null)
        {
            var backwards = new List<int>();
            for (var current = step; current is not null; current = current.CameFrom)
            {
                backwards.Add(current.PeerIndex);
                backwards.Add(current.CausedBy is not null ? 0 : current.Parent is null && sideRunOf is not null ? -1 : 1);
            }

            backwards.Reverse();
            steps = (sideRunOf?.steps ?? Array.Empty<int>()).Concat(backwards).ToArray();
            FanOutNo = string.Join("-", steps.Where((number, i) => IsPeerIndex(i) && number > 0));
        }

        /// <summary>Which item this is for, such as 2-1 for the first item inside the second, or blank without a fan out</summary>
        public string FanOutNo { get; }

        private static bool IsPeerIndex(int i) => i % 2 == 1;

        private int FindDifference(PlaceInRun other)
        {
            var shortest = Math.Min(steps.Length, other.steps.Length);
            return Enumerable.Range(0, shortest).Where(i => steps[i] != other.steps[i]).DefaultIfEmpty(-1).First();
        }

        /// <summary>True if they are for different items of the same fan out. False for an item and what led to it</summary>
        public bool IsOtherItem(PlaceInRun other) => IsPeerIndex(FindDifference(other));

        public int CompareTo(PlaceInRun other)
        {
            var i = FindDifference(other);
            return i < 0 ? steps.Length.CompareTo(other.steps.Length) : steps[i].CompareTo(other.steps[i]);
        }
    }
}
