using PlainSequencer.Recipe;

namespace PlainSequencer.SequenceRecipeLoader
{
    public interface ILoadRecipe
    {
        SequenceRecipe ConvertUnknownContents(string contents);
        SequenceRecipe LoadJsonFile(string filename);
        SequenceRecipe LoadYamlFile(string filename);
    }
}