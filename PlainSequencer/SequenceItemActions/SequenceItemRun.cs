using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Diagnostics;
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

	public class SequenceItemRun : SequenceItemAbstract
	{
		public SequenceItemRun(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
			: base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

		private string workingExec;
		private string workingArgs;
		private object scribanModel;

		protected override void Prepare()
		{
			scribanModel = MakeScribanModel();
			workingExec = ScribanUtil.ScribanParse(sequenceItem.run.exec ?? "", scribanModel);
			workingArgs = ScribanUtil.ScribanParse(sequenceItem.run.args ?? "", scribanModel);
		}

		protected override async Task AttemptAsync(CancellationToken cancelToken)
		{
			logProgress.Progress(this, $"Running exec '{workingExec}', with args '{workingArgs}'...", SequenceProgressLogLevel.Brief);

			var itsStandardInput = model != null
				? JsonConvert.SerializeObject(model)
				: "";

			TextResponse = await ProcessExecuteAsync(sequenceItem.run, workingExec, workingArgs, itsStandardInput, cancelToken);
			BytesResponse = GetBytes(TextResponse);
			ActionResult = GetResponseItems(logProgress, this, TextResponse);

			await DoInlineSavesAsync(sequenceItem.run, ActionResult, BytesResponse, scribanModel);
		}

		/// <summary>
		/// Execute an external program. It gets the model through stdin, and gives its output through stdout.
		/// It fails if the exit code isn't zero. Many programs write progress or warnings to stderr, so that only fails if the recipe asks for it
		/// </summary>
		/// <param name="run">The yaml run: block</param>
		/// <param name="workingExec">Name of the executable to run</param>
		/// <param name="workingArgs">The executables command arguments</param>
		/// <param name="inputmodel">Data to pass through to the running program as its stdin</param>
		/// <returns>The contents of the executables stdout</returns>
		private async Task<string> ProcessExecuteAsync(Run run, string workingExec, string workingArgs, string inputmodel, CancellationToken cancelToken)
		{
			var (exitCode, output, errorDetail) = await ProcessRunner.ExecuteAsync(new ProcessStartInfo(workingExec, workingArgs), inputmodel, session.CommandDirectory, isUtf8Console: true, id => ShowProcess(workingExec, id), cancelToken);
			var hasErrorDetail = errorDetail.Length > 0;

			if (exitCode != 0 && !run.is_ignore_exitcode)
			{
				var errorMsg = $"Failed due to '{workingExec}' returning non-zero exitcode: {exitCode}";
				throw new SequenceItemRunException(hasErrorDetail ? $"{errorMsg}{Environment.NewLine}{errorDetail}" : errorMsg);
			}

			if (hasErrorDetail && run.is_fail_on_stderr)
				throw new SequenceItemRunException($"Failed due to '{workingExec}' writing to stderr:{Environment.NewLine}{errorDetail}");

			if (hasErrorDetail)
				logProgress.Progress(this, $"Stderr from '{workingExec}':{Environment.NewLine}{errorDetail}", SequenceProgressLogLevel.Diagnostic);

			return output;
		}
	}
}