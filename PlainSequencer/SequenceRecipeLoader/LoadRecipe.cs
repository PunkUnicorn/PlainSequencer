using PlainSequencer.Recipe;
using System.IO;

namespace PlainSequencer.SequenceRecipeLoader
{
    public class LoadRecipe : ILoadRecipe
    {
        public SequenceRecipe LoadYamlFile(string filename) => YamlLoad.Load<SequenceRecipe>(filename);

        public SequenceRecipe LoadJsonFile(string filename)
        {
            var contents = File.ReadAllText(filename);
            return StrictDeserializer.Deserialize<SequenceRecipe>(contents);
        }

        public SequenceRecipe ConvertUnknownContents(string contents)
        {
            var judge = contents.TrimStart();
            if (judge.StartsWith('[') || judge.StartsWith("{"))
                return StrictDeserializer.Deserialize<SequenceRecipe>(contents);

            return YamlLoad.LoadYamlContentsUnguarded<SequenceRecipe>(contents);
        }
    }
}
