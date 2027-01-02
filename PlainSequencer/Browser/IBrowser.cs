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

    /// <param name="Channel">Which installed browser, such as msedge or chrome. Null if there is an ExecutablePath</param>
    /// <param name="ExecutablePath">The program of a browser based on Chromium, or null to find the Channel's</param>
    /// <param name="Session">From <see cref="IBrowserPage.GetSessionAsync"/>, or null to start without one</param>
    /// <param name="MaxWait">How long to wait for each thing, before it fails</param>
    /// <param name="Started">Gets the browser's process id, if this page is what started it and the id can be found. Can be null</param>
    public record BrowserPageOptions(string Channel, string ExecutablePath, bool IsVisible, string Session, TimeSpan MaxWait, Action<int> Started = null);

    /// <summary>Every one of these waits for what it needs to be there, and throws if it never is</summary>
    public interface IBrowserPage : IAsyncDisposable
    {
        /// <returns>The http status code, or null if it didn't have one, such as for a file</returns>
        Task<int?> GoToAsync(string url);
        Task FillAsync(string selector, string text);
        Task ClickAsync(string selector);
        Task HoverAsync(string selector);
        /// <param name="key">A name that Playwright has, such as Enter or Control+A</param>
        Task PressAsync(string selector, string key);
        /// <param name="options">The text or value of each one to choose. It throws if any of them can't be</param>
        Task SelectAsync(string selector, IReadOnlyList<string> options);
        /// <summary>Ticks a check box or unticks it, however it is now. A radio button can only be ticked</summary>
        Task SetCheckedAsync(string selector, bool isChecked);
        Task DragAsync(string from, string to);
        Task WaitForAsync(string selector);
        /// <summary>Reads the only match</summary>
        /// <returns>
        /// Its text, or what is typed in it. For a check box or radio button, whether it is ticked, as a bool.
        /// For a dropdown, the text of what is chosen, which is a string[] if it can have more than one
        /// </returns>
        Task<object> ReadAsync(string selector);
        /// <summary>The same as <see cref="ReadAsync"/>, for every match there is once there is one</summary>
        Task<IReadOnlyList<object>> ReadAllAsync(string selector);
        /// <returns>What can be seen of the page, as a png</returns>
        Task<byte[]> ScreenshotAsync();
        /// <returns>Its cookies and local storage. These can be as good as a password</returns>
        Task<string> GetSessionAsync();
    }
}
