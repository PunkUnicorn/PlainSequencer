using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlainSequencer.Options
{
    /// <summary>
    /// Puts together the name=value pairs from --args and --args-file.
    /// In a file with several lines there is one pair on each, and the rest of the line is its value, whatever is in it.
    /// With only one line, the pairs on it can be separated by commas, pipes or colons
    /// </summary>
    public static class ArgsReader
    {
        /// <summary>A separator only counts if another name= follows it, so that values such as http://localhost:8080 stay whole</summary>
        private static readonly Regex separator = new Regex(@"[,|:](?=\s*[\w.-]+\s*=)");

        /// <summary>A quoted value, which can have separators in it. It has to end where the pair does</summary>
        private static readonly Regex quotedValue = new Regex(@"\G[^=""',|:]+=\s*(?:""[^""]*""|'[^']*')(?=\s*(?:[,|:]|$))");

        /// <summary>What to put in --args-file to read stdin instead of a file. It's a word because the command line library ignores a -</summary>
        public const string StdIn = "stdin";

        /// <summary>All of the pairs. Later files replace earlier ones, and --args replace those from any file</summary>
        /// <exception cref="FormatException">The message never has any of a file's text, as it could be a secret</exception>
        public static IEnumerable<string> ReadAll(CommandLineOptions options)
        {
            var args = options.Args ?? Enumerable.Empty<string>();
            if (args.FirstOrDefault(arg => arg.IndexOf('=') < 1) is string wrong)
                throw new FormatException($"'{wrong}' in --args isn't name=value. A value with a space in it needs quotes around it, and a file needs --args-file");

            var all = new Dictionary<string, string>();
            foreach (var file in options.ArgsFiles ?? Enumerable.Empty<string>())
                AddTo(all, Parse(file == StdIn ? ReadStdIn() : File.ReadAllText(file), file));

            // The command line has already split these up, so they are used as they are
            AddTo(all, FindRepeats(args.Select(arg => arg.Split('=', 2)).Select(arg => (arg[0], arg[1])), "--args"));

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
