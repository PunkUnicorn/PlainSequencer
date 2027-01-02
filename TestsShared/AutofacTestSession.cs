using Autofac;
using PlainSequencer;
using PlainSequencer.Asking;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Autofac;
using PlainSequencer.Live;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.SequenceRecipeLoader;
using PlainSequencer.Stuff;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.IO;
using static PlainSequencer.Program;

namespace TestsShared
{
    public static class AutofacTestSession
    {
        private static ConsoleOutputterTest testOutput => new ConsoleOutputterTest();
        public static string TestOutput => testOutput.Output;

        public static IContainer ConfigureTestSession(CommandLineOptions testOptions, IHttpClientProvider httpClientProvider = null, JitBrowserStep jitBrowserStep = null, GraphDrawer graphDrawer = null, LivePage livePage = null, IKeyboard keyboard = null, TypingLine typingLine = null, RunStopper stopper = null)
        {
            var builder = new ContainerBuilder();

            if (testOptions != null)
                builder.RegisterInstance(testOptions).As<ICommandLineOptions>()
                    .SingleInstance();

            builder.RegisterType<ConsoleOutputterTest>()
                .As<IConsoleOutputter>()
                .AsSelf()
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
                .InstancePerLifetimeScope();

            builder.RegisterType<SequenceItemActionBuilder>().As<ISequenceItemActionBuilder>()
                .InstancePerDependency();

            builder.RegisterType<AutofacSequenceItemActionBuilderFactory>().As<ISequenceItemActionBuilderFactory>()
                .SingleInstance();

            if (httpClientProvider != null)
                builder.RegisterInstance(httpClientProvider).As<IHttpClientProvider>()
                    .SingleInstance();
            else
                builder.RegisterType<HttpClientProvider>().As<IHttpClientProvider>()
                    .SingleInstance();

            ContainerConfig.RegisterSequenceItemActions(builder);

            // Never the real console, which depends on how the tests were started
            builder.RegisterInstance(keyboard ?? new NoKeyboard()).As<IKeyboard>();
            builder.RegisterInstance(typingLine ?? new TypingLine(TextWriter.Null));

            if (jitBrowserStep != null)
                builder.RegisterInstance(jitBrowserStep);

            if (graphDrawer != null)
                builder.RegisterInstance(graphDrawer);

            if (livePage != null)
                builder.RegisterInstance(livePage);

            if (stopper != null)
                builder.RegisterInstance(stopper);

            return builder.Build();
        }

        private class NoKeyboard : IKeyboard
        {
            public string WhyNot => "this is a test without one";
            public bool IsKeyWaiting => false;
            public ConsoleKeyInfo ReadKey() => throw new InvalidOperationException(WhyNot);
        }

    }
}
