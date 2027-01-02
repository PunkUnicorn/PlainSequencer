using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Text;

namespace PlainSequencer.SequenceItemActions
{
    public static class SequenceItemStatic
    {
        /// <summary>Json as data, with only its first items if the step has take_only_n. Anything else is left as text</summary>
        public static object GetResponseItems(ILogSequence logSequence, SequenceItemAbstract item, string content)
        {
            if ((content?.Length ?? -1) == 0)
                return content;

            object responseModel = null;
            var item_quantity_cap = item?.SequenceItem?.take_only_n;
            try
            {
                bool resolved = false;
                try 
                {
                    responseModel = JsonConvert.DeserializeObject<List<ExpandoObject>>(content);
                    resolved = true;
                } catch { }

                if (!resolved) try
                    {
                        responseModel = JsonConvert.DeserializeObject<List<object>>(content);
                        resolved = true;
                    } catch { }

                if (!resolved) try
                {
                    responseModel = JsonConvert.DeserializeObject<IDictionary<string, object>>(content);
                    responseModel = JsonConvert.DeserializeObject<ExpandoObject>(JsonConvert.SerializeObject(responseModel));
                    resolved = true;
                }
                catch { }

                if (!resolved)
                {
                    responseModel = JsonConvert.DeserializeObject<object>(content);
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
            return responseModel;
        }

        /// <summary>The command line's --args, by name, including any from --args-file and --stdin-args</summary>
        public static Dictionary<string, string> GetArgs(ICommandLineOptions options)
            => options?.Args?.ToDictionary(k => k.Split('=')[0], v => v.Split('=', 2).Skip(1).FirstOrDefault() ?? "");

        public static byte[] GetBytes(string str) => Encoding.UTF8.GetBytes(str);
    }
}
