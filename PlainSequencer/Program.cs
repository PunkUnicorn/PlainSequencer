using Autofac;
using PlainSequencer.Asking;
using PlainSequencer.Autofac;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemActions;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceRecipeLoader;
using PlainSequencer.SideRuns;
using PlainSequencer.Stuff;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace PlainSequencer
{
    public class Program
    {
        private enum ReturnValues
        {
            Success = 0,
            Fail = 1,
            TestMalfunction = 2,
            /// <summary>What a shell gives for a program that Ctrl+C ended</summary>
            Stopped = 130,
        }

        /// <summary>
        /// Keeps text that isn't in the console's own code page, which on Windows is usually an old one with few alphabets
        /// </summary>
        private static void KeepAllText()
        {
            // Dotnet writes this straight to a Windows console, without changing its code page for whatever runs in it next
            if (OperatingSystem.IsWindows() && !(Console.IsOutputRedirected && Console.IsErrorRedirected))
                Console.OutputEncoding = Encoding.Unicode;

            // Files and other programs get utf-8, without a byte order mark
            if (Console.IsOutputRedirected)
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });

            if (Console.IsErrorRedirected)
                Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        }

        /// <summary>Kept apart from the rest, so that the helper starts quickly</summary>
        static int Main(string[] args) => Utf8Console.IsHelper(args) ? Utf8Console.RunHelper() : Run(args);

        private static int Run(string[] args)
        {
            KeepAllText();

            using (var container = ContainerConfig.ConfigureSequenceSession(args))
            using (var scope = container?.BeginLifetimeScope())
            {
                if (scope == null)
                    return (int)ReturnValues.TestMalfunction;

                var options = scope.Resolve<ICommandLineOptions>();

                if (options.IsErrorsToStdOut)
                    Console.SetError(Console.Out);

                // Only read stdin when asked to. Whatever started this may have left it open, and then it never ends.
                // Unlike Console.In, a StreamReader copes with a byte order mark at the start
                if ((options.IsStdIn || options.IsStdInModel) && Console.IsInputRedirected)
                    Console.SetIn(new StreamReader(Console.OpenStandardInput(), Encoding.UTF8));

                ILogSequence log = null;

                try
                {
                    log = scope.Resolve<ILogSequence>();
                    var app = scope.Resolve<IApplication>();

                    var stopper = scope.Resolve<RunStopper>();
                    var outputter = scope.Resolve<IConsoleOutputter>();

                    // For finding it if it has to be killed
                    stopper.Started += () => outputter.ProgressLine($"PlainSequencer is process {Environment.ProcessId}");
                    using var signals = new StopSignals(stopper, outputter);

                    if (app.RunAsync(null).Result)
                        return (int)ReturnValues.Success;
                    else
                        return (int)(log.Record.IsStopped ? ReturnValues.Stopped : ReturnValues.Fail);
                }
                catch (Exception e)
                {
                    if (e is AggregateException)
                        Console.Error.WriteLine(string.Join("\n", (e as AggregateException).InnerExceptions));
                    else
                        Console.Error.WriteLine(e.GetBaseException().Message);

                    Console.Error.WriteLine(log?.GetSequenceDiagramNotation("Exception"));

                    return (int)ReturnValues.TestMalfunction;
                }
            }
        }

        public static class ContainerConfig
        {
            public static IContainer ConfigureSequenceSession(string[] args)
            {
                var commandObj = CommandLineOptions.CreateCommandLineOptions(args);
                if (commandObj == null)
                    return null;
                
                var builder = new ContainerBuilder();

                builder.RegisterInstance(commandObj).As<ICommandLineOptions>()
                    .SingleInstance();

                builder.RegisterType<ConsoleOutputter>().As<IConsoleOutputter>()
                    .SingleInstance();

                builder.RegisterType<LogSequence>().As<ILogSequence>()
                    .SingleInstance();

                builder.RegisterType<Application>()
                    .As<ISequenceSession>()
                    .As<IApplication>()
                    .SingleInstance();

                builder.RegisterInstance(new LoadRecipe()).As<ILoadRecipe>()
                    .SingleInstance();

                builder.RegisterType<AutofacSequenceItemActionFactory>().As<ISequenceItemActionFactory>()
                    .SingleInstance();

                // It remembers what it's building, so each step needs its own
                builder.RegisterType<SequenceItemActionBuilder>().As<ISequenceItemActionBuilder>()
                    .InstancePerDependency();

                builder.RegisterType<AutofacSequenceItemActionBuilderFactory>().As<ISequenceItemActionBuilderFactory>()
                    .SingleInstance();

                builder.RegisterType<HttpClientProvider>().As<IHttpClientProvider>()
                    .SingleInstance();

                RegisterSequenceItemActions(builder);

                return builder.Build();
            }

            public static void RegisterSequenceItemActions(ContainerBuilder builder)
            {
                builder.RegisterInstance(new JitBrowserStep());
                builder.RegisterInstance(new GraphDrawer());
                builder.RegisterInstance(new LivePage());
                builder.RegisterType<RunStopper>().SingleInstance();
                builder.RegisterType<SecretHider>().SingleInstance();
                builder.RegisterType<SideRunner>().SingleInstance();
                builder.RegisterType<Questions>().SingleInstance();
                builder.RegisterType<ConsoleAsker>().SingleInstance();
                builder.RegisterType<ConsoleKeyboard>().As<IKeyboard>().SingleInstance();
                builder.RegisterInstance(new TypingLine());

                foreach (var stepType in StepType.All.Append(StepType.PassOn))
                    builder.RegisterType(stepType.StepClass)
                        .PropertiesAutowired(AutofacInjectedAttribute.AutofacInjectedAttributeOnly)
                        .InstancePerDependency();
            }
        }
    }
}
