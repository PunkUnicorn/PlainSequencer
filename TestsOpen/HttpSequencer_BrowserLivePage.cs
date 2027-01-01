using FluentAssertions;
using PlainSequencer.Browser;
using PlainSequencer.Options;
using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The --live page in a real browser, so these need Edge on Windows, or Chrome on Linux
    /// </summary>
    [Collection(OneAtATime.Name)]
    public class HttpSequencer_BrowserLivePage : LivePageTest
    {
        /// <summary>Looks at the page with the browser step, in a run of its own</summary>
        private string Look(string name, string actions)
        {
            var filename = Path.Combine(folder, $"{name}.yaml");
            File.WriteAllText(filename, $"sequence:\n  - name: look\n    browser:\n      url: '{address}'\n      max_wait_seconds: 60\n      actions:\n{actions}");
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename }, jitBrowserStep: new JitBrowserStep(HttpSequencer_Browser.BuiltFolder));
            result.IsSuccess.Should().BeTrue(result.Error);
            return result.Output;
        }

        [Fact]
        public async Task RedrawsAsTheRunGoesOn_AndKeepsTheEnd()
        {
            Task<string> staying = null;
            string during = null;

            // One page looks part way through. The other chooses a step, and stays until the end
            Run(_ => staying = Task.Run(() => Look("stay", @"
        - click: 'g.node:has-text(""first"")'
        - read: { selector: '#live:has-text(""The run has ended"")', name: ended }
        - read: { selector: 'g.node:has-text(""Result"")', name: last }
        - read_all: { selector: 'g.node', name: nodes }
        - read: { selector: '#about section:visible', name: chosen }
")), async () => during = await Task.Run(() => Look("during", @"
        - read: { selector: 'g.node.running', name: running }
        - read: { selector: '#heading', name: heading }
")), maxWait: TimeSpan.FromMinutes(1)).IsSuccess.Should().BeTrue();

            during.Should().Contain("http, running").And.Contain("Running. 2 steps so far");
            (await staying).Should().ContainAll("The run has ended", "Result", "first", "second", "(hidden) and more").And.NotContain("running");
        }

        /// <summary>More steps than are animated, and far more than could be redrawn in time if each line's way to its new place was worked out</summary>
        [Fact]
        public async Task KeepsUpWithABigRun()
        {
            Task<string> staying = null;

            Run(_ => staying = Task.Run(() => Look("big", @"
        - click: 'g.node:has-text(""second"")'
        - click: '#in'
        - read: { selector: '#live:has-text(""The run has ended"")', name: ended }
        - read: { selector: 'g.node:has-text(""Result"")', name: last }
        - read: { selector: '#heading', name: heading }
        - read_all: { selector: 'g.node', name: nodes }
        - read: { selector: '#about section:visible', name: chosen }
")), () => Task.Delay(1500), maxWait: TimeSpan.FromMinutes(1), yaml: Many(150, "  - name: second\n    http: { method: get, url: 'https://api.test/second' }")).IsSuccess.Should().BeTrue();

            var page = await staying;
            page.Should().ContainAll("The run has ended", "after 301 steps", "150 of 150, transform", "https://api.test/second").And.NotContain("running");
            page.Split("transform, ").Length.Should().Be(301);
        }
    }
}
