using System.Collections.Generic;
using System.Threading.Tasks;

namespace PlainSequencer.Graphs
{
    /// <summary>Something that can turn DOT notation into images</summary>
    public interface IGraphviz
    {
        /// <param name="formats">Each of svg and png that is wanted</param>
        /// <returns>The contents of a file for each format</returns>
        Task<IReadOnlyDictionary<string, byte[]>> DrawAsync(string dot, IReadOnlyCollection<string> formats);
    }
}
