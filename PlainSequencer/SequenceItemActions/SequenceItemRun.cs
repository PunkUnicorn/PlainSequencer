using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    public class SequenceItemRunException : Exception
	{
		public SequenceItemRunException(string message) : base(message) { }
		public SequenceItemRunException(string message, Exception innerException) : base(message, innerException) { }
	}

	public class SequenceItemRun : SequenceItemAbstract, ISequenceItemAction, ISequenceItemActionRun, ISequenceItemActionHierarchy
	{
		public SequenceItemRun(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
			: base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

		//public IEnumerable<string> Compile(SequenceItem sequenceItem)
		//{
		//	return new string[] { };
		//}

		protected override async Task<object> ActionAsyncInternal(CancellationToken cancelToken)
        {
			return await FailableRun<object>(logProgress, this, async delegate 
			{
				var w = MakeRetryPolicy();

				if (this.sequenceItem.run == null)
					throw new NullReferenceException($"{nameof(this.sequenceItem)}.{nameof(this.sequenceItem.run)} missing");

				var scribanModel = MakeScribanModel();

				// Exec run external program
				var workingExec = ScribanUtil.ScribanParse(this.sequenceItem?.run?.exec ?? "", scribanModel);
				var workingArgs = ScribanUtil.ScribanParse(this.sequenceItem?.run?.args ?? "", scribanModel);

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
				return await w.ExecuteAsync(async () =>
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
				{
					++this.ActionExecuteCount;

					this.logProgress?.Progress(this, $"Running exec '{workingExec}', with args '{workingArgs}'...", SequenceProgressLogLevel.Brief);

					var itsStandardInput = (model != null)
						? JsonConvert.SerializeObject(model)
						: "";

					var execReturn = ProcessExecute(this.sequenceItem.run, workingExec, workingArgs, itsStandardInput);
					var responseContentLength = execReturn?.Length ?? 0;
					var responseContent = execReturn;
					TextResponse = execReturn;
					BytesResponse = GetBytes(TextResponse);
					var responseModel = SequenceItemStatic.GetResponseItems(this.logProgress, this, execReturn);
					ActionResult = responseModel;

					await DoInlineSaveAsync(ActionResult, BytesResponse, scribanModel, sequenceItem.run.save, sequenceItem.run.saves);

					return ActionResult;
				});
			});
		}

		/// <summary>
		/// Execute an external program. It gets the model through stdin, and gives its output through stdout.
		/// It fails if the exit code isn't zero. Many programs write progress or warnings to stderr, so that only fails if the script asks for it
		/// </summary>
		/// <param name="run">The yaml run: block</param>
		/// <param name="workingExec">Name of the executable to run</param>
		/// <param name="workingArgs">The executables command arguments</param>
		/// <param name="inputmodel">Data to pass through to the running program as its stdin</param>
		/// <returns>The contents of the executables stdout</returns>
		private string ProcessExecute(Run run, string workingExec, string workingArgs, string inputmodel)
		{
			var outputLines = new List<string>();
			var errorOutputLines = new List<string>();

			var processStartInfo = new ProcessStartInfo();
			processStartInfo.CreateNoWindow = true;
			processStartInfo.RedirectStandardOutput = true;
			processStartInfo.RedirectStandardInput = true;
			processStartInfo.RedirectStandardError = true;

			// Otherwise these use the console's code page, which on Windows loses most alphabets
			processStartInfo.StandardInputEncoding = new UTF8Encoding(false);
			processStartInfo.StandardOutputEncoding = Encoding.UTF8;
			processStartInfo.StandardErrorEncoding = Encoding.UTF8;

			processStartInfo.Arguments = workingArgs;
			processStartInfo.FileName = workingExec;

			if (!string.IsNullOrEmpty(session.WorkingDirectory))
			{
				Directory.CreateDirectory(session.WorkingDirectory);
				processStartInfo.WorkingDirectory = session.WorkingDirectory;

				// A process isn't looked for in its own working directory, so do that here. Otherwise it is found as usual, such as from the path
				if (File.Exists(InWorkingDirectory(workingExec)))
					processStartInfo.FileName = InWorkingDirectory(workingExec);
			}

			using var process = new Process();
			process.StartInfo = processStartInfo;
			process.EnableRaisingEvents = true;
			process.OutputDataReceived += new DataReceivedEventHandler
			(
				delegate (object sender, DataReceivedEventArgs e) { if (e.Data != null) outputLines.Add(e.Data); }
			);
			process.ErrorDataReceived += new DataReceivedEventHandler
			(
				delegate (object sender, DataReceivedEventArgs e) { if (e.Data != null) errorOutputLines.Add(e.Data); }
			);

			process.Start();

			process.BeginOutputReadLine();
			process.BeginErrorReadLine();

			try
			{
				using (var myStreamWriter = process.StandardInput)
					myStreamWriter.Write(inputmodel);
			}
			catch (IOException)
			{
				// The program finished without reading all of its stdin, which it is free to do
			}

			process.WaitForExit();
			process.CancelOutputRead();
			process.CancelErrorRead();

			var exitCode = process.ExitCode;

			string output = string.Join(Environment.NewLine, outputLines);
			var errorDetail = string.Join(Environment.NewLine, errorOutputLines);
			var hasErrorDetail = errorDetail.Length > 0;

			if (exitCode != 0 && !run.is_ignore_exitcode)
			{
				var errorMsg = $"Failed due to '{workingExec}' returning non-zero exitcode: {exitCode}";
				throw new SequenceItemRunException(hasErrorDetail ? $"{errorMsg}{Environment.NewLine}{errorDetail}" : errorMsg);
			}

			if (hasErrorDetail && run.is_fail_on_stderr)
				throw new SequenceItemRunException($"Failed due to '{workingExec}' writing to stderr:{Environment.NewLine}{errorDetail}");

			if (hasErrorDetail)
				logProgress?.Progress(this, $"Stderr from '{workingExec}':{Environment.NewLine}{errorDetail}", SequenceProgressLogLevel.Diagnostic);

			return output;
		}
	}
}