using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlainSequencer.SequenceItemActions
{
    public static class SequenceItemStatic
    {
        /// <summary>Dates stay as the text that they came as. Otherwise a template would write them without their time, and they would be changed to this computer's time zone</summary>
        private static readonly JsonSerializerSettings asWritten = new JsonSerializerSettings { DateParseHandling = DateParseHandling.None };

        /// <summary>
        /// What Newtonsoft would change, but isn't json. It takes a number with a zero in front as octal, so a code of 010 would be 8, and hex as a number too.
        /// Its other leniencies, such as a comma too many, are useful for json that a template writes
        /// </summary>
        private static readonly Regex notReallyJson = new Regex(@"^\s*([-+]?0[0-9xX]|[-+]?(NaN|Infinity)\b|undefined\b)");

        private static T Deserialize<T>(string json) => JsonConvert.DeserializeObject<T>(json, asWritten);

        /// <summary>Json as data, with only its first items if the step has take_only_n. Anything else is left as text</summary>
        public static object GetResponseItems(ILogSequence logSequence, SequenceItemAbstract item, string content)
        {
            if ((content?.Length ?? -1) == 0)
                return content;

            if (notReallyJson.IsMatch(content))
                return content;

            object responseModel = null;
            var item_quantity_cap = item?.SequenceItem?.take_only_n;
            try
            {
                bool resolved = false;
                try 
                {
                    responseModel = Deserialize<List<ExpandoObject>>(content);
                    resolved = true;
                } catch { }

                if (!resolved) try
                    {
                        responseModel = Deserialize<List<object>>(content);
                        resolved = true;
                    } catch { }

                if (!resolved) try
                {
                    responseModel = Deserialize<IDictionary<string, object>>(content);
                    responseModel = Deserialize<ExpandoObject>(JsonConvert.SerializeObject(responseModel));
                    resolved = true;
                }
                catch { }

                if (!resolved)
                {
                    responseModel = Deserialize<object>(content);
                }
                else if (item_quantity_cap != null && responseModel is IEnumerable<object>)
                {
                    logSequence?.Progress(item, $" taking the first {item_quantity_cap} results only...", SequenceProgressLogLevel.Diagnostic);
                    responseModel = ((IEnumerable<object>)responseModel).Take(item_quantity_cap.Value).ToList();
                }
            }
            catch
            {
                responseModel = content;
            }

            // It was only a comment, which would be lost
            if (responseModel is null && content.TrimStart().StartsWith('/'))
                return content;

            return responseModel;
        }

        /// <summary>The command line's --args, by name, including any from --args-file</summary>
        public static Dictionary<string, string> GetArgs(ICommandLineOptions options)
            => options?.Args?.ToDictionary(k => k.Split('=')[0], v => v.Split('=', 2).Skip(1).FirstOrDefault() ?? "");

        public static byte[] GetBytes(string str) => Encoding.UTF8.GetBytes(str);
    }
}
