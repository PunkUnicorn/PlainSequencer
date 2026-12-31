using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PlainSequencer.Browser
{
    /// <summary>
    /// What a browser step needs from a browser. PlainSequencer.JitBrowserStep has the class that does it, so that everything it brings with it is only there if it is wanted
    /// </summary>
    public interface IBrowser : IAsyncDisposable
    {
        /// <summary>Opens a new page, which shares nothing with the others. The browser is started by the first one</summary>
        Task<IBrowserPage> OpenPageAsync(BrowserPageOptions options);
    }

    /// <param name="Channel">Which installed browser, such as msedge or chrome</param>
    /// <param name="Session">From <see cref="IBrowserPage.GetSessionAsync"/>, or null to start without one</param>
    /// <param name="MaxWait">How long to wait for each thing, before it fails</param>
    public record BrowserPageOptions(string Channel, bool IsVisible, string Session, TimeSpan MaxWait);

    /// <summary>Every one of these waits for what it needs to be there, and throws if it never is</summary>
    public interface IBrowserPage : IAsyncDisposable
    {
        /// <returns>The http status code, or null if it didn't have one, such as for a file</returns>
        Task<int?> GoToAsync(string url);
        Task FillAsync(string selector, string text);
        Task ClickAsync(string selector);
        Task WaitForAsync(string selector);
        /// <summary>The text of the only match, or what is typed in it</summary>
        Task<string> ReadAsync(string selector);
        /// <summary>The same as <see cref="ReadAsync"/>, for every match there is once there is one</summary>
        Task<IReadOnlyList<string>> ReadAllAsync(string selector);
        /// <returns>What can be seen of the page, as a png</returns>
        Task<byte[]> ScreenshotAsync();
        /// <returns>Its cookies and local storage. These can be as good as a password</returns>
        Task<string> GetSessionAsync();
    }
}
