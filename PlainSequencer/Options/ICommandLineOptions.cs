using PlainSequencer.Recipe;
using System.Collections.Generic;
using System.Dynamic;

namespace PlainSequencer.Options
{
    public interface ICommandLineOptions
    {
        SequenceRecipe Direct { get; set; }
        bool IsStdIn { get; set; }
        bool IsStdInModel { get; set; }
        string JsonFile { get; set; }
        //string Variables { get; set; }
        string YamlFile { get; set; }

        /// <summary>These include any from --args-file</summary>
        public IEnumerable<string> Args { get; }
        IEnumerable<string> ArgsFiles { get; }

        bool IsQuiet { get; }
        bool IsVerbose { get; }
        string ProgressFile { get; }
        bool IsErrorsToStdOut { get; }
        bool IsNoExpandable { get; }
        string HtmlFile { get; }
        IEnumerable<string> GraphFiles { get; }
        bool IsDrawRecipe { get; }
        bool IsCheckRecipe { get; }
        string Live { get; }
        bool IsLiveNoOpen { get; }
        IEnumerable<string> Hide { get; }
    }
}