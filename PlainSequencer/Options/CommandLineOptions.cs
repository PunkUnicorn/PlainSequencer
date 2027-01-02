using CommandLine;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Text;

namespace PlainSequencer.Options
{
    [Newtonsoft.Json.JsonObject(NamingStrategyType = typeof(Newtonsoft.Json.Serialization.SnakeCaseNamingStrategy))]
    public class CommandLineOptions : ICommandLineOptions
    {
        public static CommandLineOptions CreateCommandLineOptions(string[] args)
        {
            var sb = new StringBuilder();
            var retval = new CommandLineOptions();
            var parsedOptions = Parser.Default.ParseArguments<CommandLineOptions>(args.Select(arg => arg == "-" ? ArgsReader.StdIn : arg));
            var options = parsedOptions.MapResult((o) => o, (ohh) =>
            {
                //foreach (var err in ohh)
                //{
                //    if (err is not UnknownOptionError)
                //        continue;

                //    var extra = err as UnknownOptionError;
                //    var newVarSplit = extra.Token.IndexOf(':');
                //    if (newVarSplit == -1)
                //        return null;

                //    retval.Args.Add(
                //        extra.Token.Substring(0, newVarSplit), 
                //        SequenceItemStatic.GetResponseItems(null, null, extra.Token.Substring(newVarSplit+1)));
                //}
                //return retval;
                return null as CommandLineOptions;
            });

            if (options is null)
                return null;

            if (new[] { options.IsStdIn, options.IsStdInModel, options.ArgsFiles?.Contains(ArgsReader.StdIn) ?? false }.Count(isUsed => isUsed) > 1)
            {
                Console.Error.WriteLine("Use only one of --stdin, --stdin-model and --args-file stdin, because stdin can't be more than one of the recipe, the first step's model and the args");
                return null;
            }

            try
            {
                // Everything else only needs to know about Args, wherever they came from
                options.Args = ArgsReader.ReadAll(options);
            }
            catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Couldn't read the args. {e.Message}");
                return null;
            }

            var unknownNames = options.Hide?.Except(SequenceItemStatic.GetArgs(options).Keys).ToArray();
            if (unknownNames?.Length > 0)
            {
                // Otherwise a typo would leave a secret in the file
                Console.Error.WriteLine($"--hide has names that aren't in --args or --args-file: {string.Join(", ", unknownNames)}");
                return null;
            }

            return options;
        }

        [Option('y', "yaml", Group = "Input", HelpText = "Yaml recipe filename")]
        public string YamlFile { get; set; }

        [Option('j', "json", Group = "Input", HelpText = "Json recipe filename")]
        public string JsonFile { get; set; }

        [Option('s', "stdin", Group = "Input", HelpText = "Read the recipe from stdin (autodetects yaml/json)")]
        public bool IsStdIn { get; set; }

        [Option("stdin-model", Required = false, HelpText = "Read the first step's model from stdin, such as a json list from another program. The recipe then has to come from --yaml or --json")]
        public bool IsStdInModel { get; set; }

        [Option('d', "direct", Group = "Input", HelpText = "For unit tests but it might possibly work for the command line; it resolves the value of this variable to a SequenceRecipe complex object")]
        public SequenceRecipe Direct { get; set; }

        [Option('a', "args", Required = false, HelpText = "Key/pair values for the recipe's arguments, e.g. -a \"blah=dev\" \"blah2=server3\" then reference {{args.blah}} and {{args.blah2}} within the recipe")]
        public IEnumerable<string> Args { get; set; }

        [Option("args-file", Required = false, HelpText = "Read more --args from these files, or from another program with stdin in place of a file. A file has a name=value on each line, or all of them on one line, separated by commas, pipes or colons. If a name is in more than one, the last file is used, but --args always win")]
        public IEnumerable<string> ArgsFiles { get; set; }

        [Option('q', "quiet", Required = false, HelpText = "Don't show progress or the sequence diagram of a successful run on stdout, so that stdout only has the result")]
        public bool IsQuiet { get; set; }

        [Option('v', "verbose", Required = false, HelpText = "Also show the details of each step as it runs, along with its breadcrumbs. They go to the progress file if there is one. --quiet still hides them")]
        public bool IsVerbose { get; set; }

        [Option('p', "progress-file", Required = false, HelpText = "Write progress and the sequence diagram of a successful run to this file instead of stdout, so that stdout only has the result. Replaces the file if it exists")]
        public string ProgressFile { get; set; }

        [Option('e', "errors-to-stdout", Required = false, HelpText = "Write errors to stdout instead of stderr")]
        public bool IsErrorsToStdOut { get; set; }

        [Option('n', "no-expandable", Required = false, HelpText = "Leave SequenceDiagram.org's expandable groups out of the sequence diagrams, for other tools that can't read them")]
        public bool IsNoExpandable { get; set; }

        [Option("html-file", Required = false, HelpText = "Also write the run to this file as a web page, whether or not it succeeds. Replaces the file if it exists")]
        public string HtmlFile { get; set; }

        [Option("graph-file", Required = false, HelpText = "Also write the run to these files as a graph, whether or not it succeeds. The end of each filename is its format: .html for an interactive web page, .dot or .gv for DOT notation, or .svg or .png for an image, which needs Graphviz, Edge or Chrome. Replaces the files if they exist")]
        public IEnumerable<string> GraphFiles { get; set; }

        [Option("draw-recipe", Required = false, HelpText = "Draw the recipe without running it. The sequence diagram goes to stdout, and --html-file and --graph-file work too. Its mistakes are found, the same as in a run")]
        public bool IsDrawRecipe { get; set; }

        [Option("check-recipe", Required = false, HelpText = "Check the recipe without running it. Its mistakes are found, the same as in a run, and there are hints for things that work but might not be meant. Only mistakes make the exit code 1")]
        public bool IsCheckRecipe { get; set; }

        [Option("live", Required = false, HelpText = "Watch the run as it happens, in a web page that opens in your browser. Either a port, such as 8080, which makes up an address, or the whole address, such as http://localhost:8080/my-run. Only this computer can see it, and it stops when the run does")]
        public string Live { get; set; }

        [Option("live-no-open", Required = false, HelpText = "Don't open the browser for --live. The run starts straight away, and the page's address is shown with the progress")]
        public bool IsLiveNoOpen { get; set; }

        [Option("hide", Required = false, HelpText = "Names of --args, wherever they came from, whose values to hide in the --html-file, --graph-file and --live page. Those with names ending in key, token, secret, password, pwd, auth or credentials are always hidden")]
        public IEnumerable<string> Hide { get; set; }

        public static IEnumerable<string> GetCommands()
        {
            return typeof(CommandLineOptions).GetProperties()
                .Where(prop => prop.IsDefined(typeof(OptionAttribute), false))
                .Select(s => s.Name)
                .ToArray();
        }
    }
}