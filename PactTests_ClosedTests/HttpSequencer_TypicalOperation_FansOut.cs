using Autofac;
using FluentAssertions;
using Newtonsoft.Json;
using PactTests_Shared;
using PlainSequencer;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Script;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace PactTests_ClosedTests
{
    public class HttpSequencer_TypicalOperation_FansOut
    {
        private readonly ExpectedRequests api = new ExpectedRequests();
        private readonly ITestOutputHelper mrOutput;

        public HttpSequencer_TypicalOperation_FansOut(ITestOutputHelper output)
        {
            mrOutput = output;
        }

        private SequenceScript MakeYamlSequence(string commandPostfix, bool outputDespiteErrors=false)
        {
            return new SequenceScript
            {
                is_output_after_failure = outputDespiteErrors,
                sequence = new List<SequenceItem>
                {
                    /* First */
                    new SequenceItem
                    {
                        name = $"one-of-two-{commandPostfix}",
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
                        name = $"two-of-two-{commandPostfix}",
                        is_model_array = true,
                        http = new Http
                        {
                            header = new NamedStringList { new KeyValuePair<string, string>("Accept", "application/json" ) },
                            method = "GET",
                            url = $"{ExpectedRequests.Url}/second/" + "{{model.Id}}"
                        }
                    },
                }
            };
        }

        private void ExpectDetail(string id) => api.ExpectGetJson($"/second/{id}", new { detail = $"More detail for id {id}" });

        private void ExpectDetailFails(string id) => api.ExpectGet($"/second/{id}", "application/json", "<html><body>", "text/html", status: 410);

        [Fact]
        public void FansOutThree_ExpectedSuccess()
        {
            /* 𝓐𝓻𝓻𝓪𝓷𝓰𝓮 */

            api.ExpectGetJson("/first", new List<object> {
                new { Id = "00000001" },
                new { Id = "00000002" },
                new { Id = "00000003" },
            });

            ExpectDetail("00000001");
            ExpectDetail("00000002");
            ExpectDetail("00000003");

            var testOptions = new CommandLineOptions { Direct = MakeYamlSequence("expect-success") };
            using (var container = AutofacTestSession.ConfigureTestSession(testOptions, api))
            using (var scope = container?.BeginLifetimeScope())
            {
                Assert.NotNull(scope); // "Test malfunction: can't create DI scope"
                var provider = scope.Resolve<IApplication>();


                /* 𝓐𝓬𝓽 */

                var result = Task.Run(() => provider.RunAsync(null)).Result;

                /* 𝓐𝓼𝓼𝓮𝓻𝓽 */

                Assert.True(result);
                api.Verify();

                var output = container.Resolve<ConsoleOutputterTest>();
                var actual = JsonConvert.SerializeObject(JsonConvert.DeserializeObject(output.Output), Formatting.None);
                var expected = "[{'detail':'More detail for id 00000001'},{'detail':'More detail for id 00000002'},{'detail':'More detail for id 00000003'}]".Replace('\'', '"');

                actual.Should().Be(expected);

                /* 𝓢𝓮𝓺𝓾𝓮𝓷𝓬𝓮 𝓓𝓲𝓪𝓰𝓻𝓪𝓶 */

                var sequenceNotation = container.Resolve<ILogSequence>().GetSequenceDiagramNotation(MethodBase.GetCurrentMethod().Name);
                mrOutput.WriteLine(sequenceNotation);

                Regex MakeRegex(int i)
                    => new Regex(@$"^.*one of two expect success->two of two expect success:.*0000000{i}.*$", RegexOptions.Multiline);

                sequenceNotation.Should().StartWith($"title {MethodBase.GetCurrentMethod().Name}");
                sequenceNotation.Should().MatchRegex(MakeRegex(1));
                sequenceNotation.Should().MatchRegex(MakeRegex(2));
                sequenceNotation.Should().MatchRegex(MakeRegex(3));

                output.Error.Should().BeEmpty();
            }
        }

        [Theory]
        [InlineData(false, "")]
        [InlineData(true, "[{\"detail\":\"More detail for id 00000001\"},{\"detail\":\"More detail for id 00000003\"}]")]
        public void FansOutThree_ExpectedFailForOne(bool outputDespiteErrors, string expectedOutput)
        {
            /* 𝓐𝓻𝓻𝓪𝓷𝓰𝓮 */

            api.ExpectGetJson("/first", new List<object> {
                new { Id = "00000001" }, // <--- Expected success
                new { Id = "00000002" }, // <--- Expected fail
                new { Id = "00000003" }, // <--- Expected success
            });

            ExpectDetail("00000001");
            ExpectDetailFails("00000002");
            ExpectDetail("00000003");

            var testOptions = new CommandLineOptions { Direct = MakeYamlSequence("expect-fail-on-the-second-only", outputDespiteErrors) };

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

                var output = container.Resolve<ConsoleOutputterTest>();
                var actual = output.Output.Length == 0
                    ? output.Output
                    : JsonConvert.SerializeObject(JsonConvert.DeserializeObject(output.Output), Formatting.None);

                actual.Should().Be(expectedOutput);


                /* 𝓢𝓮𝓺𝓾𝓮𝓷𝓬𝓮 𝓓𝓲𝓪𝓰𝓻𝓪𝓶 */

                var title = $"{MethodBase.GetCurrentMethod().Name} {nameof(outputDespiteErrors)}={outputDespiteErrors}";
                var sequenceNotation = container.Resolve<ILogSequence>().GetSequenceDiagramNotation(title);
                mrOutput.WriteLine(sequenceNotation);               
                
                sequenceNotation.Should().StartWith($"title {title}");
                Regex MakeRegex(int i, char a) 
                    => new Regex(@$"^.*one of two expect fail on the second only-{a}two of two expect fail on the second only:.*0000000{i}.*$", RegexOptions.Multiline);

                sequenceNotation.Should().MatchRegex(MakeRegex(1, '>'));
                sequenceNotation.Should().MatchRegex(MakeRegex(2, 'x'));
                sequenceNotation.Should().MatchRegex(MakeRegex(3, '>'));

                var expectedLastLineRegex = new Regex("^.*two of two expect fail on the second only-xResult:.*More detail for id 00000001.*More detail for id 00000003.*$", RegexOptions.Multiline);
                if (outputDespiteErrors)
                    sequenceNotation.Should().MatchRegex(expectedLastLineRegex);
                else
                    sequenceNotation.Should().NotMatchRegex(expectedLastLineRegex);

                if (output.Error.Length > 0)
                    mrOutput.WriteLine($"\nStderr:\n{output.Error}");
            }
        }

        [Theory]
        [InlineData(false, "")]
        [InlineData(true, "[{\"detail\":\"More detail for id 00000003\"}]")]
        public void FansOutThree_ExpectedFailForTwo(bool outputDespiteErrors, string expectedOutput)
        {
            /* 𝓐𝓻𝓻𝓪𝓷𝓰𝓮 */

            api.ExpectGetJson("/first", new List<object> {
                new { Id = "00000001" }, // <--- Expected fail
                new { Id = "00000002" }, // <--- Expected fail
                new { Id = "00000003" }, // <--- Expected success
            });

            ExpectDetailFails("00000001");
            ExpectDetailFails("00000002");
            ExpectDetail("00000003");

            var testOptions = new CommandLineOptions { Direct = MakeYamlSequence("expect-fail-on-the-first-two", outputDespiteErrors) };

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

                var output = container.Resolve<ConsoleOutputterTest>();
                var actual = output.Output.Length == 0
                    ? output.Output
                    : JsonConvert.SerializeObject(JsonConvert.DeserializeObject(output.Output), Formatting.None);

                actual.Should().Be(expectedOutput);
                
                /* 𝓢𝓮𝓺𝓾𝓮𝓷𝓬𝓮 𝓓𝓲𝓪𝓰𝓻𝓪𝓶 */

                var title = $"{MethodBase.GetCurrentMethod().Name} {nameof(outputDespiteErrors)}={outputDespiteErrors}";
                var sequenceNotation = container.Resolve<ILogSequence>().GetSequenceDiagramNotation(title);
                mrOutput.WriteLine(sequenceNotation);

                sequenceNotation.Should().StartWith($"title {title}");
                Regex MakeRegex(int i, char a)
                    => new Regex(@$"^.*one of two expect fail on the first two-{a}two of two expect fail on the first two:.*0000000{i}.*$", RegexOptions.Multiline);

                sequenceNotation.Should().MatchRegex(MakeRegex(1, 'x'));
                sequenceNotation.Should().MatchRegex(MakeRegex(2, 'x'));
                sequenceNotation.Should().MatchRegex(MakeRegex(3, '>'));

                var expectedLastLineRegex = new Regex("^.*two of two expect fail on the first two-xResult:.*More detail for id 00000003.*$", RegexOptions.Multiline);
                if (outputDespiteErrors)
                    sequenceNotation.Should().MatchRegex(expectedLastLineRegex);
                else
                    sequenceNotation.Should().NotMatchRegex(expectedLastLineRegex);

                // stderr
                mrOutput.WriteLine($"\nStderr:\n{output.Error}");

                output.Error.Should().StartWith("expandable+");
                output.Error.Should().MatchRegex(MakeRegex(1, 'x'));
                output.Error.Should().MatchRegex(MakeRegex(2, 'x'));
                output.Error.Should().NotMatchRegex(MakeRegex(3, '>'));
                output.Error.Should().EndWith($"end{Environment.NewLine}");
            }
        }
    }
}
