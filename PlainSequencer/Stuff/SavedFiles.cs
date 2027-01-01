using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.Stuff
{
    /// <summary>Something that another attempt can't put right, so the step fails without a retry</summary>
    public class NoRetryException : InvalidOperationException
    {
        public NoRetryException(string message) : base(message) { }

        /// <summary>Also finds one inside another exception, such as one that says which action it was</summary>
        public static bool IsIn(Exception e) => e is not null && (e is NoRetryException || IsIn(e.InnerException));
    }

    /// <summary>
    /// Writes the files that steps save, and remembers who wrote what during this run, so that items of a fan out can share a file but not lose each other's.
    /// Steps that run at the same time can share it
    /// </summary>
    public class SavedFiles
    {
        private readonly ConcurrentDictionary<string, SavedFile> files = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

        /// <param name="isAppend">True to add to what this run has saved there, in the lists' order. Otherwise it replaces the file, unless that is another item's</param>
        /// <param name="saveIndex">Which of the step's saves it is. A retry of the same one replaces what it wrote before</param>
        public async Task SaveAsync(string filename, byte[] content, bool isAppend, PlaceInRun place, int saveIndex = 0)
        {
            _ = content ?? throw new ArgumentNullException(nameof(content));

            var fullFilename = Path.GetFullPath(filename);
            var file = files.GetOrAdd(fullFilename, _ => new SavedFile(fullFilename));

            await file.Turn.WaitAsync();
            try
            {
                if (isAppend)
                    await file.AppendAsync(new Piece(place, saveIndex, content.Length), content);
                else
                    await file.ReplaceAsync(new Piece(place, saveIndex, content.Length), content);
            }
            finally
            {
                file.Turn.Release();
            }
        }

        private record Piece(PlaceInRun Place, int SaveIndex, int Length) : IComparable<Piece>
        {
            public int CompareTo(Piece other)
            {
                var order = Place.CompareTo(other.Place);
                return order == 0 ? SaveIndex.CompareTo(other.SaveIndex) : order;
            }
        }

        private class SavedFile
        {
            private readonly string filename;

            /// <summary>What this run has put in the file, in the same order. Anything from before this run isn't here, and is replaced</summary>
            private readonly List<Piece> pieces = new();

            public SavedFile(string filename) => this.filename = filename;

            public SemaphoreSlim Turn { get; } = new(1);

            public async Task ReplaceAsync(Piece piece, byte[] content)
            {
                if (pieces.Find(earlier => earlier.Place.IsOtherItem(piece.Place)) is { } other)
                    throw new NoRetryException($"Item {other.Place.FanOutNo} of a fan out has already saved to '{filename}', which item {piece.Place.FanOutNo} would replace. "
                        + "Put {{fan_out_no}} in the filename to have a file each, or use is_append: true in the save to share one");

                await File.WriteAllBytesAsync(filename, content);
                pieces.Clear();
                pieces.Add(piece);
            }

            public async Task AppendAsync(Piece piece, byte[] content)
            {
                // Something else has taken it away, such as a run step that has finished with it
                if (!File.Exists(filename))
                    pieces.Clear();

                if (pieces.Count == 0)
                {
                    await File.WriteAllBytesAsync(filename, content);
                    pieces.Add(piece);
                    return;
                }

                // Usually at the end. Otherwise a later item finished first, or this is a retry
                var index = pieces.FindIndex(earlier => earlier.CompareTo(piece) >= 0);
                if (index < 0)
                    index = pieces.Count;
                var isRetry = index < pieces.Count && pieces[index].CompareTo(piece) == 0;

                await using var file = new FileStream(filename, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                if (file.Length != pieces.Sum(earlier => (long)earlier.Length))
                    throw new NoRetryException($"Can't add to '{filename}', because something else has changed it since this run last saved to it");

                var start = pieces.Take(index).Sum(earlier => (long)earlier.Length);
                file.Position = start + (isRetry ? pieces[index].Length : 0);
                var after = new byte[file.Length - file.Position];
                await file.ReadExactlyAsync(after);

                file.Position = start;
                await file.WriteAsync(content);
                await file.WriteAsync(after);
                file.SetLength(file.Position);

                if (isRetry)
                    pieces[index] = piece;
                else
                    pieces.Insert(index, piece);
            }
        }
    }
}
