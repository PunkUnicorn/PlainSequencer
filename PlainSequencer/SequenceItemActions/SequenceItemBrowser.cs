using Newtonsoft.Json;
using PlainSequencer.Autofac;
using PlainSequencer.Browser;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;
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

        /// <summary>From its save_session, for later steps. It's only ever kept in memory, and private so that templates can't see it</summary>
        private (string Name, string Data)? savedSession;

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

            var executablePath = Fill(session.Recipe?.browser_executable_path);
            var channel = Fill(session.Recipe?.browser_channel);
            if (channel.Length == 0)
                channel = OperatingSystem.IsWindows() ? "msedge" : "chrome";

            var isPath = executablePath.Length > 0;
            options = new BrowserPageOptions(isPath ? null : channel, isPath ? executablePath : null, browser.is_visible, FindSession(Fill(browser.session)), TimeSpan.FromSeconds(browser.max_wait_seconds ?? DefaultMaxWaitSeconds), id => ShowProcess(isPath ? executablePath : channel, id));
        }

        /// <summary>Finds mistakes before any of the actions are done</summary>
        private static void CheckActions(List<BrowserAction> actions)
        {
            var names = new HashSet<string>();
            for (var i = 0; i < actions.Count; ++i)
            {
                var action = actions[i];
                var used = ActionKinds.Where(kind => action is not null && !IsBlank(kind.Get(action))).Select(kind => kind.Name).ToArray();
                if (used.Length != 1)
                    throw new InvalidOperationException(used.Length == 0
                        ? $"Action {i + 1} has nothing to do. It needs one of {string.Join(", ", ActionKinds.Select(kind => kind.Name))}"
                        : $"Action {i + 1} has {string.Join(" and ", used)}. Give each an action of its own, so that their order is clear");

                void Need(string name, object setting)
                {
                    if (IsBlank(setting) || setting is List<string> { Count: 0 })
                        throw new InvalidOperationException($"Action {i + 1} is a {used[0]}, which needs {name}");
                }

                switch (used[0])
                {
                    case nameof(BrowserAction.fill):
                        Need("a selector", action.fill.selector);
                        break;
                    case nameof(BrowserAction.select):
                        Need("a selector", action.select.selector);
                        Need("options", action.select.options);
                        break;
                    case nameof(BrowserAction.press):
                        Need("a selector", action.press.selector);
                        Need("a key", action.press.key);
                        break;
                    case nameof(BrowserAction.drag):
                        Need("from", action.drag.from);
                        Need("to", action.drag.to);
                        break;
                    case nameof(BrowserAction.read):
                    case nameof(BrowserAction.read_all):
                        var reading = action.read ?? action.read_all;
                        Need("a selector", reading.selector);
                        Need("a name for what it reads", reading.name);
                        if (!names.Add(reading.name))
                            throw new InvalidOperationException($"Action {i + 1} reads '{reading.name}', but an earlier one already has that name");
                        break;
                }
            }
        }

        private static readonly (string Name, Func<BrowserAction, object> Get)[] ActionKinds =
        {
            (nameof(BrowserAction.fill), action => action.fill),
            (nameof(BrowserAction.select), action => action.select),
            (nameof(BrowserAction.check), action => action.check),
            (nameof(BrowserAction.uncheck), action => action.uncheck),
            (nameof(BrowserAction.click), action => action.click),
            (nameof(BrowserAction.press), action => action.press),
            (nameof(BrowserAction.hover), action => action.hover),
            (nameof(BrowserAction.drag), action => action.drag),
            (nameof(BrowserAction.wait_for), action => action.wait_for),
            (nameof(BrowserAction.read), action => action.read),
            (nameof(BrowserAction.read_all), action => action.read_all),
            (nameof(BrowserAction.screenshot), action => action.screenshot)
        };

        private static bool IsBlank(object setting) => setting is null || setting is string text && string.IsNullOrWhiteSpace(text);

        /// <summary>The nearest one from the steps that led to this one, so that items of a fan out can't get each other's</summary>
        private string FindSession(string name)
        {
            if (name.Length == 0)
                return null;

            for (var step = CameFrom; step is not null; step = step.CameFrom)
            {
                if (step is SequenceItemBrowser { savedSession: { } saved } && saved.Name == name)
                    return saved.Data;
            }

            throw new InvalidOperationException($"There is no session called '{name}'. An earlier browser step needs save_session: {name}. Another item of a fan out doesn't count, as each has its own");
        }

        private string Fill(string template) => ScribanUtil.ScribanParse(template ?? "", scribanModel).Trim();

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            // Each attempt has a new page, so that whatever was wrong with the last one isn't still there.
            // What it reads is also there for the templates of its later actions
            scribanModel["read"] = read = new Dictionary<string, object>();
            await using var page = await JitBrowserStep.Get().OpenPageAsync(options).WaitAsync(cancelToken);
            try
            {
                await GoToAsync(page).WaitAsync(cancelToken);
                foreach (var action in sequenceItem.browser.actions ?? new())
                    await DoActionAsync(page, action).WaitAsync(cancelToken);
            }
            catch (Exception e) when (!cancelToken.IsCancellationRequested && (!IsRetryLeft || NoRetryException.IsIn(e)))
            {
                await TryScreenshotFailAsync(page);
                throw;
            }

            var saveSession = Fill(sequenceItem.browser.save_session);
            if (saveSession.Length > 0)
            {
                savedSession = (saveSession, await page.GetSessionAsync());
                Note($"Saved the session as '{saveSession}'");
            }

            TextResponse = JsonConvert.SerializeObject(read);
            BytesResponse = GetBytes(TextResponse);
            ActionResult = GetResponseItems(logProgress, this, TextResponse);

            await DoInlineSavesAsync(sequenceItem.browser, ActionResult, BytesResponse, scribanModel);
        }

        private async Task GoToAsync(IBrowserPage page)
        {
            logProgress.Progress(this, $"Going to {url} with {options.ExecutablePath ?? options.Channel}...", SequenceProgressLogLevel.Brief);

            var status = await page.GoToAsync(url);
            if (status >= 400)
                throw new InvalidOperationException($"The page's http status code was {status}: {url}");
        }

        private async Task DoActionAsync(IBrowserPage page, BrowserAction action)
        {
            // Checked already, so there is one
            switch (ActionKinds.Single(kind => !IsBlank(kind.Get(action))).Name)
            {
                case nameof(BrowserAction.fill):
                    // Not what was typed, as it could be a password
                    var fillSelector = Fill(action.fill.selector);
                    await TryAsync($"fill {fillSelector}", () => page.FillAsync(fillSelector, ScribanUtil.ScribanParse(action.fill.text ?? "", scribanModel)));
                    break;
                case nameof(BrowserAction.select):
                    await SelectAsync(page, action.select);
                    break;
                case nameof(BrowserAction.check):
                    await TryAsync("check", action.check, selector => page.SetCheckedAsync(selector, true));
                    break;
                case nameof(BrowserAction.uncheck):
                    await TryAsync("uncheck", action.uncheck, selector => page.SetCheckedAsync(selector, false));
                    break;
                case nameof(BrowserAction.click):
                    await TryAsync("click", action.click, page.ClickAsync);
                    break;
                case nameof(BrowserAction.press):
                    var key = Fill(action.press.key);
                    await TryAsync($"press {key} in", action.press.selector, selector => page.PressAsync(selector, key));
                    break;
                case nameof(BrowserAction.hover):
                    await TryAsync("hover", action.hover, page.HoverAsync);
                    break;
                case nameof(BrowserAction.drag):
                    var to = Fill(action.drag.to);
                    var from = Fill(action.drag.from);
                    await TryAsync($"drag {from} to {to}", () => page.DragAsync(from, to));
                    break;
                case nameof(BrowserAction.wait_for):
                    await TryAsync("wait_for", action.wait_for, page.WaitForAsync);
                    break;
                case nameof(BrowserAction.read):
                    await TryAsync("read", action.read.selector, async selector => read[action.read.name] = await page.ReadAsync(selector));
                    break;
                case nameof(BrowserAction.read_all):
                    await TryAsync("read_all", action.read_all.selector, async selector => read[action.read_all.name] = await page.ReadAllAsync(selector));
                    break;
                case nameof(BrowserAction.screenshot):
                    await TryAsync("screenshot", action.screenshot, filename => SaveScreenshotAsync(page, filename));
                    break;
            }
        }

        private async Task SelectAsync(IBrowserPage page, BrowserSelect select)
        {
            var selector = Fill(select.selector);
            var options = select.options.Select(Fill).ToArray();
            await TryAsync($"select {string.Join(", ", options)} in {selector}", () =>
            {
                // Many dropdowns start with a blank choice, so it would choose that without an error
                if (options.Any(option => option.Length == 0))
                    throw new InvalidOperationException("One of its options is blank, which can be from a template that found nothing");

                return page.SelectAsync(selector, options);
            });
        }

        private Task TryAsync(string description, string template, Func<string, Task> action)
        {
            var filledIn = Fill(template);
            return TryAsync($"{description} {filledIn}", () => action(filledIn));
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

            await SaveFileAsync(fullFilename, png);
            logProgress.Picture(this, filename, ImageData.Find(png));
        }

        /// <summary>Shows how the page was when it failed. The fail is what matters, so nothing here can replace it</summary>
        private async Task TryScreenshotFailAsync(IBrowserPage page)
        {
            try
            {
                var png = await page.ScreenshotAsync();
                var (filename, file) = MakeFailFile();
                await using (file)
                    await file.WriteAsync(png);

                logProgress.Picture(this, filename, ImageData.Find(png));
                Note($"Saved how the page was when it failed as {filename}");
            }
            catch (Exception e)
            {
                Note($"Couldn't save how the page was when it failed: {e.Message}");
            }
        }

        /// <summary>A file that wasn't there yet, as other items of a fan out can fail at the same step. Making it straight away stops them choosing the same one</summary>
        private (string Filename, FileStream File) MakeFailFile()
        {
            var name = string.Concat($"failed {session.RunId} {Name}".Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? '_' : letter));
            for (var number = 1; ; number++)
            {
                var filename = number == 1 ? $"{name}.png" : $"{name} {number}.png";
                var fullFilename = InWorkingDirectory(filename);
                MakeFolderFor(fullFilename);
                try
                {
                    return (filename, new FileStream(fullFilename, FileMode.CreateNew));
                }
                catch (IOException) when (File.Exists(fullFilename))
                {
                    // Try the next number
                }
            }
        }
    }
}
