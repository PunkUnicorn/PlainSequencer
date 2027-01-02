using Autofac;
using PlainSequencer.Autofac;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PlainSequencer.SideRuns
{
    /// <param name="Result">What the recipe ended with. If it failed, that's null unless the recipe has is_output_after_failure</param>
    /// <param name="FailMessage">Null if it succeeded</param>
    public record SideRunResult(object Result, string FailMessage);

    /// <summary>
    /// Runs the recipe of a recipe or fork step. It is a complete run of its own, inside this program, with its own log and fail hole.
    /// It shares what the whole run needs to keep straight: saved files, folders that it does not set itself, unique numbers, secrets, cookies and the browser
    /// </summary>
    public class SideRunner
    {
        private readonly ILifetimeScope scope;
        private readonly ICommandLineOptions options;
        private readonly IConsoleOutputter outputter;
        private readonly ILogSequence log;
        private readonly ISequenceSession session;
        private readonly IHttpClientProvider httpClientProvider;
        private readonly SecretHider secrets;
        private readonly LivePage livePage;

        public SideRunner(ILifetimeScope scope, ICommandLineOptions options, IConsoleOutputter outputter, ILogSequence log, ISequenceSession session, IHttpClientProvider httpClientProvider, SecretHider secrets, LivePage livePage)
        {
            this.scope = scope;
            this.options = options;
            this.outputter = outputter;
            this.log = log;
            this.session = session;
            this.httpClientProvider = httpClientProvider;
            this.secrets = secrets;
            this.livePage = livePage;
        }

        /// <param name="args">What the side recipe has as its args</param>
        /// <param name="go">Which go this is, starting at 1, if the step is repeating it. Otherwise 0</param>
        public async Task<SideRunResult> RunAsync(SequenceItemAbstract step, SideRecipe side, IReadOnlyDictionary<string, string> args, object model, int go = 0)
        {
            var sideOptions = new CommandLineOptions
            {
                YamlFile = side.file,
                Args = args.Select(arg => $"{arg.Key}={arg.Value}").ToArray(),
                IsQuiet = options.IsQuiet,
                IsVerbose = options.IsVerbose,
                IsNoExpandable = options.IsNoExpandable,
                IsErrorsToStdOut = options.IsErrorsToStdOut,
                Hide = options.Hide
            };
            // Before it has a chance to show them
            secrets.Add(sideOptions);

            // The main run's options, as it's the main run's pictures that it will be part of
            var sideLog = new LogSequence(new SideOutputter(outputter), options);

            await using var sideScope = scope.BeginLifetimeScope(builder =>
            {
                builder.RegisterInstance(sideOptions).As<ICommandLineOptions>();
                builder.RegisterInstance(new SideOutputter(outputter)).As<IConsoleOutputter>();
                builder.RegisterInstance(sideLog).As<ILogSequence>();
                builder.RegisterInstance(httpClientProvider.ForSideRun()).As<IHttpClientProvider>().ExternallyOwned();

                // These give out what is in their own scope, so each run needs its own
                builder.RegisterType<Application>().AsSelf().As<ISequenceSession>().SingleInstance();
                builder.RegisterType<AutofacSequenceItemActionFactory>().As<ISequenceItemActionFactory>().SingleInstance();
                builder.RegisterType<AutofacSequenceItemActionBuilderFactory>().As<ISequenceItemActionBuilderFactory>().SingleInstance();
                builder.RegisterType<SideRunner>().SingleInstance();
            });

            var livePath = livePage.AddSideRun(sideLog);
            var dropped = log.StartSideRun(step, new SideRunRecord(side.file.Trim(), sideLog.Record, livePath, go));
            livePage.DropSideRun(dropped?.LivePath);
            try
            {
                return await sideScope.Resolve<Application>().RunSideAsync(side, model, new MainRun(session, step, go));
            }
            finally
            {
                livePage.EndSideRun(livePath);
                log.EndSideRun(step);
            }
        }

        /// <summary>The main run has the only result, so a side run's isn't written. The rest is shown along with the main run's</summary>
        private class SideOutputter : IConsoleOutputter
        {
            private readonly IConsoleOutputter main;

            public SideOutputter(IConsoleOutputter main) => this.main = main;

            public void WriteLine(string message) { }
            public void ErrorLine(string message) => main.ErrorLine(message);
            public void ProgressLine(string message) => main.ProgressLine(message);
            public void VerboseLine(string message) => main.VerboseLine(message);
        }
    }

    /// <summary>What a side run shares with the run that it is part of, which can be a side run itself</summary>
    internal class MainRun
    {
        private readonly ISequenceSession session;

        public MainRun(ISequenceSession session, SequenceItemAbstract step, int go)
        {
            this.session = session;
            Place = go == 0 ? step.Place : step.Place.InGo(go);
            // Says which run it is part of. The number is the step's, which nothing else has. The dash shows that it's a child. A dot would look like the start of a file's type, if it was at the end of a filename
            RunId = $"{session.RunId}-{step.UniqueNo}";
        }

        /// <summary>Where the step that runs it is, and which go of it this is if it's repeated</summary>
        public PlaceInRun Place { get; }
        /// <summary>For a recipe that doesn't have a run_id of its own</summary>
        public string RunId { get; }
        /// <summary>For a recipe that doesn't have a working_directory of its own</summary>
        public string WorkingDirectory => session.WorkingDirectory;
        /// <summary>For a recipe that doesn't have a command_directory of its own</summary>
        public string CommandDirectory => session.CommandDirectory;
        public Stuff.SavedFiles SavedFiles => session.SavedFiles;
        public int TakeUniqueNo() => session.TakeUniqueNo();
    }
}
