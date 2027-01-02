using CsvHelper;
using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static PlainSequencer.SequenceItemActions.SequenceItemStatic;

namespace PlainSequencer.SequenceItemActions
{
    public class SequenceItemLoad : SequenceItemAbstract
    {
        public SequenceItemLoad(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) { }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var load = sequenceItem.load;
            var scribanModel = MakeScribanModel();

            string GetFilename(string template) => InWorkingDirectory(ScribanUtil.ScribanParse(template, scribanModel));

            string defaultVariableName;
            object loaded;
            if (!string.IsNullOrWhiteSpace(load.csv))
            {
                defaultVariableName = "csv";
                loaded = LoadedText(JsonConvert.SerializeObject(LoadCsv(GetFilename(load.csv))));
            }
            else if (!string.IsNullOrWhiteSpace(load.json))
            {
                defaultVariableName = "json";
                loaded = LoadedText(LoadJson(GetFilename(load.json)));
            }
            else if (!string.IsNullOrWhiteSpace(load.text))
            {
                defaultVariableName = "text";
                loaded = LoadedText(File.ReadAllText(GetFilename(load.text)));
            }
            else if (!string.IsNullOrWhiteSpace(load.binary))
            {
                defaultVariableName = "binary";
                BytesResponse = File.ReadAllBytes(GetFilename(load.binary));
                TextResponse = $"{BytesResponse.Length} bytes of binary content."; //Base64 encoded???
                loaded = BytesResponse;
            }
            else
                throw new InvalidOperationException("There are no populated load sections.");

            // What was loaded goes in a variable, and the model carries on as it was
            ActionResult = model;
            await DoInlineSavesAsync(load, ActionResult, BytesResponse, scribanModel);

            NewVariables.Add(string.IsNullOrWhiteSpace(load.variable_name) ? defaultVariableName : load.variable_name, loaded);
        }

        /// <summary>Text as data if it is json, otherwise as it is</summary>
        private object LoadedText(string text)
        {
            TextResponse = text;
            BytesResponse = GetBytes(text);
            return GetResponseItems(logProgress, this, text);
        }

        private string LoadJson(string filename)
        {
            var retval = File.ReadAllText(filename);
            logProgress.DataInProgress(this, $"Loaded {retval.Length} bytes from json '{filename}'...", SequenceProgressLogLevel.Brief);
            return retval;
        }

        private List<IDictionary<string, object>> LoadCsv(string filename)
        {
            var readData = File.ReadAllText(filename);
            logProgress.DataInProgress(this, $"Loaded {readData.Length} bytes from csv '{filename}'...", SequenceProgressLogLevel.Brief);

            var csvRows = new List<IDictionary<string, object>>();
            using (var reader = new StringReader(readData))
            using (var csv = new CsvReader(reader, CultureInfo.InvariantCulture))
            {
                csv.Read();
                csv.ReadHeader();
                if (csv.HeaderRecord.GroupBy(name => name).FirstOrDefault(names => names.Count() > 1) is { } same)
                    throw new InvalidOperationException($"'{filename}' has more than one column called '{same.Key}'");

                try
                {
                    while (csv.Read())
                    {
                        // Blank ones at the end are common, as some spreadsheets add them
                        if (csv.Parser.Record.Skip(csv.HeaderRecord.Length).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) is not null)
                            throw new InvalidOperationException($"Line {csv.Parser.RawRow} of '{filename}' has {csv.Parser.Count} values, but there are only {csv.HeaderRecord.Length} columns");

                        csvRows.Add(((IDictionary<string, object>)csv.GetRecord<dynamic>()).ToDictionary(k => k.Key, v => v.Value));
                    }
                }
                catch (BadDataException e)
                {
                    throw new InvalidOperationException($"Line {csv.Parser.RawRow} of '{filename}' has a quote in the wrong place. A value with a quote in it needs quotes around it, and two for each one inside", e);
                }
            }

            var headers = csvRows.FirstOrDefault()?.Keys.ToArray() ?? Array.Empty<string>();
            var detail = $" found {csvRows.Count} rows with {headers.Length} columns...";
            if (csvRows.Count > 0)
                detail += $"\n {string.Join(", ", headers)} x {csvRows.Count} rows...";

            logProgress.DataInProgress(this, detail, SequenceProgressLogLevel.Diagnostic);

            return csvRows;
        }
    }
}
