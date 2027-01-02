using FluentAssertions;
using Newtonsoft.Json;
using PlainSequencer.Options;
using PlainSequencer.Stuff.Interfaces;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// Runs all of test1.yml and test2.yaml to test6.yaml, which each chain several free APIs together. Once against canned replies, so it
    /// always runs and needs no internet, and once against the real APIs, which only runs when asked for.
    /// </summary>
    public class HttpSequencer_FreeApis : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public void Dispose()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        #region Scaffolding

        /// <summary>
        /// The free APIs can be down or change, which isn't a bug here, so only call them when the environment variable is set
        /// </summary>
        internal class LiveFactAttribute : FactAttribute
        {
            private const string Variable = "PLAINSEQUENCER_LIVE_TESTS";

            public LiveFactAttribute()
            {
                if (Environment.GetEnvironmentVariable(Variable) != "1")
                    Skip = $"Calls the real APIs. Set the environment variable {Variable}=1 to run it";
            }
        }

        private RecipeRunner.Result Run(string recipe, IHttpClientProvider httpClientProvider = null, params string[] args)
            => RecipeRunner.Run(new CommandLineOptions
            {
                YamlFile = Path.Combine(AppContext.BaseDirectory, recipe),
                Args = args.Append($"output={folder}")
            }, httpClientProvider);

        private static string Cat(string id) => $@"{{""id"":""{id}"",""url"":""https://cdn2.thecatapi.com/images/{id}.jpg"",""width"":492,""height"":316}}";
        private static string Fact(string fact, int length) => JsonConvert.SerializeObject(new { fact, length });
        private static string Pokemon(int id, string name) => $@"{{""id"":{id},""name"":""{name}"",""is_default"":true}}";
        private static string Dog(string picture) => $@"{{""message"":""https://images.dog.ceo/breeds/{picture}"",""status"":""success""}}";
        private static string TalkingCat(string says) => $@"{{""id"":""abc"",""tags"":[""cute""],""url"":""https://cataas.com/cat/abc/says/{says}"",""mimetype"":""image/jpeg""}}";

        /// <summary>Four cats, of which the recipe should only take three, that all lead to different places</summary>
        private static CannedApis FreeApis() => new CannedApis()
            .Reply("https://api.thecatapi.com/v1/images/search?limit=10", $"[{Cat("one")},{Cat("two")},{Cat("three")},{Cat("four")}]")
            .Reply("https://catfact.ninja/fact",
                Fact("Cats say \"meow\" to people, not to other cats.", 24),
                Fact("A cat's nose is as unique as a fingerprint — C:\\nose.", 150),
                Fact("Cats sleep a lot.", 151))
            .Reply("https://pokeapi.co/api/v2/pokemon-form/25", Pokemon(25, "pikachu"))
            .Reply("https://pokeapi.co/api/v2/pokemon-form/151", Pokemon(151, "mew"))
            .Reply("https://pokeapi.co/api/v2/pokemon-form/1", Pokemon(1, "bulbasaur"))
            .Reply("https://dog.ceo/api/breeds/image/random", Dog("hound-afghan/1.jpg"), Dog("pug/2.jpg"), Dog("beagle/3.jpg"))
            .Reply("https://dog.ceo/api/breed/hound/afghan/images/random", Dog("hound-afghan/11.jpg"))
            .Reply("https://dog.ceo/api/breed/pug/images/random", Dog("pug/22.jpg"))
            .Reply("https://dog.ceo/api/breed/beagle/images/random", Dog("beagle/33.jpg"))
            .Reply("https://cataas.com/cat/says/pikachu?json=true", TalkingCat("pikachu"))
            .Reply("https://cataas.com/cat/says/mew?json=true", TalkingCat("mew"))
            .Reply("https://cataas.com/cat/says/bulbasaur?json=true", TalkingCat("bulbasaur"));

        #endregion

        [Fact]
        public void Test1_WithCannedReplies_ChainsEveryStep()
        {
            var apis = FreeApis();

            var result = Run("test1.yml", apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();

            // One call for the cats, then five for each of the three cats
            apis.Requests.Should().HaveCount(1 + 3 * 5);

            Posts(result).Select(post => post.Replace("\r", "").TrimEnd()).Should().Equal(
                Post("Cats say \"meow\" to people, not to other cats.", "one", "pikachu", "afghan hound", "hound-afghan/1.jpg", "hound-afghan/11.jpg"),
                Post("A cat's nose is as unique as a fingerprint — C:\\nose.", "two", "mew", "pug", "pug/2.jpg", "pug/22.jpg"),
                Post("Cats sleep a lot.", "three", "bulbasaur", "beagle", "beagle/3.jpg", "beagle/33.jpg"));

            ShouldDrawEveryStep(result.Notation, Test1Steps);
            result.Notation.Should().NotContain("meet the", "those steps have is_display_off");
        }

        [Fact]
        public void Test1_WhenOneCatGoesWrong_StillPostsTheOthers()
        {
            // The second cat's pokemon doesn't exist
            var apis = FreeApis().Reply("https://catfact.ninja/fact",
                Fact("First.", 24),
                Fact("Second.", 98),
                Fact("Third.", 151));

            var result = Run("test1.yml", apis);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("NotFound");
            result.Output.Should().Contain("First.").And.Contain("Third.").And.NotContain("Second.");
            apis.Requests.Count(url => url.EndsWith("/pokemon-form/99")).Should().Be(3, "max_retries is 2");

            // The fail hole's own sequence saves what went wrong
            var saved = Directory.GetFiles(folder).Should().ContainSingle().Subject;
            Path.GetFileName(saved).Should().StartWith("failed get pokemon");
            File.ReadAllText(saved).Should().Contain("NotFound");
        }

        [LiveFact]
        [Trait("Category", "Live")]
        public void Test1_WithRealApis_ChainsEveryStep()
        {
            var result = Run("test1.yml");

            result.Error.Should().BeEmpty("the real APIs should all answer. If one is down or has changed, that isn't a PlainSequencer bug");
            result.IsSuccess.Should().BeTrue();

            // The replies are different every time, so check their shape
            Posts(result).Should().HaveCount(3);
            foreach (var post in Posts(result))
            {
                Regex.Matches(post, @"\[img\]https://[^\[\s]+\[/img\]").Should().HaveCount(4, "a post has two cats and two dogs: {0}", post);
                post.Should().MatchRegex("would like to say \"[a-z0-9-]+\"");

                var breeds = Regex.Matches(post, @"images\.dog\.ceo/breeds/([^/]+)/").Select(match => match.Groups[1].Value).ToArray();
                breeds.Should().HaveCount(2);

                // Asking for a breed can also give one of its sub-breeds, such as collie-border for collie
                $"{breeds[1]}-".Should().StartWith($"{breeds[0]}-", "the second dog is looked up using the first one's breed");
            }

            ShouldDrawEveryStep(result.Notation, Test1Steps);
            result.Notation.Should().NotContain("meet the", "those steps have is_display_off");
        }

        private static string[] Posts(RecipeRunner.Result result) => JsonConvert.DeserializeObject<string[]>(result.Output);

        private static string Post(string fact, string cat, string pokemon, string breed, string dog, string otherDog) => string.Join("\n",
            fact,
            $"[img]https://cdn2.thecatapi.com/images/{cat}.jpg[/img]",
            $"This cat would like to say \"{pokemon}\":",
            $"[img]https://cataas.com/cat/abc/says/{pokemon}[/img]",
            $"Two {breed} dogs disagree:",
            $"[img]https://images.dog.ceo/breeds/{dog}[/img]",
            $"[img]https://images.dog.ceo/breeds/{otherDog}[/img]");

        /// <summary>The ones that are drawn, so without the "meet" steps</summary>
        private static readonly string[] Test1Steps = { "get cats", "check picture url", "get cat fact", "get pokemon", "get dog", "get another of that breed",
            "get cat saying the pokemon", "assemble cat post" };

        private static readonly string[] Test2Steps = { "list the churches", "find the city", "get the weather", "get the verse", "get the verse in Greek",
            "search the museum", "check something was found", "pick something ancient", "write the postcard" };

        private static readonly string[] Test2Icons = { "📜", "📍", "🌍", "📖", "📖", "🔍", "✅", "🏺", "💌" };

        /// <summary>Both recipes fan out by three after the first step</summary>
        private static void ShouldDrawEveryStep(string notation, string[] steps, string[] icons = null)
        {
            if (icons is null)
                notation.Should().Contain($"participant {steps.First()}");
            else
                foreach (var (step, icon) in steps.Zip(icons))
                    notation.Should().Contain($"participant \"{icon} {step}\" as {step}\n");

            foreach (var (from, to) in steps.Zip(steps.Skip(1)))
                Regex.Matches(notation, $"^{from}->{to}:", RegexOptions.Multiline).Should().HaveCount(3, "it goes from {0} to {1} three times", from, to);

            notation.Should().Contain($"{steps.Last()}->Result:").And.NotContain("-x");
        }

        #region test2

        private static string City(string name, string country, double latitude) => JsonConvert.SerializeObject(new { results = new[] { new { name, country, latitude, longitude = 12.5 } } });
        private static string Weather(double temperature) => $@"{{""current"":{{""time"":""2026-12-29T01:15"",""temperature_2m"":{temperature.ToString(CultureInfo.InvariantCulture)}}}}}";
        private static string Verse(string reference, string text) => JsonConvert.SerializeObject(new { reference, text });
        private static string Greek(string text) => JsonConvert.SerializeObject(new { pk = 1, text });
        private static string Art(string title, int id) => JsonConvert.SerializeObject(new { objectID = id, title, objectDate = "long ago", objectURL = $"https://www.metmuseum.org/art/collection/search/{id}" });

        /// <summary>The temperatures are 2.6, -13.2 and 9.9, which pick verses 3, 4 and 10</summary>
        private static CannedApis PostcardApis()
        {
            const string geocoding = "https://geocoding-api.open-meteo.com/v1/search", forecast = "https://api.open-meteo.com/v1/forecast", museum = "https://collectionapi.metmuseum.org/public/collection";
            return new CannedApis()
                .Reply($"{geocoding}?name=Rome&countryCode=IT&count=1", City("Rome", "Italy", 41.5))
                .Reply($"{geocoding}?name=Corinth&countryCode=GR&count=1", City("Corinth", "Greece", 37.5))
                .Reply($"{geocoding}?name=Thessaloniki&countryCode=GR&count=1", City("Thessaloniki", "Greece", 40.5))
                .Reply($"{forecast}?latitude=41.5&longitude=12.5&current=temperature_2m", Weather(2.6))
                .Reply($"{forecast}?latitude=37.5&longitude=12.5&current=temperature_2m", Weather(-13.2))
                .Reply($"{forecast}?latitude=40.5&longitude=12.5&current=temperature_2m", Weather(9.9))
                .Reply("https://bible-api.com/Romans%201:3", Verse("Romans 1:3", "concerning his Son,\n"))
                .Reply("https://bible-api.com/1%20Corinthians%201:4", Verse("1 Corinthians 1:4", "I always thank my God"))
                .Reply("https://bible-api.com/1%20Thessalonians%201:10", Verse("1 Thessalonians 1:10", "and to wait for his Son"))
                .Reply("https://bolls.life/get-verse/TISCH/45/1/3/", Greek("περὶ<S>4012</S> τοῦ<S>3588</S> υἱοῦ<S>5207</S>"))
                .Reply("https://bolls.life/get-verse/TISCH/46/1/4/", Greek("Εὐχαριστῶ<S>2168</S>"))
                .Reply("https://bolls.life/get-verse/TISCH/52/1/10/", Greek("καὶ<S>2532</S> ἀναμένειν<S>362</S>"))
                .Reply($"{museum}/v1.1/search?q=Rome&departmentId=13&isOnView=true&limit=10", @"{""total"":134,""objectIDs"":[10,11]}")
                .Reply($"{museum}/v1.1/search?q=Corinth&departmentId=13&isOnView=true&limit=10", @"{""total"":2,""objectIDs"":[20,21]}")
                .Reply($"{museum}/v1.1/search?q=Macedonia&departmentId=13&isOnView=true&limit=10", @"{""total"":1,""objectIDs"":[30]}")
                .Reply($"{museum}/v1/objects/11", Art("Gold aureus", 11))
                .Reply($"{museum}/v1/objects/20", Art("Wine jug", 20))
                .Reply($"{museum}/v1/objects/30", Art("Gold stater", 30));
        }

        [Fact]
        public void Test2_WithCannedReplies_ChainsEveryStep()
        {
            var apis = PostcardApis();

            var result = Run("test2.yaml", apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            apis.Requests.Should().HaveCount(3 * 6);

            var expected = new Dictionary<string, string>
            {
                ["postcard from Rome.txt"] = "Greetings from Rome, Italy, where it is 2.6°C!\n\nconcerning his Son,\nπερὶ τοῦ υἱοῦ\n  - Romans 1:3\n\nOn the front: Gold aureus, long ago\nhttps://www.metmuseum.org/art/collection/search/11",
                ["postcard from Corinth.txt"] = "Greetings from Corinth, Greece, where it is -13.2°C!\n\nI always thank my God\nΕὐχαριστῶ\n  - 1 Corinthians 1:4\n\nOn the front: Wine jug, long ago\nhttps://www.metmuseum.org/art/collection/search/20",
                ["postcard from Thessaloniki.txt"] = "Greetings from Thessaloniki, Greece, where it is 9.9°C!\n\nand to wait for his Son\nκαὶ ἀναμένειν\n  - 1 Thessalonians 1:10\n\nOn the front: Gold stater, long ago\nhttps://www.metmuseum.org/art/collection/search/30"
            };
            Posts(result).Select(Tidy).Should().Equal(expected.Values);
            SavedFiles().Should().BeEquivalentTo(expected);

            // Each city has its own titles. The first two are on arrows, and the last is on a step's notes
            result.Notation.Should().ContainAll("1 Thessalonians", "Corinth, Greece", "-13.2°C", "weather in Rome", "postcard from Thessaloniki");

            ShouldDrawEveryStep(result.Notation, Test2Steps, Test2Icons);
        }

        [LiveFact]
        [Trait("Category", "Live")]
        public void Test2_WithRealApis_ChainsEveryStep()
        {
            var result = Run("test2.yaml");

            result.Error.Should().BeEmpty("the real APIs should all answer. If one is down or has changed, that isn't a PlainSequencer bug");
            result.IsSuccess.Should().BeTrue();

            Posts(result).Should().HaveCount(3);
            foreach (var postcard in Posts(result))
            {
                postcard.Should().MatchRegex(@"Greetings from \w+, (Italy|Greece), where it is -?[\d.]+°C!");
                postcard.Should().MatchRegex(@"- (Romans|1 Corinthians|1 Thessalonians) 1:\d+");
                postcard.Should().MatchRegex("[\u0370-\u03ff]", "it has the verse in Greek").And.NotContain("<S>");
                postcard.Should().MatchRegex(@"https://www\.metmuseum\.org/art/collection/search/\d+");
            }
            SavedFiles().Should().HaveCount(3);

            ShouldDrawEveryStep(result.Notation, Test2Steps, Test2Icons);
        }

        /// <summary>What was saved by filename, which should be in one folder named after the run's id</summary>
        private Dictionary<string, string> SavedFiles()
        {
            var runFolder = Directory.GetDirectories(folder).Should().ContainSingle().Subject;
            Path.GetFileName(runFolder).Should().MatchRegex("^[0-9a-f]{8}$");
            return Directory.GetFiles(runFolder).ToDictionary(Path.GetFileName, file => Tidy(File.ReadAllText(file)));
        }

        private static string Tidy(string text) => text.Replace("\r", "").TrimEnd();

        #endregion

        #region test3

        private static CannedApis AwayDayApis(string excuses = "office")
        {
            static object Colleague(string first, string last, string city) => new { name = new { first, last }, location = new { city } };
            static string Excuse(string excuse) => JsonConvert.SerializeObject(new[] { new { id = 101, excuse, category = "office" } });
            const string portraits = "https://api.dicebear.com/11.x/bottts/svg?seed=";

            return new CannedApis()
                .Reply("https://randomuser.me/api/?results=3&nat=gb,ie,nz&inc=name,location",
                    JsonConvert.SerializeObject(new { results = new[] { Colleague("Ann", "Lee", "Leeds"), Colleague("Bob", "O'Hara", "Cork"), Colleague("Zoë", "King", "Nelson") } }))
                .Reply("https://corporatebs-generator.sameerkumar.website/", @"{""phrase"":""Boldly Scale Ideas""}", @"{""phrase"":""Quickly Pivot Mindshare""}", @"{""phrase"":""Calmly Own Silos""}")
                .Reply($"https://excuser-three.vercel.app/v1/excuse/{excuses}", Excuse("My \"good\" shoes are wet."), Excuse("I was asleep."), Excuse("I forgot."))
                .Reply($"{portraits}Ann%20Lee", "<svg>Ann</svg>")
                .Reply($"{portraits}Bob%20O%27Hara", "<svg>Bob</svg>")
                .Reply($"{portraits}Zo%C3%AB%20King", "<svg>Zoë</svg>");
        }

        [Fact]
        public void Test3_WithCannedReplies_PutsEveryoneInOneLetter()
        {
            var apis = AwayDayApis();

            var result = Run("test3.yaml", apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            apis.Requests.Should().HaveCount(1 + 3 * 3);

            var letter = string.Join("\n",
                "Dear all,", "",
                "Sadly, 3 of us couldn't come to the away day.", "",
                "Ann Lee from Leeds, who is busy trying to boldly scale ideas, says:", "  \"My \"good\" shoes are wet.\"", "",
                "Bob O'Hara from Cork, who is busy trying to quickly pivot mindshare, says:", "  \"I was asleep.\"", "",
                "Zoë King from Nelson, who is busy trying to calmly own silos, says:", "  \"I forgot.\"", "",
                "The next one is on Friday.");
            Tidy(JsonConvert.DeserializeObject<string>(result.Output)).Should().Be(letter);
            SavedFiles().Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["letter.txt"] = letter,
                ["portrait 1 Ann.svg"] = "<svg>Ann</svg>",
                ["portrait 2 Bob.svg"] = "<svg>Bob</svg>",
                ["portrait 3 Zoë.svg"] = "<svg>Zoë</svg>"
            });

            Regex.Matches(result.Notation, "^ask all of them->write the letter:", RegexOptions.Multiline).Should().ContainSingle("they are joined up again");
        }

        [Fact]
        public void Test3_CanHaveAnotherSortOfExcuse()
            => Run("test3.yaml", AwayDayApis("family"), "excuses=family").Error.Should().BeEmpty();

        [LiveFact]
        [Trait("Category", "Live")]
        public void Test3_WithRealApis_PutsEveryoneInOneLetter()
        {
            var result = Run("test3.yaml");

            result.Error.Should().BeEmpty("the real APIs should all answer. If one is down or has changed, that isn't a PlainSequencer bug");
            Regex.Matches(JsonConvert.DeserializeObject<string>(result.Output), @"\S from \S.*, who is busy trying to \S.*, says:\r?\n  ""\S").Should().HaveCount(3);
            SavedFiles().Where(file => file.Key.EndsWith(".svg")).Should().HaveCount(3).And.OnlyContain(file => file.Value.StartsWith("<svg"));
        }

        #endregion

        #region test4

        private static CannedApis ZooApis() => new CannedApis()
            .Reply("https://dog.ceo/api/breeds/image/random", Dog("pug/1.jpg"))
            .Reply("https://randomfox.ca/floof/", @"{""image"":""https:\/\/randomfox.ca\/images\/1.jpg"",""link"":""https:\/\/randomfox.ca\/?i=1""}")
            .Reply("https://random-d.uk/api/v2/random", @"{""message"":""Powered by random-d.uk"",""url"":""http://random-d.uk/api/1.gif""}")
            .Reply("https://images.dog.ceo/breeds/pug/1.jpg", "a dog")
            .Reply("https://randomfox.ca/images/1.jpg", "a fox")
            .Reply("https://random-d.uk/api/1.gif", "a duck");

        private static string Sign(string animal, string eats, string picture) => $"{animal}\nEats {eats}. Please do not feed.\n{picture}";

        [Fact]
        public void Test4_WithCannedReplies_HasAnAlbumAndASignForEach()
        {
            var apis = ZooApis();

            var result = Run("test4.yaml", apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            apis.Requests.Should().HaveCount(3 * 2);

            var saved = SavedFiles();
            saved.Keys.Should().BeEquivalentTo("dog sign.txt", "fox sign.txt", "duck sign.txt", "dog-1.jpg", "fox-1.jpg", "duck-1.gif", "album.html");
            saved["duck-1.gif"].Should().Be("a duck");
            Regex.Matches(saved["album.html"], "src=\"([^\"]*)\"").Select(match => match.Groups[1].Value).Should().Equal("dog-1.jpg", "fox-1.jpg", "duck-1.gif");

            Posts(result).Select(Tidy).Should().Equal(
                Sign("DOG", "slippers", "https://images.dog.ceo/breeds/pug/1.jpg"),
                Sign("FOX", "whatever is in the bin", "https://randomfox.ca/images/1.jpg"),
                Sign("DUCK", "peas, but not bread", "https://random-d.uk/api/1.gif"));
        }

        [Fact]
        public void Test4_WhenAPictureIsMissing_StillHasEverySign_ButFails()
        {
            // Not an address that can be asked for
            var missing = ZooApis().Reply("https://randomfox.ca/floof/", @"{""image"":""nowhere""}");

            var result = Run("test4.yaml", missing);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("test4-album.yaml failed");
            Posts(result).Should().HaveCount(3);
            SavedFiles().Keys.Should().Contain("fox sign.txt").And.Contain("duck-1.gif").And.NotContain(name => name.StartsWith("fox-"));
        }

        [LiveFact]
        [Trait("Category", "Live")]
        public void Test4_WithRealApis_HasAnAlbumAndASignForEach()
        {
            var result = Run("test4.yaml");

            result.Error.Should().BeEmpty("the real APIs should all answer. If one is down or has changed, that isn't a PlainSequencer bug");
            Posts(result).Should().HaveCount(3).And.OnlyContain(sign => Regex.IsMatch(sign, @"\nhttps://\S+/\S+\.\w+\r?\n$"));
            SavedFiles().Should().HaveCount(3 + 3 + 1);
        }

        #endregion

        #region test5

        private static CannedApis ComedyApis() => new CannedApis()
            .Reply("https://icanhazdadjoke.com/", @"{""id"":""a"",""joke"":""I'm \""hungry\"". Hi Hungry."",""status"":200}")
            .Reply("https://api.chucknorris.io/jokes/random?category=dev", @"{""id"":""b"",""value"":""Chuck Norris has no bugs.""}")
            .Reply("https://v2.jokeapi.dev/joke/Programming?safe-mode&type=single", @"{""error"":false,""type"":""single"",""joke"":""One line.\nAnother line.""}")
            .Reply("https://evilinsult.com/generate_insult.php?lang=en&type=json", @"{""number"":""1"",""insult"":""You smell of cheese.""}")
            .Reply("https://zenquotes.io/api/random", @"[{""q"":""Be wise"",""a"":""Somebody"",""h"":""""}]")
            .Reply("https://api.imgflip.com/get_memes", @"{""success"":true,""data"":{""memes"":[{""name"":""Zero"",""url"":""https://i.imgflip.com/0.jpg""},{""name"":""One"",""url"":""https://i.imgflip.com/1.jpg""}]}}");

        private const string Programme = "TONIGHT\n\nSomebody's Dad\n  I'm \"hungry\". Hi Hungry.\n\nChuck Norris\n  Chuck Norris has no bugs.\n\nThe Robot\n  One line.\n  Another line.\n\n"
            + "And finally, Somebody:\n  Be wise\n\nPoster: One, https://i.imgflip.com/1.jpg";

        [Fact]
        public void Test5_WithCannedReplies_PrintsTheProgramme()
        {
            var apis = ComedyApis();

            var result = Run("test5.yaml", apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            apis.Requests.Should().HaveCount(6);
            Tidy(JsonConvert.DeserializeObject<string>(result.Output)).Should().Be(Programme);
            SavedFiles().Should().BeEquivalentTo(new Dictionary<string, string> { ["programme.txt"] = Programme, ["heckle.txt"] = "You smell of cheese." });
        }

        [Fact]
        public void Test5_ForAPoliteAudience_HasNoHeckler()
        {
            var apis = ComedyApis();

            Run("test5.yaml", apis, "is_polite=true").Error.Should().BeEmpty();

            apis.Requests.Should().NotContain(url => url.Contains("evilinsult"));
            SavedFiles().Keys.Should().Equal("programme.txt");
        }

        [LiveFact]
        [Trait("Category", "Live")]
        public void Test5_WithRealApis_PrintsTheProgramme()
        {
            var result = Run("test5.yaml");

            result.Error.Should().BeEmpty("the real APIs should all answer. If one is down or has changed, that isn't a PlainSequencer bug");
            JsonConvert.DeserializeObject<string>(result.Output).Should().ContainAll("Somebody's Dad", "Chuck Norris", "The Robot")
                .And.MatchRegex(@"And finally, \S.*:\r?\n  \S").And.MatchRegex(@"Poster: \S.*, https://i\.imgflip\.com/");
            SavedFiles().Keys.Should().BeEquivalentTo("programme.txt", "heckle.txt");
        }

        #endregion

        #region test6

        /// <summary>What the API gave for a year of them, with Christmas Day and Boxing Day both moved because of the weekend</summary>
        private static CannedApis HolidayApis(string datetime = "2027-01-02T09:44:28.727806+00:00", string holidays = null)
        {
            static string Check(string country, string date, string holiday) => JsonConvert.SerializeObject(new
            {
                data = new { countryName = country, date, isPublicHoliday = holiday != null, holiday = holiday == null ? null : new { name = holiday } }
            });
            const string check = "https://randomapi.dev/api/holidays/check?country=US&date=";
            var today = datetime.Substring(0, 10);

            return new CannedApis()
                .Reply("https://time.now/developer/api/time?timezone=Europe%2FLondon", $@"{{""datetime"":""{datetime}"",""timezone"":""Europe/London""}}")
                .Reply($"https://randomapi.dev/api/holidays/next?country=GB&from={today}&count=8", holidays ?? Holidays(
                    ("2027-03-26", "Good Friday", null), ("2027-03-29", "Easter Monday", null), ("2027-05-03", "Early May Bank Holiday", null),
                    ("2027-12-25", "Christmas Day", "2027-12-27"), ("2027-12-26", "Boxing Day", "2027-12-28")))
                .Reply($"{check}2027-03-26", Check("United States", "2027-03-26", null))
                .Reply($"{check}2027-05-03", Check("United States", "2027-05-03", null))
                .Reply($"{check}2027-12-27", Check("United States", "2027-12-27", null))
                .Reply($"{check}2027-07-01", Check("United States", "2027-07-01", null))
                .Reply($"{check}2027-07-06", Check("United States", "2027-07-06", "A \"day\" off"))
                .Reply($"{check}2027-07-14", Check("United States", "2027-07-14", null));
        }

        private static string Holidays(params (string Date, string Name, string Observed)[] holidays)
            => JsonConvert.SerializeObject(new { data = holidays.Select(holiday => new { date = holiday.Date, name = holiday.Name, observed = holiday.Observed }) });

        [Fact]
        public void Test6_WithCannedReplies_PlansEveryLongWeekend()
        {
            var apis = HolidayApis();

            var result = Run("test6.yaml", apis);

            result.Error.Should().BeEmpty();
            result.IsSuccess.Should().BeTrue();
            apis.Requests.Should().HaveCount(2 + 3, "Easter is one long weekend, and so is Christmas");
            SavedFiles().Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["2027-03-26 leave request.txt"] = "GOOD FRIDAY, in 83 days\n4 days off, from Friday 26 March 2027\nBack at work on Tuesday 30 March 2027\n"
                    + "No leave needed\nThe boss has to work that day (United States), so look sorry",
                ["2027-05-03 leave request.txt"] = "EARLY MAY BANK HOLIDAY, in 119 days\n3 days off, from Saturday 01 May 2027\nBack at work on Tuesday 04 May 2027\n"
                    + "No leave needed\nThe boss has to work that day (United States), so look sorry",
                ["2027-12-27 leave request.txt"] = "CHRISTMAS DAY, in 357 days\n4 days off, from Saturday 25 December 2027\nBack at work on Wednesday 29 December 2027\n"
                    + "No leave needed\nThe boss has to work that day (United States), so look sorry"
            });
        }

        [Fact]
        public void Test6_BooksTheDaysBetweenAHolidayAndTheWeekend()
        {
            // A Thursday, a Tuesday and a Wednesday. The date is from late in the evening, somewhere far from any computer that runs this
            var apis = HolidayApis("2027-06-25T23:30:00.5-11:00", Holidays(("2027-07-01", "Thursday", null), ("2027-07-06", "Tuesday", null), ("2027-07-14", "Wednesday", null)));

            var result = Run("test6.yaml", apis);

            result.Error.Should().BeEmpty();
            SavedFiles().Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["2027-07-01 leave request.txt"] = "THURSDAY, in 6 days\n4 days off, from Thursday 01 July 2027\nBack at work on Monday 05 July 2027\n"
                    + "Please may I have Friday 02 July off?\nThe boss has to work that day (United States), so look sorry",
                ["2027-07-06 leave request.txt"] = "TUESDAY, in 8 days\n4 days off, from Saturday 03 July 2027\nBack at work on Wednesday 07 July 2027\n"
                    + "Please may I have Monday 05 July off?\nThe boss is off for A \"day\" off, so nobody will notice",
                ["2027-07-14 leave request.txt"] = "WEDNESDAY, in 19 days\n5 days off, from Wednesday 14 July 2027\nBack at work on Monday 19 July 2027\n"
                    + "Please may I have Thursday 15 July and Friday 16 July off?\nThe boss has to work that day (United States), so look sorry"
            });
        }

        [LiveFact]
        [Trait("Category", "Live")]
        public void Test6_WithRealApis_PlansEveryLongWeekend()
        {
            var result = Run("test6.yaml");

            result.Error.Should().BeEmpty("the real APIs should all answer. If one is down or has changed, that isn't a PlainSequencer bug");
            SavedFiles().Should().NotBeEmpty();
            foreach (var request in SavedFiles().Values)
                request.Should().MatchRegex(@"^\S.*, (in \d+ days|right now)\n\d+ days off, from \w+day \d+ \w+ \d{4}\nBack at work on \w+day \d+ \w+ \d{4}\n\S.*\nThe boss (is off for|has to work) \S");
        }

        #endregion
    }
}
