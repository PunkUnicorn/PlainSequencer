using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemSupport;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{

    public class SequenceItemSave : SequenceItemAbstract, ISequenceItemAction, ISequenceItemActionRun, ISequenceItemActionHierarchy
	{
		public SequenceItemSave(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
			: base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

		protected override async Task<object> ActionAsyncInternal(CancellationToken cancelToken) 
		{
			return await FailableRun(logProgress, this, async delegate 
			{
				if (this.sequenceItem.save == null)
					throw new NullReferenceException($"{nameof(this.sequenceItem)}.{nameof(this.sequenceItem.save)} missing");

				var w = MakeRetryPolicy();

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
                return await w.ExecuteAsync(async () =>
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
                {
                    ++this.ActionExecuteCount;

                    this.logProgress?.Progress(this, $"Saving model...", SequenceProgressLogLevel.Brief);

                    // Without a template, a save step is of what it was given
                    var contentTemplate = this.sequenceItem.save.content_template ?? "{{model}}";

                    this.logProgress?.Progress(this, $"Save content template:\n{contentTemplate}\nfilename template:{this.sequenceItem.save.filename}", SequenceProgressLogLevel.Diagnostic);

                    var scribanModel = MakeScribanModel();

                    TextResponse = ScribanUtil.ScribanParse(contentTemplate, scribanModel);
                    BytesResponse = GetBytes(TextResponse);

                    var scribanProcessedFilename =  await DoSaveAsync(this.sequenceItem.save, TextResponse, BytesResponse, scribanModel, session.WorkingDirectory);

                    this.logProgress?.Progress(this, $"Saved {scribanProcessedFilename}", SequenceProgressLogLevel.Diagnostic);

                    ActionResult = model;

                    return ActionResult;
                });
			});
		}

        /// <summary>
        /// Writes the bytes for a binary save, otherwise the content as text, or as json if it isn't text
        /// </summary>
        /// <param name="scriptWorkingDirectory">The folder that the save's own working_directory and filename are relative to</param>
        /// <returns>The filename written to, or null if the save has no filename</returns>
        internal static async Task<string> DoSaveAsync(Save save, object content, byte[] bytes, object scribanModel, string scriptWorkingDirectory)
        {
            if (string.IsNullOrWhiteSpace(save.filename))
                return null;

            var saveTo = ScribanUtil.ScribanParse(save.working_directory ?? "", scribanModel);
            var filename = Path.Combine(scriptWorkingDirectory ?? "", saveTo, ScribanUtil.ScribanParse(save.filename, scribanModel));

            var folder = Path.GetDirectoryName(filename);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            if (save.is_content_binary)
                await File.WriteAllBytesAsync(filename, bytes);
            else
                await File.WriteAllTextAsync(filename, content as string ?? JsonConvert.SerializeObject(content, Formatting.Indented));

            return filename;
        }
    }
}
