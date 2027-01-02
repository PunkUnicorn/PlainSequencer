using Autofac;
using TestsShared;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.SequenceRecipeLoader;
using PlainSequencer.Stuff;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace TestsClosed
{
    /// <summary>
    /// Big text from:
    /// https://www.messletters.com/en/big-text/
    /// 
    /// Stylish text from:
    /// https://lingojam.com/StylishTextGenerator
    /// 
    /// Blocky text from:
    /// https://fsymbols.com/generators/carty/
    /// </summary>
    public class HttpSequencer_InvalidInput_DoesntCrash
    {
        [Fact]
        public void NoYaml()
        {
            /* Arrange */
            var testOptions = new CommandLineOptions();

            /* Act */
            var provider = new Application(testOptions, null, null, null, new ConsoleOutputter(), new LogSequence(), new PlainSequencer.Browser.JitBrowserStep(), new PlainSequencer.Graphs.GraphDrawer(), new PlainSequencer.Live.LivePage(), new SecretHider(testOptions), null, new RunStopper());
            var result = Task.Run(() => provider.RunAsync(null)).Result;

            /* Assert */
            Assert.False(result);
        }

        [Fact]
        public void InvalidUrl()
        {
            /* Arrange */
            var testYamlSequence = new SequenceRecipe
            {
                sequence = new List<SequenceItem> {
                    new SequenceItem
                    {
                        name = "invalid_url",
                        http = new Http
                        {
                            header = new NamedStringList { new KeyValuePair<string, string>("Accept", "application/json" ) },
                            method = "GET",
                            url = "http://doesnt-even-exist-7djemd/totally-invalid-url"
                        }
                    }
                }
            };
            var testOptions = new CommandLineOptions { Direct = testYamlSequence };

            using (var container = AutofacTestSession.ConfigureTestSession(testOptions))
            using (var scope = container?.BeginLifetimeScope())
            {
                Assert.NotNull(scope); // "Test malfunction: can't create DI scope"
                var provider = scope.Resolve<IApplication>();

                /* Act */
                var result = Task.Run(() => provider.RunAsync(null)).Result;

                /* Assert */
                Assert.False(result);
            }
        }

        [Fact]
        public void InvalidUrlForSecondSequenceItem()
        {
            /* 𝓐𝓻𝓻𝓪𝓷𝓰𝓮 */
            var api = new ExpectedRequests()
                .ExpectGetJson("/first", new { Id = "00000001" })
                .ExpectGetFromMissingServer("http://doesnt-even-exist-7djemd/totally-invalid-url/00000001", "application/json");

            var testYamlSequence = new SequenceRecipe
            {
                sequence = new List<SequenceItem> {
                    /* First */
                    new SequenceItem
                    {
                        name = "one-of-two-url-ok",
                        http = new Http
                        {
                            header = new NamedStringList { new KeyValuePair<string, string>("Accept", "application/json" ) },
                            method = "GET",
                            url = $"{ExpectedRequests.Url}/first"
                        }
                    },
                    /* Second */
                    new SequenceItem
                    {
                        name = "two-of-two-url-doesnt-exist",
                        http = new Http
                        {
                            header = new NamedStringList { new KeyValuePair<string, string>("Accept", "application/json" ) },
                            method = "GET",
                            url = "http://doesnt-even-exist-7djemd/totally-invalid-url/{{model.Id}}"
                        }
                    }
                }
            };

            var testOptions = new CommandLineOptions { Direct = testYamlSequence };

            using (var container = AutofacTestSession.ConfigureTestSession(testOptions, api))
            using (var scope = container?.BeginLifetimeScope())
            {
                Assert.NotNull(scope); // "Test malfunction: can't create DI scope"
                var provider = scope.Resolve<IApplication>();

                /* 𝓐𝓬𝓽 */
                var result = Task.Run(() => provider.RunAsync(null)).Result;

                /* 𝓐𝓼𝓼𝓮𝓻𝓽 */
                Assert.False(result);
                api.Verify();
            }
        }

        [Fact]
        public void LoadYaml_ExpectFail()
        {
            const string invalidYamlContents = @"---
sequence_items:
  - name: should-be-invalid-yaml
    htt.... <!SYSTEM ERRORFZzzxsh he҉͇͈͎̞ ̙̫̖̻͖͞co̙͙̖̠̟̯̙m̫̦̹͔e͚̦͓̖̝s̘͖̣̼̫̠̙̀";

            using (var t = new TempFile())
            {
                /* 𝓐𝓻𝓻𝓪𝓷𝓰𝓮 */
                File.WriteAllText(t.Filename, invalidYamlContents);

                var testOptions = new CommandLineOptions { YamlFile = t.Filename };

                /* 𝓐𝓬𝓽 */
                var provider = new Application(testOptions, new LoadRecipe(), null, null, new ConsoleOutputter(), new LogSequence(), new PlainSequencer.Browser.JitBrowserStep(), new PlainSequencer.Graphs.GraphDrawer(), new PlainSequencer.Live.LivePage(), new SecretHider(testOptions), null, new RunStopper());
                var result = Task.Run(() => provider.RunAsync(null)).Result;

                /* 𝓐𝓼𝓼𝓮𝓻𝓽 */
                Assert.False(result);
            }
        }
    }
}
