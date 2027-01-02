using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlainSequencer.Options
{
    /// <summary>
    /// Reads name=value pairs for --args-file and --stdin-args, and puts them together with --args.
    /// With several lines there is one pair on each, and the rest of the line is its value, whatever is in it.
    /// With only one line, the pairs on it can be separated by commas, pipes or colons
    /// </summary>
    public static class ArgsReader
    {
        /// <summary>A separator only counts if another name= follows it, so that values such as http://localhost:8080 stay whole</summary>
        private static readonly Regex separator = new Regex(@"[,|:](?=\s*[\w.-]+\s*=)");

        /// <summary>A quoted value, which can have separators in it. It has to end where the pair does</summary>
        private static readonly Regex quotedValue = new Regex(@"\G[^=""',|:]+=\s*(?:""[^""]*""|'[^']*')(?=\s*(?:[,|:]|$))");

        /// <summary>All of the pairs, where --args replace those from stdin, which replace those from the file</summary>
        /// <exception cref="FormatException">The message never has any of the text, as it could be a secret</exception>
        public static IEnumerable<string> ReadAll(CommandLineOptions options)
        {
            var all = new Dictionary<string, string>();

            if (!string.IsNullOrWhiteSpace(options.ArgsFile))
                AddTo(all, Parse(File.ReadAllText(options.ArgsFile), "--args-file"));

            if (options.IsStdInArgs)
                AddTo(all, Parse(ReadStdIn(), "--stdin-args"));

            // These have already been split up by the command line, and one with no = is blank
            AddTo(all, FindRepeats((options.Args ?? Enumerable.Empty<string>()).Select(arg => arg.Split('=', 2)).Select(arg => (arg[0], arg.ElementAtOrDefault(1) ?? "")), "--args"));

            return all.Select(arg => $"{arg.Key}={arg.Value}").ToArray();
        }

        public static List<(string Name, string Value)> Parse(string text, string source)
        {
            var lines = text.Split('\n')
                .Select((line, index) => (Text: line.Trim(), Number: index + 1))
                .Where(line => line.Text.Length > 0 && !line.Text.StartsWith('#'))
                .ToArray();

            var pairs = lines.Length == 1
                ? SplitLine(lines[0].Text).Select(pair => (Text: pair, lines[0].Number))
                : lines;

            return FindRepeats(pairs.Select(pair => ParsePair(pair.Text, $"{source} line {pair.Number}")), source);
        }

        /// <summary>The first separator on the line is the one for all of it, so that the others can be in its values</summary>
        private static IEnumerable<string> SplitLine(string line)
        {
            char? used = null;
            var start = 0;
            while (true)
            {
                var quoted = quotedValue.Match(line, start);
                var next = separator.Match(line, quoted.Success ? quoted.Index + quoted.Length : start);
                while (next.Success && used is not null && next.Value[0] != used)
                    next = next.NextMatch();

                if (!next.Success)
                    break;

                used = next.Value[0];
                yield return line[start..next.Index];
                start = next.Index + 1;
            }

            var last = line[start..].TrimEnd();
            yield return used is not null && last.EndsWith(used.Value) ? last[..^1] : last;
        }

        private static (string, string) ParsePair(string pair, string place)
        {
            var equals = pair.IndexOf('=');
            var name = equals < 0 ? "" : pair[..equals].Trim();
            if (name.Length == 0)
                throw new FormatException($"{place} isn't name=value");

            var value = pair[(equals + 1)..].Trim();
            var isQuoted = value.Length > 1 && (value[0] is '"' or '\'') && value.IndexOf(value[0], 1) == value.Length - 1;
            return (name, isQuoted ? value[1..^1] : value);
        }

        /// <summary>A name that is there twice is more likely to be a mistake than meant</summary>
        private static List<(string Name, string Value)> FindRepeats(IEnumerable<(string Name, string Value)> pairs, string source)
        {
            var list = pairs.ToList();
            var repeats = list.GroupBy(pair => pair.Name).Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
            return repeats.Length == 0 ? list : throw new FormatException($"{source} has more than one value for: {string.Join(", ", repeats)}");
        }

        private static void AddTo(Dictionary<string, string> all, List<(string Name, string Value)> pairs)
        {
            foreach (var (name, value) in pairs)
                all[name] = value;
        }

        /// <summary>Utf-8, rather than the console's own encoding. This is before Program sets up Console.In</summary>
        private static string ReadStdIn()
            => Console.IsInputRedirected ? new StreamReader(Console.OpenStandardInput(), Encoding.UTF8).ReadToEnd() : Console.In.ReadToEnd();
    }
}
