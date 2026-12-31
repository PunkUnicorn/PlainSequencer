using Newtonsoft.Json;
using PlainSequencer.Autofac;
using PlainSequencer.Browser;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Script;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// Does things in a web browser. The browser itself is in PlainSequencer.JitBrowserStep
    /// </summary>
    public class SequenceItemBrowser : SequenceItemAbstract
    {
        private const int DefaultMaxWaitSeconds = 30;

        private Dictionary<string, object> scribanModel;
        private Dictionary<string, object> read;
        private string url;
        private BrowserPageOptions options;

        [AutofacInjected]
        public JitBrowserStep JitBrowserStep { get; set; }

        public SequenceItemBrowser(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override void Prepare()
        {
            var browser = sequenceItem.browser;
            CheckActions(browser.actions ?? new());

            if (browser.max_wait_seconds <= 0)
                throw new InvalidOperationException("max_wait_seconds must be more than 0");

            scribanModel = MakeScribanModel();

            url = Fill(browser.url);
            if (url.Length == 0)
                throw new InvalidOperationException("The browser has no url to go to");

            var channel = Fill(session.Script?.browser_channel);
            if (channel.Length == 0)
                channel = OperatingSystem.IsWindows() ? "msedge" : "chrome";

            options = new BrowserPageOptions(channel, browser.is_visible, FindSession(Fill(browser.session)), TimeSpan.FromSeconds(browser.max_wait_seconds ?? DefaultMaxWaitSeconds));
        }

        /// <summary>Finds mistakes before any of the actions are done</summary>
        private static void CheckActions(List<BrowserAction> actions)
        {
            var names = new HashSet<string>();
            for (var i = 0; i < actions.Count; ++i)
            {
                var action = actions[i];
                var kinds = new Dictionary<string, object>
                {
                    [nameof(action.fill)] = action?.fill,
                    [nameof(action.click)] = action?.click,
                    [nameof(action.wait_for)] = action?.wait_for,
                    [nameof(action.read)] = action?.read,
                    [nameof(action.read_all)] = action?.read_all,
                    [nameof(action.screenshot)] = action?.screenshot
                };

                var used = kinds.Where(kind => !IsBlank(kind.Value)).Select(kind => kind.Key).ToArray();
                if (used.Length != 1)
                    throw new InvalidOperationException(used.Length == 0
                        ? $"Action {i + 1} has nothing to do. It needs one of {string.Join(", ", kinds.Keys)}"
                        : $"Action {i + 1} has {string.Join(" and ", used)}. Give each an action of its own, so that their order is clear");

                foreach (var reading in new[] { action.read, action.read_all }.Where(reading => reading is not null))
                {
                    if (string.IsNullOrWhiteSpace(reading.name))
                        throw new InvalidOperationException($"Action {i + 1} needs a name for what it reads");

                    if (!names.Add(reading.name))
                        throw new InvalidOperationException($"Action {i + 1} reads '{reading.name}', but an earlier one already has that name");
                }
            }
        }

        private static bool IsBlank(object setting) => setting is null || setting is string text && string.IsNullOrWhiteSpace(text);

        private string FindSession(string name)
        {
            if (name.Length == 0)
                return null;

            return JitBrowserStep.Sessions.TryGetValue(name, out var found)
                ? found
                : throw new InvalidOperationException($"There is no session called '{name}'. An earlier browser step needs save_session: {name}");
        }

        private string Fill(string template) => ScribanUtil.ScribanParse(template ?? "", scribanModel).Trim();

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            // Each attempt has a new page, so that whatever was wrong with the last one isn't still there
            read = new Dictionary<string, object>();
            await using var page = await JitBrowserStep.Get().OpenPageAsync(options);
            try
            {
                await GoToAsync(page);
                foreach (var action in sequenceItem.browser.actions ?? new())
                    await DoActionAsync(page, action);
            }
            catch (Exception) when (!IsRetryLeft)
            {
                await TryScreenshotFailAsync(page);
                throw;
            }

            var saveSession = Fill(sequenceItem.browser.save_session);
            if (saveSession.Length > 0)
            {
                JitBrowserStep.Sessions[saveSession] = await page.GetSessionAsync();
                Note($"Saved the session as '{saveSession}'");
            }

            TextResponse = JsonConvert.SerializeObject(read);
            BytesResponse = GetBytes(TextResponse);
            ActionResult = GetResponseItems(logProgress, this, TextResponse);

            await DoInlineSavesAsync(sequenceItem.browser, ActionResult, BytesResponse, scribanModel);
        }

        private async Task GoToAsync(IBrowserPage page)
        {
            logProgress.Progress(this, $"Going to {url} with {options.Channel}...", SequenceProgressLogLevel.Brief);

            var status = await page.GoToAsync(url);
            if (status >= 400)
                throw new InvalidOperationException($"The page's http status code was {status}: {url}");
        }

        private async Task DoActionAsync(IBrowserPage page, BrowserAction action)
        {
            if (action.fill is not null)
            {
                // Not what was typed, as it could be a password
                var selector = Fill(action.fill.selector);
                await TryAsync($"fill {selector}", () => page.FillAsync(selector, ScribanUtil.ScribanParse(action.fill.text ?? "", scribanModel)));
            }
            else if (!IsBlank(action.click))
            {
                var selector = Fill(action.click);
                await TryAsync($"click {selector}", () => page.ClickAsync(selector));
            }
            else if (!IsBlank(action.wait_for))
            {
                var selector = Fill(action.wait_for);
                await TryAsync($"wait_for {selector}", () => page.WaitForAsync(selector));
            }
            else if (action.read is not null)
            {
                var selector = Fill(action.read.selector);
                await TryAsync($"read {selector}", async () => read[action.read.name] = await page.ReadAsync(selector));
            }
            else if (action.read_all is not null)
            {
                var selector = Fill(action.read_all.selector);
                await TryAsync($"read_all {selector}", async () => read[action.read_all.name] = await page.ReadAllAsync(selector));
            }
            else
            {
                var filename = Fill(action.screenshot);
                await TryAsync($"screenshot {filename}", () => SaveScreenshotAsync(page, filename));
            }
        }

        private async Task TryAsync(string description, Func<Task> action)
        {
            try
            {
                await action();
                Note(description);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Couldn't {description}\n{e.Message}", e);
            }
        }

        private void Note(string message) => logProgress.Progress(this, message, SequenceProgressLogLevel.Diagnostic);

        private async Task SaveScreenshotAsync(IBrowserPage page, string filename)
        {
            if (filename.Length == 0)
                throw new InvalidOperationException("It has no filename");

            var fullFilename = InWorkingDirectory(filename);
            var png = await page.ScreenshotAsync();

            MakeFolderFor(fullFilename);
            await File.WriteAllBytesAsync(fullFilename, png);
            logProgress.Picture(this, filename, png);
        }

        /// <summary>Shows how the page was when it failed. The fail is what matters, so nothing here can replace it</summary>
        private async Task TryScreenshotFailAsync(IBrowserPage page)
        {
            try
            {
                var filename = FindFailFilename();
                await SaveScreenshotAsync(page, filename);
                Note($"Saved how the page was when it failed as {filename}");
            }
            catch (Exception e)
            {
                Note($"Couldn't save how the page was when it failed: {e.Message}");
            }
        }

        /// <summary>One that isn't there yet, as other items of a fan out can fail at the same step</summary>
        private string FindFailFilename()
        {
            var name = string.Concat($"failed {session.RunId} {Name}".Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? '_' : letter));
            return Enumerable.Range(1, int.MaxValue)
                .Select(number => number == 1 ? $"{name}.png" : $"{name} {number}.png")
                .First(filename => !File.Exists(InWorkingDirectory(filename)));
        }
    }
}
