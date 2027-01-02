using System;
using System.IO;
using System.Linq;
using System.Text;

namespace PlainSequencer.Asking
{
    /// <summary>
    /// The line of the console that an answer is being typed on. Other steps can have progress to show at the same time, which goes before it, and then what has been typed so far is shown again
    /// </summary>
    public class TypingLine
    {
        private const string Prompt = "> ";
        private const int UsualWidth = 80;

        private readonly object writeLock = new object();
        private readonly TextWriter writer;
        private readonly StringBuilder typed = new StringBuilder();
        private bool isTyping;

        /// <param name="writer">The console if left out. It's found each time, as it can be replaced after this is made</param>
        public TypingLine(TextWriter writer = null) => this.writer = writer;

        private TextWriter Writer => writer ?? Console.Out;

        public void Start()
        {
            lock (writeLock)
            {
                typed.Clear();
                isTyping = true;
                Writer.Write(Prompt);
            }
        }

        public void Type(char letter)
        {
            lock (writeLock)
            {
                typed.Append(letter);
                Writer.Write(letter);
            }
        }

        public void Backspace()
        {
            lock (writeLock)
            {
                if (typed.Length == 0)
                    return;

                var isPair = typed.Length > 1 && char.IsSurrogatePair(typed[^2], typed[^1]);
                // Going back only works for letters that are one space wide, and not on to the line above
                var isSimple = typed.ToString().All(letter => letter < 0x300) && Prompt.Length + typed.Length < Width;
                typed.Length -= isPair ? 2 : 1;

                if (isSimple)
                {
                    Writer.Write("\b \b");
                    return;
                }

                Writer.WriteLine();
                ShowAgain();
            }
        }

        /// <returns>What was typed</returns>
        public string Finish()
        {
            lock (writeLock)
            {
                if (isTyping)
                    Writer.WriteLine();

                isTyping = false;
                return typed.ToString();
            }
        }

        /// <summary>Everything else that is written to the console goes through here</summary>
        public void WriteAround(Action write)
        {
            lock (writeLock)
            {
                if (isTyping)
                    Writer.WriteLine();

                write();

                if (isTyping)
                    ShowAgain();
            }
        }

        private void ShowAgain() => Writer.Write(Prompt + typed);

        private int Width
        {
            get
            {
                try
                {
                    return writer is null && Console.WindowWidth > 0 ? Console.WindowWidth : UsualWidth;
                }
                catch (Exception)
                {
                    return UsualWidth;
                }
            }
        }
    }
}
