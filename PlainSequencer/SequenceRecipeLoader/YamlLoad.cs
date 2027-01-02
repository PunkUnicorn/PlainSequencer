using PlainSequencer.YamlExtensions;
using SharpYaml.Serialization;
using System;
using System.IO;

namespace PlainSequencer.SequenceRecipeLoader
{
    public static class YamlLoad
	{
		/// <summary>
		/// Loads a yaml file into POCO of type Y
		/// </summary>
		/// <typeparam name="Y">POCO representing structure of the yaml</typeparam>
		/// <param name="filename">yaml filename. If null, will use a default of a yaml file with the same name as the calling assembly</param>
		/// <returns>Instance of Y</returns>
		static public Y Load<Y>(string filename) where Y : class, new()
		{
			try
			{
			//	var exePath = Assembly.GetExecutingAssembly().Location;//GetExecutingAssembly().CodeBase;

			//	var fallbackYamlFilename
			//		= Path.ChangeExtension(
			//			Path.GetFileName(exePath), "yaml");

				//var useFilename = filename != null
				//	? filename
				//	: File.Exists(fallbackYamlFilename)
				//		? fallbackYamlFilename
				//		: throw new ArgumentException($"{fallbackYamlFilename} not found.");

				return LoadYamlFileUnguarded<Y>(filename);
			}
			catch (Exception e) when (e is not UnknownSettingsException)
			{
				Console.Error.WriteLine(e.Message);
				return null;
			}
		}

		static private T LoadYamlFileUnguarded<T>(string filename)
		{
			return LoadYamlContentsUnguarded<T>(File.ReadAllText(filename));
		}

		static public T LoadYamlContentsUnguarded<T>(string contents)
		{
			using (var reader = new StringReader(contents))
			{
				var yaml = new YamlStream();

				yaml.Load(reader);

				if (yaml.Documents.Count == 0 || yaml.Documents[0].RootNode is not YamlMappingNode mapping)
					throw new InvalidDataException("This isn't a recipe. A recipe has settings at the top, such as sequence:, with the steps in it");

				return mapping.ToPoco<T>();
			}
		}

	}
}
