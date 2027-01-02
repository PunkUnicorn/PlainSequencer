using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlainSequencer.Stuff
{
    /// <summary>The http statuses that a step's expect_status has, such as 404, 4xx or any</summary>
    public class ExpectedStatus
    {
        private const string Any = "any";

        private readonly string[] expected;

        private ExpectedStatus(string[] expected) => this.expected = expected;

        /// <param name="answers">What the setting's templates gave. Each can have several, with commas or spaces between them, such as from one column of a csv</param>
        /// <returns>Null if they're all blank, which is the same as leaving the setting out</returns>
        public static ExpectedStatus Parse(IEnumerable<string> answers)
        {
            var expected = Split(answers).ToArray();
            if (FindProblem(expected) is string problem)
                throw new InvalidOperationException(problem);

            return expected.Length > 0 ? new ExpectedStatus(expected) : null;
        }

        /// <returns>What is wrong with them, or null if they're fine</returns>
        public static string FindProblem(IEnumerable<string> answers)
        {
            var wrong = Split(answers).Where(text => text != Any && !Regex.IsMatch(text, "^[1-5]([0-9][0-9]|xx)$")).ToArray();
            return wrong.Any()
                ? $"has an expect_status of {string.Join(", ", wrong)}. It can be a status such as 404, all of a kind such as 4xx, a list of those, or any"
                : null;
        }

        private static IEnumerable<string> Split(IEnumerable<string> answers)
            => answers.SelectMany(answer => (answer ?? "").ToLowerInvariant().Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

        public bool Has(int status) => expected.Any(each => each == Any || each == $"{status}" || (each.EndsWith("xx") && each[0] - '0' == status / 100));

        public override string ToString() => string.Join(" or ", expected);
    }
}
