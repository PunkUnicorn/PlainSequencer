using FluentAssertions;
using Newtonsoft.Json.Linq;
using PlainSequencer.Browser;
using PlainSequencer.Graphs;
using PlainSequencer.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The browser step, against a small shop of its own. These need Edge on Windows or Chrome on Linux, but no internet.
    /// </summary>
    [Collection(OneAtATime.Name)]
    public class HttpSequencer_Browser : IDisposable, IClassFixture<HttpSequencer_Browser.Shop>
    {
        /// <summary>Search results take a moment to appear, and the basket needs the cookie from signing in</summary>
        public class Shop : IDisposable
        {
            private readonly HttpListener listener = new HttpListener();
            private readonly List<HttpListenerResponse> meeting = new List<HttpListenerResponse>();
            private int flakyVisits;

            public string Url { get; }

            public Shop()
            {
                Url = $"http://127.0.0.1:{FreePort.Find()}";
                listener.Prefixes.Add($"{Url}/");
                listener.Start();
                // Off xUnit's own few threads, or the pages have to wait whenever other tests are blocking all of them
                _ = Task.Run(ServeAsync);
            }

            public void Dispose() => listener.Close();

            private async Task ServeAsync()
            {
                while (true)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await listener.GetContextAsync();
                    }
                    catch (Exception) when (!listener.IsListening)
                    {
                        return;
                    }

                    var response = context.Response;
                    if (context.Request.Url.AbsolutePath == "/meet")
                    {
                        WaitToMeet(response);
                        continue;
                    }

                    var body = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8>" + Page(context.Request, response));
                    response.ContentType = "text/html; charset=utf-8";
                    response.OutputStream.Write(body);
                    response.Close();
                }
            }

            /// <summary>Nobody gets this page until two have asked for it</summary>
            private void WaitToMeet(HttpListenerResponse response)
            {
                meeting.Add(response);
                if (meeting.Count < 2)
                    return;

                foreach (var visitor in meeting)
                {
                    visitor.ContentType = "text/html; charset=utf-8";
                    visitor.OutputStream.Write(Encoding.UTF8.GetBytes("<h1>Hello both</h1>"));
                    visitor.Close();
                }
                meeting.Clear();
            }

            /// <summary>The sizes take a moment to appear. The card uses html's own dragging, and the box follows the mouse</summary>
            private const string FormPage = @"
