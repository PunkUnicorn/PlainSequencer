using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// Runs python in a process of its own. PythonWrapper.py is the other half of this, which runs there
    /// </summary>
    public class SequenceItemPython : SequenceItemAbstract
    {
        private static readonly Lazy<string> wrapper = new Lazy<string>(() =>
        {
            using var stream = typeof(SequenceItemPython).Assembly.GetManifestResourceStream("PlainSequencer.SequenceItemActions.PythonWrapper.py");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Replace("\r", "");
        });

        private Dictionary<string, object> scribanModel;
        private string exec;
        private string file;

        public SequenceItemPython(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override void Prepare()
        {
            var python = sequenceItem.python;
            if (string.IsNullOrWhiteSpace(python.file) && string.IsNullOrWhiteSpace(python.code))
                throw new InvalidOperationException("There is no python to run. Set its code, file, or both");

            scribanModel = MakeScribanModel();

            exec = new[] { python.exec, session.Recipe?.python_exec }
                .Select(template => ScribanUtil.ScribanParse(template ?? "", scribanModel).Trim())
                .Append(OperatingSystem.IsWindows() ? "python" : "python3")
                .First(name => name.Length > 0);

            // A full path, so that errors say exactly which file it was
            file = string.IsNullOrWhiteSpace(python.file)
                ? null
                : Path.GetFullPath(ScribanUtil.ScribanParse(python.file, scribanModel).Trim(), session.CommandDirectory);
        }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            logProgress.Progress(this, $"Running {file ?? "code"} with '{exec}'...", SequenceProgressLogLevel.Brief);

            TextResponse = await RunPythonAsync(cancelToken);
            BytesResponse = GetBytes(TextResponse);
            ActionResult = GetResponseItems(logProgress, this, TextResponse);

            await DoInlineSavesAsync(sequenceItem.python, ActionResult, BytesResponse, scribanModel);
        }

        /// <returns>The result, as json</returns>
        private async Task<string> RunPythonAsync(CancellationToken cancelToken)
        {
            var startInfo = new ProcessStartInfo(exec);
            foreach (var argument in new[] { "-X", "utf8", "-c", wrapper.Value })
                startInfo.ArgumentList.Add(argument);

            // Unlike in templates it's never blank, as python runs in the command_directory, so a blank one would mean that instead
            var workingDirectory = Path.GetFullPath(InWorkingDirectory(""), session.StartDirectory);
            Directory.CreateDirectory(workingDirectory);

            var input = JsonConvert.SerializeObject(new
            {
                name = Name,
                sequenceItem.python.code,
                file,
                model,
                args = GetArgs(commandLineOptions) ?? new Dictionary<string, string>(),
                variables = GetVariablesAsJson(),
                working_directory = workingDirectory
            });

            ProcessRunner.Result process;
            try
            {
                process = await ProcessRunner.ExecuteAsync(startInfo, input, session.CommandDirectory, started: id => ShowProcess(exec, id), cancelToken: cancelToken);
            }
            catch (Win32Exception e)
            {
                throw new InvalidOperationException($"Couldn't start python as '{exec}'. If it is somewhere else, set the step's exec or the recipe's python_exec\n{e.Message}", e);
            }

            if (process.Error.Length > 0)
                logProgress.Progress(this, $"Printed:\n{process.Error}", SequenceProgressLogLevel.Diagnostic);

            var reply = process.Output.Split(new[] { Environment.NewLine }, 2, StringSplitOptions.None);
            return reply[0] switch
            {
                "ok" when reply.Length == 2 => reply[1],
                "error" when reply.Length == 2 => throw new InvalidOperationException(reply[1]),

                // Such as a crash, or not being python at all
                _ => throw new InvalidOperationException($"'{exec}' stopped without giving a result, with exitcode: {process.ExitCode}\n{process.Error}".Trim())
            };
        }

        private Dictionary<string, JToken> GetVariablesAsJson()
        {
            var retval = new Dictionary<string, JToken>();
            foreach (var variable in GetVariables())
            {
                try
                {
                    retval[variable.Key] = variable.Value is null ? JValue.CreateNull() : JToken.FromObject(variable.Value);
                }
                catch (JsonException e)
                {
                    // Variables can be anything, and this step may not need this one
                    logProgress.Progress(this, $"Left out the variable {variable.Key}, which can't be turned into json: {e.Message}", SequenceProgressLogLevel.Diagnostic);
                }
            }
            return retval;
        }
    }
}
