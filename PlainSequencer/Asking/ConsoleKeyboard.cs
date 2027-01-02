using System;

namespace PlainSequencer.Asking
{
    /// <summary>The console's keys, which a test can stand in for</summary>
    public interface IKeyboard
    {
        /// <summary>Why it can't be used, or null. It goes after "because"</summary>
        string WhyNot { get; }
        bool IsKeyWaiting { get; }
        ConsoleKeyInfo ReadKey();
    }

    public class ConsoleKeyboard : IKeyboard
    {
        public string WhyNot
            => Console.IsInputRedirected ? "its input isn't a keyboard"
            : Console.IsOutputRedirected ? "its output goes to a file or another program"
            : null;

        public bool IsKeyWaiting => Console.KeyAvailable;

        public ConsoleKeyInfo ReadKey() => Console.ReadKey(intercept: true);
    }
}