<select id=size><option value=''>Choose...</option></select>
<select id=extras multiple><option value=m>Milk</option><option value=s>Sugar</option><option value=l>Lemon</option></select>
<input type=checkbox id=news checked><input type=checkbox id=wrap><input type=radio name=post id=slow checked><input type=radio name=post id=fast>
<input id=code onkeydown=""if (event.key == 'Enter') this.value = 'entered ' + this.value"">
<div id=menu>Menu<div id=item style='display: none'>Item</div></div>
<div id=card draggable=true style='width: 90px'>card</div><div id=box style='position: absolute; left: 300px; top: 400px; width: 40px; height: 40px'>box</div>
<div id=basket style='width: 200px; height: 80px'>empty</div>
<script>
setTimeout(() => size.innerHTML += `<option value=1 disabled>Large tin</option><option value=2>Small   bag</option><option value=3>Large bag</option><option value=4>Large box</option>`, 300);
menu.onmouseenter = () => item.style.display = 'block';
card.ondragstart = e => e.dataTransfer.setData('text', 'card');
basket.ondragover = e => e.preventDefault();
basket.ondrop = e => { e.preventDefault(); basket.textContent = 'has ' + e.dataTransfer.getData('text'); };
box.onmousedown = () => document.onmousemove = e => { box.style.left = e.clientX - 20 + 'px'; box.style.top = e.clientY - 20 + 'px'; };
document.onmouseup = () => { document.onmousemove = null; const a = box.getBoundingClientRect(), b = basket.getBoundingClientRect(); if (a.top > b.top && a.bottom < b.bottom) box.textContent = 'dropped'; };
</script>";

            private string Page(HttpListenerRequest request, HttpListenerResponse response)
            {
                switch (request.Url.AbsolutePath)
                {
                    case "/search":
                        return "<input id=search><button id=go>Go</button><ul id=out></ul><script>go.onclick = () => setTimeout(() => out.innerHTML = "
                            + "['small', 'large'].map((size, i) => `<li><b>${search.value} ${size}</b> <span class=price>£${i + 4}.50</span></li>`).join(''), 300)</script>";
                    case "/sign-in":
                        response.Headers.Add("Set-Cookie", $"who={request.QueryString["who"]}; Path=/");
                        return "<h1>Welcome</h1>";
                    case "/basket":
                        return $"<h1>{(request.Cookies["who"] is { } who ? $"Basket of {who.Value}" : "Please sign in")}</h1>";
                    case "/form":
                        return FormPage;
                    case "/locked":
                        return "<input id=password disabled>";
                    case "/flaky":
                        return ++flakyVisits < 3 ? "<h1>Busy</h1>" : "<h1>Open</h1><i id=ready>ready</i>";
                    default:
                        response.StatusCode = 404;
                        return "<h1>Lost</h1>";
                }
            }
        }

        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");
        private readonly Shop shop;

        public HttpSequencer_Browser(Shop shop)
        {
            this.shop = shop;
            Directory.CreateDirectory(folder);
        }

        public void Dispose() => Directory.Delete(folder, true);

        /// <summary>Where building PlainSequencer.JitBrowserStep puts it. The tests are in the same place in their own project</summary>
        internal static string BuiltFolder
        {
            get
            {
                var framework = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
                return Path.Combine(framework.Parent.Parent.Parent.Parent.FullName, "PlainSequencer", "bin", framework.Parent.Name, framework.Name, "jit_browser_step");
            }
        }

        private string HtmlFile => Path.Combine(folder, "run.html");

        private string[] Pictures => Directory.GetFiles(folder, "*.png", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(name => name).ToArray();

        /// <param name="steps">The recipe's sequence, where SHOP is the shop's url</param>
        private RecipeRunner.Result Run(string steps, string settings = "", string jitFolder = null, params string[] args)
        {
            var filename = Path.Combine(folder, "recipe.yaml");
            File.WriteAllText(filename, $"run_id: fixed\nworking_directory: '{folder}'\n{settings}\nsequence:\n{steps.Replace("SHOP", shop.Url)}");
            var options = new CommandLineOptions { YamlFile = filename, IsVerbose = true, HtmlFile = HtmlFile, Args = args.Any() ? args : null };
            return RecipeRunner.Run(options, jitBrowserStep: new JitBrowserStep(jitFolder ?? BuiltFolder));
        }

        private const string Search = @"
  - name: words
    transform:
      new_model_template: '{ ""product"": ""tea περὶ"" }'
  - name: search
    browser:
      url: SHOP/search
      actions:
        - fill: { selector: '#search', text: '{{model.product}}' }
        - click: '#go'
        - read: { selector: '.price >> nth=0', name: price }
        - read_all: { selector: 'li b', name: products }
        - read: { selector: '#search', name: typed }
        - screenshot: 'pictures/{{model.product}}.png'
      save:
        filename: '{{this_model.price}}.json'
";

        [Fact]
        public void Actions_FillClickWaitAndRead_AndTheNextStepGetsWhatWasRead()
        {
            var result = Run(Search + @"
  - name: use it
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model.price}} / {{model.products | array.join "", ""}} / {{model.typed}}'
");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("£4.50 / tea περὶ small, tea περὶ large / tea περὶ");
            File.Exists(Path.Combine(folder, "£4.50.json")).Should().BeTrue();
        }

        [Fact]
        public void RepeatUntil_OpensThePageAgainForEachGo()
        {
            var result = Run(@"
  - name: look
    repeat_until: '{{repeat_no == 2}}'
    browser:
      url: SHOP/form
      actions:
        - read: { selector: '#code', name: before }
        - fill: { selector: '#code', text: 'go {{repeat_no}}' }
        - read: { selector: '#code', name: after }
        - screenshot: 'go {{repeat_no}}.png'
");
            result.IsSuccess.Should().BeTrue(result.Error);
            var read = JObject.Parse(result.Output);
            ((string)read["before"]).Should().BeEmpty("it's a new page");
            ((string)read["after"]).Should().Be("go 2");
            Directory.GetFiles(folder, "go *.png").Should().HaveCount(2);
        }

        [Fact]
        public void Screenshot_OverAnotherItems_Fails_WithoutARetry_ButWithItsPicture()
        {
            var result = Run(@"
  - name: look
    is_fan_out: true
    fan_out_model: '{{1..2}}'
    max_retries: 2
    browser:
      url: SHOP/form
      actions:
        - screenshot: same.png
");
            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Item 1 of a fan out has already saved to");
            Regex.Matches(result.Notation, "Going to ").Should().HaveCount(2, "each item only tries once");
            Directory.GetFiles(folder, "failed * look.png").Should().ContainSingle();
        }

        /// <summary>Does these actions on the form, and gives the step's result</summary>
        private JObject RunForm(string actions)
        {
            var result = Run($"  - name: form\n    browser:\n      url: SHOP/form\n      max_wait_seconds: 5\n      actions:\n{string.Concat(actions.Trim().Split('\n').Select(line => $"        - {line.Trim()}\n"))}");

            result.IsSuccess.Should().BeTrue(result.Error);
            return JObject.Parse(result.Output);
        }

        [Theory]
        [InlineData("Large box", "Large box")]
        [InlineData("2", "Small bag")]
        public void Select_ChoosesByTextOrValue_AndReadGivesTheText(string option, string expected)
        {
            RunForm($@"select: {{ selector: '#size', options: [ '{option}' ] }}
                read: {{ selector: '#size', name: size }}")["size"].Value<string>().Should().Be(expected);
        }

        [Fact]
        public void Select_CanChooseMoreThanOne_AndReadGivesAList()
        {
            var read = RunForm(@"select: { selector: '#extras', options: [ Milk, l ] }
                read: { selector: '#extras', name: extras }
                read: { selector: '#size', name: size }");

            read["extras"].ToObject<string[]>().Should().Equal("Milk", "Lemon");
            read["size"].Value<string>().Should().Be("Choose...");
        }

        [Fact]
        public void CheckAndUncheck_DontDependOnHowItStarted_AndReadGivesTrueOrFalse()
        {
            var read = RunForm(@"read_all: { selector: 'input[type=checkbox]', name: before }
                check: '#news'
                check: '#wrap'
                read_all: { selector: 'input[type=checkbox]', name: checked }
                uncheck: '#news'
                uncheck: '#news'
                read: { selector: '#news', name: news }
                check: '#fast'
                read_all: { selector: 'input[type=radio]', name: post }");

            read["before"].ToObject<bool[]>().Should().Equal(true, false);
            read["checked"].ToObject<bool[]>().Should().Equal(true, true);
            read["news"].Type.Should().Be(JTokenType.Boolean);
            read["news"].Value<bool>().Should().BeFalse();
            read["post"].ToObject<bool[]>().Should().Equal(false, true);
        }

        [Fact]
        public void HoverPressAndDrag_DoWhatAPersonWould()
        {
            var read = RunForm(@"hover: '#menu'
                click: '#item'
                fill: { selector: '#code', text: abc }
                press: { selector: '#code', key: Enter }
                read: { selector: '#code', name: code }
                drag: { from: '#card', to: '#basket' }
                read: { selector: '#basket', name: basket }
                drag: { from: '#box', to: '#basket' }
                read: { selector: '#box', name: box }");

            read["code"].Value<string>().Should().Be("entered abc");
            read["basket"].Value<string>().Should().Be("has card");
            read["box"].Value<string>().Should().Be("dropped");
        }

        [Fact]
        public void LaterActions_CanUseWhatWasRead()
        {
            // The first that can be chosen, which isn't there at first, then one picked from a list by a template
            var read = RunForm(@"read: { selector: '#size option:enabled:has-text(""Large"") >> nth=0', name: first }
                select: { selector: '#size', options: [ '{{read.first}}' ] }
                read: { selector: '#size', name: chosen }
                read_all: { selector: '#size option:enabled:not([value=""""])', name: sizes }
                select: { selector: '#size', options: [ '{{read.sizes | array.last}}' ] }
                read: { selector: '#size', name: last }
                fill: { selector: '#code', text: 'chose {{read.last}}' }
                read: { selector: '#code', name: code }");

            read["chosen"].Value<string>().Should().Be("Large bag");
            read["sizes"].ToObject<string[]>().Should().Equal("Small bag", "Large bag", "Large box");
            read["code"].Value<string>().Should().Be("chose Large box");
        }

        [Fact]
        public void Screenshot_IsSaved_AndIsInTheWebPage()
        {
            Run(Search).IsSuccess.Should().BeTrue();

            Pictures.Should().Equal("tea περὶ.png");
            var png = File.ReadAllBytes(Path.Combine(folder, "pictures", "tea περὶ.png"));
            png.Take(4).Should().Equal(0x89, (byte)'P', (byte)'N', (byte)'G');
            File.ReadAllText(HtmlFile).Should().Contain($"data:image/png;base64,{Convert.ToBase64String(png)}").And.Contain("img-src data:");
        }

        [Fact]
        public void ReadAll_CanBeFannedOut()
        {
            var result = Run(Search + @"
  - name: each
    is_fan_out: true
    fan_out_model: '{{model.products}}'
    transform:
      is_new_model_plain_text: true
      new_model_template: 'got {{model}}'
");

            result.Output.Should().ContainAll("got tea περὶ small", "got tea περὶ large");
        }

        /// <summary>Both sign in as the same session name, and neither goes on until both have</summary>
        private const string SignInTogether = @"
  - name: sign in
    is_fan_out: true
    fan_out_model: '{{[""Ann"", ""Bob""]}}'
    fan_out_max_at_once: 2
    browser:
      url: SHOP/sign-in?who={{model}}
      save_session: shop
  - name: both are in
    browser:
      url: SHOP/meet
";

        [Fact]
        public void Session_WithTheSameName_IsSeparateForEachItem()
        {
            var result = Run(SignInTogether + @"
  - name: basket
    browser:
      session: shop
      url: SHOP/basket
      actions:
        - read: { selector: h1, name: heading }
");
            result.IsSuccess.Should().BeTrue(result.Error);
            JArray.Parse(result.Output).Select(item => (string)item["heading"]).Should().Equal("Basket of Ann", "Basket of Bob");
        }

        [Fact]
        public void Session_InTheFailHole_IsTheFailedItems()
        {
            Run(SignInTogether + @"
  - name: fail
    check:
      pass_template: 'false'
", @"
fail_hole:
  is_silent_on_stderr: true
  is_fail_to_sequence: true
  sequence:
    - name: nothing yet
      transform:
        new_model_template: '1'
    - name: whose basket
      browser:
        session: shop
        url: SHOP/basket
        actions:
          - read: { selector: h1, name: heading }
        save:
          filename: baskets.txt
          is_append: true
          content_template: '{{fan_out_no}} {{this_model.heading}},'
".Replace("SHOP", shop.Url)).IsSuccess.Should().BeFalse();

            File.ReadAllText(Path.Combine(folder, "baskets.txt")).Should().Be("1 Basket of Ann,2 Basket of Bob,");
        }

        [Fact]
        public void Session_FromBeforeAFanOut_IsForEveryItem_UntilTheySaveTheirOwn()
        {
            var result = Run(@"
  - name: sign in once
    browser:
      url: SHOP/sign-in?who=Ann
      save_session: shop
  - name: first look
    is_fan_out: true
    fan_out_model: '{{[""Bob"", ""Cat""]}}'
    browser:
      session: shop
      url: SHOP/basket
      actions:
        - read: { selector: h1, name: heading }
    new_variables:
      - { key: first, value: '{{this_model.heading}}' }
      - { key: who, value: '{{model}}' }
  - name: sign in again
    browser:
      url: SHOP/sign-in?who={{who}}
      save_session: shop
  - name: second look
    browser:
      session: shop
      url: SHOP/basket
      actions:
        - read: { selector: h1, name: heading }
  - name: both
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{first}}, {{model.heading}}'
");
            result.IsSuccess.Should().BeTrue(result.Error);
            JArray.Parse(result.Output).Values<string>().Should().Equal("Basket of Ann, Basket of Bob", "Basket of Ann, Basket of Cat");
        }

        [Fact]
        public void Session_OfAnotherItem_CantBeUsed()
        {
            var result = Run(@"
  - name: sign in
    is_fan_out: true
    fan_out_model: '{{[""Ann"", ""Bob""]}}'
    browser:
      url: SHOP/sign-in?who={{model}}
      save_session: '{{model}}'
  - name: Ann's basket
    browser:
      session: Ann
      url: SHOP/basket
");
            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("no session called 'Ann'");
        }

        [Fact]
        public void Session_StaysSignedIn_OnlyForStepsThatUseIt()
        {
            var result = Run(@"
  - name: sign in
    browser:
      url: SHOP/sign-in?who={{args.user}}
      save_session: '{{args.user}}'
  - name: with
    browser:
      url: SHOP/basket
      session: Ann
      actions: [ { read: { selector: h1, name: heading } } ]
    new_variables: [ { key: signed_in, value: '{{this_model.heading}}' } ]
  - name: without
    browser:
      url: SHOP/basket
      actions: [ { read: { selector: h1, name: heading } } ]
  - name: both
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{signed_in}} / {{model.heading}}'
", args: "user=Ann");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("Basket of Ann / Please sign in");
            result.Progress.Should().NotContain("\"cookies\"");
        }

        [Fact]
        public void Fail_SaysWhatItCouldntDo_AndSavesAPicture_ForEachItem()
        {
            var result = Run(@"
  - name: 'find/it'
    is_fan_out: true
    fan_out_model: '{{1..2}}'
    browser:
      url: SHOP/basket
      max_wait_seconds: 1
      actions:
        - click: '#not-there'
");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Couldn't click #not-there");
            Pictures.Should().Equal("failed fixed find_it 2.png", "failed fixed find_it.png");
            File.ReadAllText(HtmlFile).Should().Contain("data:image/png;base64,");
        }

        [Fact]
        public async Task StoppingTheRun_StopsWaiting_AndClosesTheBrowser()
        {
            var stopper = new PlainSequencer.Stuff.RunStopper();
            var picture = Path.Combine(folder, "ready.png");
            var filename = Path.Combine(folder, "stop.yaml");
            File.WriteAllText(filename, $"working_directory: '{folder}'\nsequence:\n  - name: look\n    browser:\n      url: '{shop.Url}/basket'\n      max_wait_seconds: 600\n      actions:\n        - screenshot: ready.png\n        - wait_for: '#not-there'\n");

            var stopping = Task.Run(async () =>
            {
                while (!File.Exists(picture))
                    await Task.Delay(20);
                stopper.TryStop();
            });
            var result = RecipeRunner.Run(new CommandLineOptions { YamlFile = filename }, jitBrowserStep: new JitBrowserStep(BuiltFolder), stopper: stopper);
            await stopping;

            result.IsSuccess.Should().BeFalse();
            result.Progress.Should().Contain("- Stopped");
            Directory.GetFiles(folder, "failed*").Should().BeEmpty();

            var id = int.Parse(Regex.Match(result.Progress, @"look - Running (msedge|chrome) as process (\d+)").Groups[2].Value);
            System.Threading.SpinWait.SpinUntil(() => !System.Diagnostics.Process.GetProcesses().Any(process => process.Id == id && !process.HasExited), TimeSpan.FromSeconds(30)).Should().BeTrue();
        }

        [Fact]
        public async Task PagesOpenedAtOnce_ShareABrowser()
        {
            var jitBrowserStep = new JitBrowserStep(BuiltFolder);
            var options = new BrowserPageOptions(OperatingSystem.IsWindows() ? "msedge" : "chrome", null, false, null, TimeSpan.FromSeconds(30));
            try
            {
                var browsers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(jitBrowserStep.Get)));
                browsers.Distinct().Should().HaveCount(1);

                var headings = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
                {
                    await using var page = await jitBrowserStep.Get().OpenPageAsync(options);
                    await page.GoToAsync($"{shop.Url}/basket");
                    return await page.ReadAsync("h1");
                })));
                headings.Should().OnlyContain(heading => (string)heading == "Please sign in");
            }
            finally
            {
                await jitBrowserStep.CloseAsync();
            }
        }

        /// <summary>A blank choice fails straight away, so both items want to save a picture at about the same time</summary>
        [Fact]
        public void ItemsAtOnce_HaveTheirOwnPages_SessionsAndPictures()
        {
            var result = Run(@"
  - name: meet
    is_fan_out: true
    fan_out_model: '{{[""Ann"", ""Bob""]}}'
    fan_out_max_at_once: 2
    browser:
      url: SHOP/meet
      actions: [ { read: { selector: h1, name: heading } } ]
    new_variables:
      - key: who
        value: '{{model}}'
  - name: sign in
    browser:
      url: SHOP/sign-in?who={{who}}
      save_session: '{{who}}'
  - name: basket
    browser:
      url: SHOP/basket
      session: '{{who}}'
      actions: [ { read: { selector: h1, name: heading } } ]
      save:
        filename: '{{who}}.json'
  - name: fail
    browser:
      url: SHOP/meet
      actions: [ { select: { selector: h1, options: [ '{{nothing}}' ] } } ]
");

            result.IsSuccess.Should().BeFalse();
            File.ReadAllText(Path.Combine(folder, "Ann.json")).Should().Contain("Basket of Ann");
            File.ReadAllText(Path.Combine(folder, "Bob.json")).Should().Contain("Basket of Bob");
            Pictures.Should().Equal("failed fixed fail 2.png", "failed fixed fail.png");
        }

        [Fact]
        public void WhatIsTyped_IsNeverShown()
        {
            var result = Run(@"
  - name: works
    browser:
      url: SHOP/search
      actions: [ { fill: { selector: '#search', text: 'hunter' } } ]
  - name: fails
    browser:
      url: SHOP/locked
      max_wait_seconds: 1
      actions: [ { fill: { selector: '#password', text: '{{""hunter""}}{{1 + 1}}' } } ]
");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("Couldn't fill #password");
            (result.Error + result.Progress + result.Notation + File.ReadAllText(HtmlFile)).Should().NotContain("hunter2");
            result.Progress.Should().Contain("fill #search").And.NotContain("hunter");
        }

        [Fact]
        public void Retry_StartsAgainWithANewPage()
        {
            var result = Run(@"
  - name: flaky
    max_retries: 3
    retry_type: fast-backoff
    browser:
      url: SHOP/flaky
      max_wait_seconds: 1
      actions: [ { read: { selector: '#ready', name: state } } ]
");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("ready");
            Pictures.Should().BeEmpty("only the last fail has a picture");
        }

        [Theory]
        [InlineData("url: 'SHOP/nowhere'", "status code was 404")]
        [InlineData("actions: []", "no url")]
        [InlineData("{ url: 'SHOP/basket', session: Bob }", "no session called 'Bob'")]
        [InlineData("{ url: 'SHOP/basket', max_wait_seconds: 0 }", "more than 0")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { click: h1, wait_for: h1 } ] }", "Action 1 has click and wait_for")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { click: h1 }, { click: } ] }", "Action 2 has nothing to do")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { read: { selector: h1 } } ] }", "needs a name")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { read: { name: a } } ] }", "needs a selector")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { select: { selector: h1, options: [] } } ] }", "needs options")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { press: { selector: h1 } } ] }", "needs a key")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { drag: { from: h1 } } ] }", "needs to")]
        [InlineData("{ url: 'SHOP/form', max_wait_seconds: 2, actions: [ { select: { selector: '#size', options: [ '{{read.nothing}}' ] } } ] }", "One of its options is blank")]
        [InlineData("{ url: 'SHOP/form', max_wait_seconds: 2, actions: [ { select: { selector: '#size', options: [ Huge ] } } ] }", "Couldn't select Huge in #size")]
        [InlineData("{ url: 'SHOP/form', max_wait_seconds: 2, actions: [ { select: { selector: '#size', options: [ Large tin ] } } ] }", "Couldn't select Large tin in #size")]
        [InlineData("{ url: 'SHOP/form', max_wait_seconds: 2, actions: [ { select: { selector: '#size', options: [ Large bag, Large box ] } } ] }", "Only 1 of the 2 options")]
        [InlineData("{ url: 'SHOP/basket', actions: [ { read: { selector: h1, name: a } }, { read_all: { selector: h1, name: a } } ] }", "already has that name")]
        [InlineData("{ url: 'SHOP/search', max_wait_seconds: 2, actions: [ { click: '#go' }, { wait_for: li }, { read: { selector: li, name: a } } ] }", "strict mode")]
        public void Mistakes_FailClearly(string browser, string error)
        {
            var result = Run($"  - name: a\n    browser: {(browser.StartsWith('{') ? browser : $"{{ {browser} }}")}\n");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain(error);
        }

        [Fact]
        public void BrowserThatIsntInstalled_SaysHowToChooseAnother()
        {
            Run("  - name: a\n    browser: { url: 'SHOP/basket' }\n", "browser_channel: netscape")
                .Error.Should().ContainAll("Couldn't start the browser 'netscape'", "browser_channel");
        }

        private const string ReadBasket = "  - name: a\n    browser: { url: 'SHOP/basket', actions: [ { read: { selector: h1, name: heading } } ] }\n";

        /// <summary>The path is of Edge or Chrome, because they are what the tests already need</summary>
        [Fact]
        public void BrowserExecutablePath_IsTheBrowserThatIsUsed()
        {
            var program = BrowserGraphviz.FindProgram();
            program.Should().NotBeNull("the browser tests need Edge or Chrome");

            var result = Run(ReadBasket, "browser_executable_path: '{{args?.browser}}'", args: $"browser={program}");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("Please sign in");
            result.Progress.Should().Contain($"with {program}...");
        }

        /// <summary>As the README suggests. Without any --args, args is null</summary>
        [Theory]
        [InlineData(null)]
        [InlineData("city=Rome")]
        public void BrowserExecutablePath_FromAnArgThatIsntThere_UsesTheUsualBrowser(string arg)
        {
            var result = Run(ReadBasket, "browser_executable_path: '{{args?.browser}}'", args: arg is null ? Array.Empty<string>() : new[] { arg });

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Progress.Should().Contain(OperatingSystem.IsWindows() ? "with msedge..." : "with chrome...");
        }

        [Fact]
        public void BrowserExecutablePath_ThatIsntThere_SaysWhatItShouldBe()
        {
            var nowhere = Path.Combine(folder, "nowhere.exe");

            var result = Run(ReadBasket, $"browser_executable_path: '{nowhere}'");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll($"Couldn't start the browser '{nowhere}'", "browser_executable_path has to be the full path");
        }

        [Fact]
        public void WithoutTheJitBrowserStep_StopsBeforeTheRecipeDoesAnything()
        {
            const string save = "  - name: first\n    save: { filename: first.txt, content_template: x }\n";
            var nowhere = Path.Combine(folder, "nowhere");

            var result = Run(save + "  - name: look\n    browser: { url: 'SHOP/basket' }\n", jitFolder: nowhere);
            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll("'look' is a browser step", nowhere, "dotnet build PlainSequencer.JitBrowserStep");
            File.Exists(Path.Combine(folder, "first.txt")).Should().BeFalse();

            // Other recipes don't need it
            Run(save, jitFolder: nowhere).IsSuccess.Should().BeTrue();
        }

        [Fact]
        public void JitBrowserStepThatDoesntMatch_SaysToBuildItAgain()
        {
            var broken = Directory.CreateDirectory(Path.Combine(folder, "broken")).FullName;
            File.WriteAllText(Path.Combine(broken, "PlainSequencer.JitBrowserStep.dll"), "not a dll");

            Run("  - name: a\n    browser: { url: 'SHOP/basket' }\n", jitFolder: broken).Error.Should().ContainAll("Couldn't load the browser step", "dotnet build");
        }
    }
}
