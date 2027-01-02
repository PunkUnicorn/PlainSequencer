using PlainSequencer.Live;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Threading.Tasks;

namespace TestsOpen
{
    /// <summary>What the tests of --live share. Each test has its own address and folder</summary>
    public abstract class LivePageTest : IDisposable
    {
        protected readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");
        protected readonly string address = $"http://localhost:{FreePort.Find()}/my-run";

        protected LivePageTest() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        protected const string TwoSteps = @"
name: my run
sequence:
  - name: first
    transform: { new_model_template: '""{{args.api_key}} and more""' }
  - name: second
    http: { method: get, url: 'https://api.test/second' }
";

        private protected RecipeRunner.Result Run(Action<string> open = null, Func<Task> duringSecond = null, string live = null, bool isNoOpen = false, bool isQuiet = false, TimeSpan? maxWait = null, string yaml = TwoSteps, string graph = null)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, yaml);
            return RecipeRunner.Run(
                new CommandLineOptions { YamlFile = filename, Live = live ?? address, IsLiveNoOpen = isNoOpen, IsQuiet = isQuiet, GraphFiles = graph is null ? null : new[] { graph }, Args = new[] { "api_key=s3cretvalue" } },
                new WatchingApi(async _ =>
                {
                    await (duringSecond?.Invoke() ?? Task.CompletedTask);
                    return true;
                }),
                livePage: new LivePage(open ?? (_ => throw new InvalidOperationException("no browser in this test")), maxWait));
        }

        protected static string Many(int items, string first = "") => $@"
name: big run
sequence:
{first}
  - name: each
    is_fan_out: true
    fan_out_model: '{{{{1..{items}}}}}'
    fan_out_max_at_once: 10
    transform: {{ new_model_template: '{{{{model}}}}' }}
  - name: then
    transform: {{ new_model_template: '{{{{model}}}}' }}
";
    }
}
