using Microsoft.Playwright;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.JitBrowserStep
{
    /// <summary>Runs the browsers that are already installed, through Playwright</summary>
    public class PlaywrightBrowser : Browser.IBrowser
    {
        private readonly Dictionary<(string Channel, string ExecutablePath, bool IsVisible), IBrowser> browsers = new Dictionary<(string, string, bool), IBrowser>();
        private readonly SemaphoreSlim starting = new SemaphoreSlim(1);
        private IPlaywright playwright;
        private bool isClosed;

        public async Task<Browser.IBrowserPage> OpenPageAsync(Browser.BrowserPageOptions options)
        {
            var browser = await GetBrowserAsync(options);
            var context = await browser.NewContextAsync(new BrowserNewContextOptions { StorageState = options.Session });
            context.SetDefaultTimeout((float)options.MaxWait.TotalMilliseconds);

            return new PlaywrightPage(context, await context.NewPageAsync());
        }

        /// <summary>Starting one is slow, so they are kept for the rest of the run. Steps that need one at the same time wait for the first to start it</summary>
        private async Task<IBrowser> GetBrowserAsync(Browser.BrowserPageOptions options)
        {
            await starting.WaitAsync();
            try
            {
                // The step that wanted it has been stopped
                ObjectDisposedException.ThrowIf(isClosed, this);
                return await FindOrStartAsync(options);
            }
            finally
            {
                starting.Release();
            }
        }

        private async Task<IBrowser> FindOrStartAsync(Browser.BrowserPageOptions options)
        {
            var key = (options.Channel, options.ExecutablePath, options.IsVisible);

            // It could have crashed, or been closed by whoever is watching it
            if (browsers.TryGetValue(key, out var browser) && browser.IsConnected)
                return browser;

            playwright ??= await Playwright.CreateAsync();
            try
            {
                browser = browsers[key] = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = options.Channel, ExecutablePath = options.ExecutablePath, Headless = !options.IsVisible });
                if (options.Started is not null && await FindProcessIdAsync(browser) is int processId)
                    options.Started(processId);
                return browser;
            }
            catch (PlaywrightException e)
            {
                var hint = options.ExecutablePath is null
                    ? "To use another that is installed, set the recipe's browser_channel, such as msedge or chrome, or its browser_executable_path"
                    : "The recipe's browser_executable_path has to be the full path of a browser based on Chromium";
                throw new InvalidOperationException($"Couldn't start the browser '{options.ExecutablePath ?? options.Channel}'. {hint}\n{e.Message}", e);
            }
        }

        /// <summary>Playwright doesn't say, but the browser does. It's only for show, so nothing here can fail the step</summary>
        private static async Task<int?> FindProcessIdAsync(IBrowser browser)
        {
            try
            {
                var session = await browser.NewBrowserCDPSessionAsync();
                var info = await session.SendAsync("SystemInfo.getProcessInfo");
                await session.DetachAsync();
                return info?.GetProperty("processInfo").EnumerateArray()
                    .Where(process => process.GetProperty("type").GetString() == "browser")
                    .Select(process => (int?)process.GetProperty("id").GetInt32())
                    .FirstOrDefault();
            }
            catch (Exception)
            {
                return null;
            }
        }

        public async ValueTask DisposeAsync()
        {
            // One could still be starting, for a step that was stopped
            await starting.WaitAsync();
            isClosed = true;
            starting.Release();

            foreach (var browser in browsers.Values)
                await browser.DisposeAsync();

            playwright?.Dispose();
        }
    }

    internal class PlaywrightPage : Browser.IBrowserPage
    {
        // What each kind of thing has to read. An option's text is how SelectAsync looks for it, so without any extra spaces
        private const string ReadScript = @"e => {
            switch (e.tagName.toLowerCase()) {
                case 'input': return ['checkbox', 'radio'].includes(e.type) ? e.checked : e.value;
                case 'textarea': return e.value;
                case 'option': return e.text;
                case 'select': {
                    const chosen = [...e.selectedOptions].map(option => option.text);
                    return e.multiple ? chosen : chosen[0] ?? '';
                }
                default: return e.innerText ?? e.textContent;
            }
        }";

        private readonly IBrowserContext context;
        private readonly IPage page;

        public PlaywrightPage(IBrowserContext context, IPage page)
        {
            this.context = context;
            this.page = page;
        }

        public async Task<int?> GoToAsync(string url) => (await page.GotoAsync(url))?.Status;

        public async Task FillAsync(string selector, string text)
        {
            try
            {
                await page.Locator(selector).FillAsync(text);
            }
            catch (Exception e)
            {
                // Its log can have what was being typed, which could be a password
                var lines = e.Message.Split('\n').Where(line => !line.Contains("fill(", StringComparison.OrdinalIgnoreCase));
                throw new InvalidOperationException(string.Join("\n", lines));
            }
        }

        public Task ClickAsync(string selector) => page.Locator(selector).ClickAsync();

        public Task HoverAsync(string selector) => page.Locator(selector).HoverAsync();

        public Task PressAsync(string selector, string key) => page.Locator(selector).PressAsync(key);

        public async Task SelectAsync(string selector, IReadOnlyList<string> options)
        {
            var chosen = await page.Locator(selector).SelectOptionAsync(options);

            // A dropdown for one choice takes the first and ignores the rest
            if (chosen.Count < options.Count)
                throw new InvalidOperationException($"Only {chosen.Count} of the {options.Count} options could be chosen. It may be a dropdown that only allows one");
        }

        public Task SetCheckedAsync(string selector, bool isChecked) => page.Locator(selector).SetCheckedAsync(isChecked);

        public Task DragAsync(string from, string to) => page.Locator(from).DragToAsync(page.Locator(to));

        public Task WaitForAsync(string selector) => page.Locator(selector).First.WaitForAsync();

        // As json, because what is read can be different types
        public async Task<object> ReadAsync(string selector)
            => ToValue(JsonDocument.Parse(await page.Locator(selector).EvaluateAsync<string>($"e => JSON.stringify(({ReadScript})(e))")).RootElement);

        private static object ToValue(JsonElement json) => json.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Array => json.EnumerateArray().Select(item => item.GetString()).ToArray(),
            _ => json.GetString()
        };

        public async Task<IReadOnlyList<object>> ReadAllAsync(string selector)
        {
            // Reading a list doesn't wait by itself
            await page.Locator(selector).First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
            var all = await page.Locator(selector).EvaluateAllAsync<string>($"all => JSON.stringify(all.map({ReadScript}))");
            return JsonDocument.Parse(all).RootElement.EnumerateArray().Select(ToValue).ToArray();
        }

        public Task<byte[]> ScreenshotAsync() => page.ScreenshotAsync();

        public Task<string> GetSessionAsync() => context.StorageStateAsync();

        public async ValueTask DisposeAsync() => await context.DisposeAsync();
    }
}
