using Newtonsoft.Json;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Scriban;
using PlainSequencer.Script;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    public static class SequenceItemStatic
    {
        public static dynamic GetResponseItems(ILogSequence logSequence, SequenceItemAbstract item, string content)
        {
            if ((content?.Length ?? -1) == 0)
                return content;

            dynamic responseModel = null;
            var item_quantity_cap = item?.SequenceItem?.take_only_n;
            try
            {
                bool resolved = false;
                try 
                {
                    //responseModel = JsonConvert.DeserializeObject<List<IDictionary<string, object>>>(content);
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

        public static object Clone(object model)
        {
            return model;
            //return SequenceItemStatic.GetResponseItems(null, null, model);
            if (model == null) return null;
            if (((model as string)?.Length ?? -1) == 0) return "";

            var content = JsonConvert.SerializeObject(model);
            try
            {
                bool resolved = false;
                dynamic clone = null;
                try
                {
                    clone = (List<IDictionary<string, object>>)JsonConvert.DeserializeObject<List<IDictionary<string, object>>>(content);
                    resolved = true;
                }
                catch { }

                if (!resolved) try
                {
                    clone = (List<object>)JsonConvert.DeserializeObject<List<object>>(content);
                    resolved = true;
                }
                catch { }

                if (!resolved)
                    clone = (object)JsonConvert.DeserializeObject<object>(content);                        

                return clone;
            }
            catch 
            { 
                if (model is string strModel)
                    return new String(strModel.ToArray()); 

                throw;
            }
        }

        public static async Task DoInlineSaveAsync(object content, byte[] bytes, object scribanModel, Save save, IEnumerable<Save> saves, string scriptWorkingDirectory)
        {
            foreach (var s in new[] { save }.Concat(saves ?? Enumerable.Empty<Save>()).Where(w => w is not null))
            {
                // Without a template of its own, an inline save is of this step's result. The default template would give the previous step's
                var saveContent = s.content_template is null || s.content_template == new Save().content_template
                    ? content
                    : ScribanUtil.ScribanParse(s.content_template, scribanModel);

                await SequenceItemSave.DoSaveAsync(s, saveContent, bytes, scribanModel, scriptWorkingDirectory);
            }
        }

        public static async Task<T> FailableRun<T>(ILogSequence logProgress, ISequenceItemActionRun siRun, Func<Task<T>> f)
        {
            var siAct = (ISequenceItemAction)siRun;
            logProgress.StartItem(siAct);
            var breadcrumb = (siRun as SequenceItemAbstract)?.MakeBreadcrumb();
            if (breadcrumb is not null)
                logProgress.Breadcrumb(breadcrumb.Started);
            siRun.Started = DateTime.Now;
            try 
            { 
                var result = await f();
                (siRun as SequenceItemAbstract)?.AddNewVariables();
                return result; 
            } 
            catch (Exception e) 
            {
                siRun.Exception = e;
                siRun.Fail(e);
                return default(T);
            }
            finally
            {
                siRun.Finished = DateTime.Now;
                logProgress.FinishedItem(siAct);

                var sir = (ISequenceItemResult)siRun;
                if (sir.IsFail)
                {
                    if (sir.Exception != null)
                        logProgress.Fail(siAct, sir.Exception);
                    else
                        logProgress.Fail(siAct, sir.FailMessage);

                    if (!siAct.SequenceItem.is_continue_on_failure)
                        siRun.NullResult();
                    else if (sir.ActionResult is null)
                        siRun.BlankResult();
                }

                if (breadcrumb is not null)
                    logProgress.Breadcrumb(sir.IsFail ? breadcrumb.Failed : breadcrumb.Success);
            }
        }


        /// <summary>The command line's --args, by name</summary>
        public static Dictionary<string, string> GetArgs(ICommandLineOptions options)
            => options?.Args?.ToDictionary(k => k.Split('=')[0], v => v.Split('=', 2).Skip(1).FirstOrDefault() ?? "");

        public static byte[] GetBytes(string str) => Encoding.UTF8.GetBytes(str);
    }
}
