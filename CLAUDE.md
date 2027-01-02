# PlainSequencer

A boutique sequencer for testers, more a piece of art than a practical tool. It runs a YAML or JSON recipe of steps (http, command line, load, check, transform, save), then explains the run as sequence diagram notation. Keep its character: fix and extend it, but don't redesign or restyle it unless asked.

`README.md` describes it for users. `PlainSequencer/test1.yml` and `test2.yaml` are the best example recipes, `test3.yaml` to `test5.yaml` are for `recipe` and `fork` steps, `test6.yaml` is for dates, and `challenge1.yaml` to `challenge7.yaml` are to find what it can't cope with, using APIs made for testing.

## Build and test

The projects target .NET 10, so they need its SDK or a newer one.

```
dotnet build PlainSequencer.sln
dotnet test TestsOpen
dotnet test TestsClosed
dotnet run --project PlainSequencer -- --yaml PlainSequencer/test1.yml
```

- `HttpSequencer_BugHunt.cs` runs whole recipes. Put new regression tests there, one per bug.
- `HttpSequencer_RecipeSettings.cs` covers `new_variables`, `this_model`, names in templates, `retry_type`, `name`, `run_id`, `working_directory`, `command_directory`, what fails a command, and unknown or clashing settings with small YAML recipes, and is a good pattern to copy.
- `HttpSequencer_HtmlFile.cs` covers the web page, `HttpSequencer_GraphFile.cs` covers the graph, its images and its interactive page, `HttpSequencer_StdInModel.cs` covers `--stdin-model`, and `HttpSequencer_Args.cs` covers `--args` and `--args-file`.
- `HttpSequencer_Pictures.cs` covers `display_icon`, `display_title`, `display_model_title` and `is_display_off`, in all of the pictures of a run.
- `HttpSequencer_Images.cs` covers images in the web pages, `display_image`, and the note that replaces other binary data.
- `HttpSequencer_RunText.cs` covers the encoding of text to and from `run` steps.
- `HttpSequencer_Python.cs` covers the `python` step, and needs Python installed.
- `HttpSequencer_Browser.cs` covers the `browser` step, against a small shop that it serves itself. It needs Edge on Windows, or Chrome on Linux.
- `HttpSequencer_HttpMethods.cs` covers the `method`, `content_type`, `body`, and `header` and `query` names of `http` steps, by reading the raw request that was sent.
- `HttpSequencer_Uploads.cs` covers `body_file` and `form`, with the same `RawServer` as those.
- `HttpSequencer_ExpectStatus.cs` covers `expect_status`, and `response` outside of the saves.
- `HttpSequencer_FanOut.cs` covers `is_fan_out`, `fan_out_model`, `fan_out_max_at_once`, and having nothing to fan out.
- `HttpSequencer_BrokenTemplates.cs` covers templates that are found to be broken before the recipe runs, and checks that no setting is missed.
- `HttpSequencer_CheckRecipe.cs` covers `--check-recipe` and its hints. Add to its `FineRecipe` anything that a hint is wrongly given for.
- `HttpSequencer_SkipIf.cs` covers `skip_if` and `skip_breadcrumb`, and how a skipped step is drawn.
- `HttpSequencer_SavedFiles.cs` covers `fan_out_no`, `is_append`, and items that save to the same file.
- `HttpSequencer_SharedParts.cs` covers what steps share during a run, such as the log and `unique_no`.
- `HttpSequencer_Breadcrumbs.cs` covers the progress output, and `HttpSequencer_ExpandableDiagram.cs` covers the diagram's groups and titles.
- `HttpSequencer_FreeApis.cs` runs `test1.yml` and `test2.yaml` to `test6.yaml` against canned replies. Its live tests are skipped unless `PLAINSEQUENCER_LIVE_TESTS=1`, and can fail because an API is down. If one of the recipes changes, change the canned replies, and the lists of steps and icons there too. A step with `is_display_off` isn't in the list. Real replies are random, so only check their shape in the live tests. For example, asking for a collie can give a border collie.
- `HttpSequencer_Challenges.cs` checks the challenge recipes for mistakes, and has their live tests. Only `challenge4.yaml` and `challenge5.yaml` also have canned replies, so run the live tests after changing the others.
- `HttpSequencer_SideRuns.cs` covers the `recipe` and `fork` steps, and `HttpSequencer_Shape.cs` covers `--draw-recipe`.
- `HttpSequencer_RepeatUntil.cs` covers `repeat_until`, `repeat_model`, `max_repeats`, `repeat_wait_seconds` and `repeat_no`.
- `HttpSequencer_UnfinishedRun.cs` covers how a run is drawn before it ends, and `HttpSequencer_LivePage.cs` covers `--live`, with `HttpSequencer_BrowserLivePage.cs` for its page in a real browser, including links to side runs and their frames. Give tests their own `LivePage`, as the usual one opens the real browser.
- `HttpSequencer_Stopping.cs` covers Ctrl+C and being killed, and the process ids in the progress. Signals can only be sent on Linux, so on Windows try Ctrl+C and closing the window by hand if you change `StopSignals.cs`.
- `HttpSequencer_Ask.cs` covers the `ask` step in the console, and with nobody to ask, and `HttpSequencer_AskInPage.cs` covers it in the `--live` page. `Typist` stands in for someone at the console, and a test without one has no keyboard, however the tests were started. One test on Linux uses a real terminal.
- New tests should run recipes with `RecipeRunner.Run`, and shouldn't check the most time something takes. Blocking directly on `RunAsync` lets tests that run together stall each other.
- To test that items run at the same time, have them wait for each other, as `MeetingApi` does in `HttpSequencer_FanOut.cs`.
- Don't check the wording of an operating system's error, because Windows and Linux differ. To test a failure, fail a `check` step, whose message is our own.
- `RecipeRunner.Run` skips `Program.cs`. To test options, exit codes or stdin, start the real program, as `RunProgram` does in `HttpSequencer_BugHunt.cs`.
- `TestsClosed` checks every request that is sent, with `ExpectedRequests`, which stands in for an API without a server. `CannedApis` is simpler, for when only the replies matter.

### On Linux

Command steps start programs differently on Windows and Linux, and their tests have a command for each. GitHub runs every test on Linux after each push, from `.github/workflows/tests.yml`, so check that it passed before merging. Nothing does that for Windows, so ask for a run there if you're on Linux. A push that only changes `.md` files is skipped.

### Running them together

All of the tests can be run in one go. Those with time limits that a busy computer could go over are in the `OneAtATime` collection, which xUnit runs by themselves after the rest. They are the classes whose names start with `HttpSequencer_Browser`, so a `--filter` can pick them out or leave them out.

- A test's own server must run in a `Task.Run`. Otherwise it's stuck on xUnit's few threads, and can't answer while other tests are blocking them all. That used to make every `browser` step test time out when run with the rest.
- Get ports from `FreePort`. Asking for any free port can give one that something else has taken before it's used.
- If one of them times out, find out what is stuck before giving it longer.

## How it works

- `Program.cs` wires everything up with Autofac. `Application.cs` loads the recipe, runs it, prints the result and handles the fail hole.
- `Recipe/SequenceRecipe.cs` is the recipe format: every setting a recipe can use is here, and so is the list of what templates can use. Explain new ones in the comments there.
- `Options/ArgsReader.cs` reads `--args-file`, which can be stdin, and adds what it has to the options' `Args` before anything else sees them. So templates, `--hide` and `SecretHider` need nothing extra for them.
- `SequenceItemActions/` has a class for each kind of step, all based on `SequenceItemAbstract`. Each step runs the next one itself, so a run is a tree of steps, not a loop.
- `SequenceItemAbstract` does the retries, failing, new variables and progress. A step's class only has `AttemptAsync`, and `Prepare` for anything that every retry shares. Throw to fail an attempt. To fail the last one but still save, as `http` and `check` do, check `IsRetryLeft` then call `Fail`. Throw a `NoRetryException` if another attempt can't help, as `SavedFiles.cs` does.
- `SequenceItemActions Support/CompositeSequenceItemAction.cs` does the fan-out for `is_fan_out`. `FindFanOutModels` in `SequenceItemAbstract` chooses the list. It isn't a step, so it isn't in the tree. Everything after the fan-out runs once per item, and never joins up again, except by ending with its side run.
- `Logging/LogSequence.cs` records the run in a `RunRecord`, which is only facts. Its `Steps` are as if they ran one at a time, whatever order they started in, and a fail hole's first step has the failed step as its `CausedBy`. A step's `Number` is the order it started in, which never changes, while its place in `Steps` can until the run ends. `SequenceDiagramWriter.cs`, `HtmlWriter.cs`, `DotWriter.cs` and `GraphPageWriter.cs` each draw it, so put how something looks in those, and add another writer for another kind of output. The page's styles are in `HtmlPage.html`. The diagram of a failure is wrapped by the default `stderr_template` in `SequenceRecipe.cs`, so change both if you change the groups.
- `Stuff/SavedFiles.cs` writes every file that a step saves, including screenshots, and remembers which step wrote which piece. That is how it stops items replacing each other's files, and keeps `is_append` in order. A step's `Place`, from `PlaceInRun.cs`, is where it is in the tree, and gives its `fan_out_no`. It's from the lists, so it's never affected by the order that steps ran in.
- `Graphs/GraphDrawer.cs` writes the `--graph-file` files, from `DotWriter`'s notation. For images it uses `InstalledGraphviz.cs`, or else `BrowserGraphviz.cs`, which runs `Graphs/wasm-graphviz` in Edge or Chrome without Playwright. Always give that browser a new profile, as reusing one sometimes makes it hang.
- `Logging/GraphPageWriter.cs` and `GraphPage.html` make the `--graph-file run.html` page. The page draws `DotWriter`'s notation itself, with the scripts in `Graphs/d3-graphviz`, so writing it needs no Graphviz or browser. It finds a step's details by its id in the notation. `HtmlDetailsWriter.cs` writes those details for both web pages. Only put data in the page as encoded HTML, never inside a script.
- `Logging/ImageData.cs` recognises an image by its first bytes. `DataSnapshot` keeps it for the web pages, and turns any other binary data into a note for every writer. The bytes come from a step's `ResultBytes`, which only `http` has, as its result is garbled by being read as text. A screenshot or `display_image` is a `PictureRecord` instead, as it isn't the step's result.
- `Stuff/ExpandingHandler.cs` expands compressed replies. .NET can do that itself, but it adds to the request's `accept-encoding`, even one that the recipe set. It also turns on .NET's strict checks, as otherwise a compressed reply that was cut short loses its end without an error.
- `SequenceItemActions/FormWriter.cs` writes an `http` step's `form` byte for byte as a browser does. .NET's own `MultipartFormDataContent` puts quotes around the boundary and encodes names that aren't plain English, which some APIs refuse. `Stuff/FileTypes.cs` has the types that files are sent as.
- `Live/LivePage.cs` serves the `--live` page with .NET's `HttpListener`, and `LiveAddress.cs` reads the option. It's the same `GraphPage.html`, which starts empty and is sent updates as server-sent events. An update has the whole notation, and the details of each step that has changed since the last one, going by its `Version`. Anything new that changes the `RunRecord` must go through `Change` or `Changed` in `LogSequence`, or the page won't be told.
- `SequenceItemActions/Breadcrumb.cs` makes the line shown when each step starts, succeeds or fails. A mistake in a breadcrumb template falls back to a default, and never fails the step.
- `Breadcrumb.cs` also fills in a step's `display_title` and `display_model_title`, before `StartItem`, so that they are in its `StepRecord` from the start. They are kept as they were written, because tidying their spaces before `Hide` could stop a secret from being found. The writers shorten them after hiding.
- In the sequence diagram, a `display_icon` needs a `participant "🌍 name" as name` line. SequenceDiagram.org puts participants in the order it reads them, so if any step has an icon, all of them get a line.
- `RunStepAsync` in `SequenceItemAbstract` works out `skip_if` before `StartItem`, so that a skipped step is never drawn as if it was running. A skipped step is still in the tree, with its model as its result.
- `Logging/DrawnSteps.cs` decides which steps are in the pictures, and where their arrows come from, for `is_display_off`. Anything that draws a run must use it, instead of a step's own `Parent` and `CausedBy`. Counts and ids are still from all of the steps, so an id in the notation matches its details.
- `Stuff/RunStopper.cs` stops a run partway, and `StopSignals.cs` calls it for Ctrl+C and closing the window. Its token is the `cancelToken` that every step gets, so anything a step waits for has to use it. Once it's cancelled, `RunStepAsync` and `ActionAsync` throw an `OperationCanceledException`, which goes up through the whole tree to `Application`, and nothing counts it as a fail.
- `ProcessRunner.cs` ends a step's program when the run is stopped. `WindowsJob.cs` has Windows end it if PlainSequencer is killed.
- `SideRuns/` is for `recipe` and `fork` steps. `SideRecipes.cs` loads and checks their files before anything runs. `SideRunner.cs` runs one as a side run, which is a complete run of its own inside this program, with its own `Application`, `LogSequence` and options. What it shares with the main run is in `MainRun`, and is passed on explicitly. So is its `PlaceInRun`, which starts from the step that runs it, and that is how `fan_out_no`, file clashes and `is_append` work across runs.
- A side run is one step in the main `RunRecord`, with its own record in `SideRun`. The web pages draw that as a whole page, inside a frame's `srcdoc`. `LivePage` serves each side run at `/side/` and a number after the main address.
- `RepeatAsync` in `SequenceItemAbstract` does `repeat_until`, outside the retries. Each go calls `Prepare` again and changes `model`, so a step mustn't keep anything from `Prepare` that depends on the last go. `CanRepeat` in `StepType.cs` says which kinds can. The record's `Go` is the count, and it only keeps the notes, pictures and side runs of the last 3 goes. `PlaceInRun.InGo` puts the go in a step's place, so that `is_append` keeps them all in order.
- `Asking/` is for `ask` steps. `Questions.cs` has every waiting question of the whole run, including its side runs, and is the only place that decides which answer is first. `ConsoleAsker.cs` and `LivePage` only show a question and offer an answer, so another place to ask would be one more of those.
- `ConsoleAsker.cs` checks for keys, rather than waiting for a line, as that can't be stopped when the page answers, and would swallow the next question's answer. `TypingLine.cs` is the line being typed on. Everything else that writes to the console goes around it, through `ConsoleOutputter`.
- The page is sent each question's HTML once when it's asked, and again when it's answered, going by its own `Version`. It isn't part of the `RunRecord`, which only has `IsAsking` and the step's notes.
- A `fork` is beside the line, not on it. `DrawnSteps.IsBesideLine` and `Nearest` work that out for every writer.
- `Logging/ShapeMaker.cs` makes the `RunRecord` for `--draw-recipe`, from a recipe that hasn't run. `IsShape` is set on the record, and each step has a `Shape` but no `Model` or `Result`, so the writers must cope without those.
- `MakeScribanModel` in `SequenceItemAbstract` is what templates can see. `model` is the previous step's result. `WithThisModel` adds `this_model`, for the templates used once the step has its own result, and an `http` step overrides it to add `response`, which is an `HttpReply`. Anything new that templates can use must be in `BuiltInNames.cs` too, which has the names that variables can't have.
- `SequenceItemActions/PythonWrapper.py` is what a `python` step really runs. It gets the code and data as JSON through stdin, and replies through stdout. `ProcessRunner.cs` starts the program for both `run` and `python`.
- On Windows, `Utf8Console.cs` makes a `run` step's console UTF-8. A console's encoding can only be changed from inside it, so `ProcessRunner` starts another PlainSequencer as a helper in a hidden console, which changes it then starts the real program. `Program.Main` checks for the helper before anything else, so that it starts quickly. It isn't done with `cmd` and `chcp`, because `cmd` changes characters such as `%`, `&` and `^` in the arguments. The helper sends the program's own process id back through a named pipe, as the one that `ProcessRunner` started is only the helper's.
- `PlainSequencer.JitBrowserStep` is the half of the `browser` step that uses Playwright, and is optional because of its size. It builds into PlainSequencer's `jit_browser_step` folder, and `Browser/JitBrowserStep.cs` loads it from there the first time it's needed. `Browser/IBrowser.cs` is all that the two share, so only use types there that are in .NET itself. PlainSequencer must never reference that project or Playwright.

Steps can run at the same time, with `fan_out_max_at_once`, so anything they share, such as `LogSequence`, `Application`, `JitBrowserStep` and `IConsoleOutputter`, must be safe for that. A step's `Children` is a list that never changes, which `AddChildren` replaces, because another item's templates can be reading it.

`SequenceRecipeLoader/RecipeTemplates.cs` finds the settings that are templates, for `RecipeChecker.cs` to check before the recipe runs. All text in a recipe is one, unless it has a `TextIs` attribute in `SequenceRecipe.cs`. So a new setting needs nothing unless it's plain text, or only for show, as a breadcrumb is. `ScribanUtil.FindMistake` does the checking.

`SequenceRecipeLoader/RecipeHints.cs` finds the hints for `--check-recipe`, and `Scriban/TemplateNames.cs` works out which names a template needs. Anything that only some templates can use goes in `BuiltInNames.OnlyInSome`, and where it can be used goes in `RecipeHints.InAStep`.

To add a kind of step: add its settings to `SequenceItem` as an `IStepSettings`, or `IStepSettingsWithSaves` if it can save its result, write its class, then add both to the list in `StepType.cs`. Everything else, such as its breadcrumb and the check for steps with more than one kind, comes from that list. A test checks that nothing is missing from it.

## Like this on purpose

- The fail hole is passed along from step to step. Steps inside it need a different one, so that their own fails don't go back into it.
- A `browser` step opens a new page each time, and only shares the browser. A shared page clashes with fan-outs, as each item runs all its later steps before the next item starts, and a failed page gets in the way of a retry.
- `browser_channel` and `browser_executable_path` are named after Playwright's `channel` and `executablePath`, so that people who know it recognise them. They are only for `browser` steps, as drawing graphs finds its own browser.
- A `save_session` belongs to the step that saved it, and `session` looks back through `CameFrom` for the nearest with that name. So items can use the same name, but never each other's, however they are timed. That's why it isn't an error, as a filename clash is.
- Settings that only change how a step is drawn share the `display_` prefix, to group them together, or `is_display_` for a true or false one. Breadcrumbs don't have it, as they are for the progress.
- `display_model_title` belongs to the step that receives the data, because after a fan-out the step before only has the whole list. `display_title` isn't used for a diagram's participants, as 100 items would then be 100 lifelines.
- Pictures can't be customised with colours, as red and amber already mean failed and running, or with Font Awesome, as only SequenceDiagram.org has it built in. Nor are there templates for a whole output, which would tie recipes to how the writers work inside. Leaving out a whole kind of step at once could be added, if setting `is_display_off` on each one gets tedious.
- Images are shown without a setting, as their bytes already say what they are. An address in the data is never fetched to show its image, as that would be a request that the recipe didn't ask for.
- `display_image` is for what can't be recognised, such as a chart that a `python` or `run` step saves to a file. It's only for show, so nothing wrong with it fails the step. It uses the `working_directory`, as a `load` does, even though those steps run in the `command_directory`. So a `python` step's code is given `working_directory`, which is never blank there, as a blank one would mean the `command_directory`.
- An image is only shown in the step that got or made it, and not again in those that are given it, to keep the pages small.
- There are no default icons, and an emoji never changes which program draws a graph. Some older ones, such as 🌦 and 🏛, are boxes in a `.png` from an installed Graphviz on Windows, even with U+FE0F after them. The README suggests ones that work.
- In an `--args-file` with several lines, a line is always one value, even if it looks like more. Connection strings, such as Redis's `host:6379,ssl=true`, then need no quotes. Only a file with one line is split by `,`, `|` or `:`. Errors about the file never show its text, which could be a secret.
- In templates, `settings` is what was written and `step` is what happened. `settings` can't just be `step.sequence_item`, because in breadcrumbs and titles it has its templates filled in.
- A variable with a built-in name is an error. It used to replace the built-in one in every later step, and one called `step` would break the default `stderr_template`, just when something has failed.
- `skip_if` is a setting for any step, rather than a kind of step, so that the condition is beside what it's for. A blank one runs the step, so that it can come from an `--args` that wasn't given.
- A skipped step passes on its model, because the steps after it have to be given something. It doesn't skip those too, as an empty fan-out does.
- `is_fan_out` is the only switch for a fan-out, so that a recipe reads clearly. `fan_out_model` and `fan_out_max_at_once` are its details, and forgetting the switch beside them is a mistake that `RecipeChecker.cs` finds. With `is_fan_out: false` they're ignored.
- Items run one at a time unless `fan_out_max_at_once` is set, because many requests at once can overload an API or be refused by it. Each fan-out has its own limit, so 5 inside 5 can be 25 at once.
- `fan_out_no` is text even when it's only `3`, so that a template doesn't break when a second fan-out is added. It isn't called an id, because it's the item's place in the list, and changes if the list does.
- A side run is inside this program, not another PlainSequencer. A new one takes about half a second each time, and its `--args` can be seen in the computer's list of programs. `docs/new-steps.md` has the rest of the decisions for these steps.
- `repeat_until` is a setting, like `max_retries`, rather than a kind of step. A retry is for a step that failed, and a repeat is for one that worked but hasn't got what's wanted yet. An `ask` can have it, to ask until the answer will do. `check`, `load`, `save` and `fork` can't, as they would do the same thing each time, or have no result.
- `repeat_model` is a template, like `fan_out_model`, rather than a true or false to carry on from the last result. It shows what it does, and can keep part of the model. It's `{{model}}` if left out for every kind of step, even `recipe`, so that there's only one rule.
- Nothing can tell for certain that a loop will never end, so `max_repeats` only decides when to give up. That's why running out of goes is never retried. There's no time limit, as `max_repeats` with `repeat_wait_seconds` is nearly the same.
- A blank `repeat_until` answer is another go, as an API may leave something out until it's ready. It costs a typo 100 goes, but the error then shows the last model.
- Waiting isn't failing, so a repeat isn't drawn as retries, and a go that fails after its own retries isn't repeated.
- Each go can replace the files of the one before, unlike items of a fan out, as goes are one after another, like steps.
- `repeat_no` is a number and only for the nearest repeat, unlike `fan_out_no`, so that it can be a page number or be compared. Pass an outer one in as an `args` if it's needed.
- A failed `fork` doesn't stop the main recipe, but the whole run still counts as failed, so that it's never missed.
- A `recipe` or `fork` step's `file` isn't a template, so that every file can be checked before anything runs, and drawn by `--draw-recipe`.
- A side recipe only gets the `args` that its step gives it, so that it works the same by itself from the command line.
- A fan-out's results leave out an item that failed at any step. It used to leave the last thing that the item had before it failed, if `is_output_after_failure` was set.
- `--draw-recipe` isn't called `--preview`, as that sounds like a dry run that shows what would happen. It pairs with `--check-recipe`, as one draws the recipe and the other checks it, and neither runs it. Inside the program and in the pictures, what it draws is still the recipe's shape.
- `--draw-recipe` shows settings as they were written, but only shows what a `browser` step types if it's a template.
- Items that save to the same file fail, unless `is_append` is set. They used to replace each other's without an error. A step can still replace what earlier steps of its own item saved.
- `is_append` starts the file again each run, keeps to the lists' order, and allows binary files, as MP3s can be joined. It adds nothing between the pieces.
- Stopping a run isn't a fail, so it has no fail hole, which could take as long as what was being stopped. A step that was partway through is `IsStopped`, not `IsFail`.
- Only a run's steps can be stopped. Before and after them, Ctrl+C ends the program straight away, as it does the second time.
- On Linux a step's program has a second to end by itself before it's killed, as a terminal's Ctrl+C reaches it too, and it may have something to tidy up.
- Process ids are only in the progress, not in the pictures, as they're different every run. They show without `--verbose`, because nobody knows beforehand that they'll need one.
- The pictures start out saying "This run didn't finish", as nothing can write them once PlainSequencer has been killed.
- A step can't be started in the background while the rest carries on. Something later would have to wait for it, and nothing in a run joins up again. So a `fork` step waits for its recipe to end, even though it takes nothing from it.
- The `--live` page can only be looked at, apart from answering questions, and only from this computer. It checks the request's `Host`, as a website can point its own name at localhost, and a port gets a random code in its address. Trouble with the page never changes how a run goes.
- An answer changes the run, so it has to come from the page itself. `LivePage` checks the `Origin`, which another website can't fake, and that it's JSON, and the question's random id. A choice is sent as its place in the list, as its text can have a secret hidden in it there.
- An `ask` with nowhere to ask stops the recipe before it runs, unless it has a `default_answer`. One with a `skip_if` is left until it runs, so that `skip_if: '{{args.is_build}}'` works.
- An `ask`'s result is only the answer, as text, even `12` or `true`. A blank answer isn't one, as an Enter by mistake would be.
- Time to answer starts when the question is shown, as in the console it can have to wait for others. Keys typed before that are thrown away.
- An `ask` is never in the console with `--quiet` or `--progress-file`, as stdout is then only the result, and stderr is only for errors.
- An `ask`'s `picture` is a setting of its own, as `display_image` is only worked out once a step has finished. Nothing wrong with either fails the step.
- In the `--live` page, an `ask`'s `text` and `picture` come after its buttons, so that something tall can't push them out of view.
- A `--live` step is sent with all of its details, rather than when it's clicked, because the program has gone by the end of the run.
- While a run is going on, its graph doesn't say how long a step has taken so far. Otherwise it would change all the time, and be redrawn.
- The `--live` page turns off `tweenPaths` in d3-graphviz, which took 5 seconds for each redraw of 100 items.
- The browser part is only ever loaded from its own folder. A recipe can't choose what is loaded, because it has code to run.
- A `python` step runs the installed Python as a separate program, so that any package works, and a crash can't take PlainSequencer down.
- Hints are only shown by `--check-recipe`. Normal runs have no warnings, because stderr is only for errors, and stdout is for the progress and result. Hints never change the exit code, so that they can't fail a build.
- A hint has to be nearly always right, or people stop reading them. So there isn't one for an `--args` that wasn't given, as it could be left out of the check on purpose, such as a password in a build. Nor for an unquoted space in a `run` step's `args`, as that depends on the data.
- `--check-recipe` says it found no mistakes, not that the recipe works, and doesn't check what is installed.
- A `{{` with no `}}` after it is an error, from `FindMistake`, though Scriban allows it at the end of a template. Everything after the `{{` is then code, so it's only right by luck.
- A broken template stops the recipe even in a step that would be skipped, or a `fan_out_model` with `is_fan_out: false`. It could never work, so there's no reason to leave it.
- The code in a `python` step isn't a Scriban template, because Python's own braces would clash. It gets its values as data instead.
- `expect_status` is what the reply has to have, not what else is allowed. So `404` fails for a 200, as an API that lets someone in when it shouldn't is what a tester is looking for. There's no true or false setting to ignore the status, as `any` does that.
- An expected status is in the step's notes, as a 404 drawn as a success could look like a mistake.
- `response.headers` is a plain dictionary in lower case, rather than .NET's own type, so that any header can be found by name and kept in a variable. `response.request_message` is left out when a `response` is written as JSON, as its headers can have a password.
- An uploaded file's type goes by its name, not its bytes, as browsers and `curl` do. A file that isn't what its name says is a good test of an API.
- With a `body_file` or `form`, the `accept` is `*/*` rather than the `content_type`, as the reply to a picture is hardly ever a picture.
- A `form` with a `content_type` beside it is a mistake, even `multipart/form-data`, as the boundary has to be the one that `FormWriter` chose. To send a broken form on purpose, write it out in a `body`, as `challenge3.yaml` does.
- A `body_file` or `file` whose template gives a blank fails the step, though a blank setting usually means the default. Otherwise a missing `--args` would upload nothing, without an error.
- An uploaded picture isn't shown in the web pages, as the step didn't get or make it. `display_image` can show it.
- An `http` step sends its `body` with any `method`, even where that's unusual, as testers may want to see what an API does with it. Only `connect` is a mistake, as .NET can't send it as a request.

## Easy to trip over

- With `fan_out_max_at_once`, the following things change from run to run: the order of the progress and fails, which item has which `unique_no`, a step's `Number`, and so the step ids in the `--live` page. Everything else stays in the list's order, including the ids in the finished files. For a name that's the same every run, use `fan_out_no`.
- An `--args` value that wasn't given is blank in the real program, even without any `--args`. But in tests that make their own `CommandLineOptions`, `Args` is null unless it's set, so `{{args.name}}` fails the step there.
- A `run` step's `args` is split at its spaces after the template is filled in, so `script.py {{args.city}}` gives `New York` as two arguments, without an error. The quotes have to reach the program, as in `args: 'script.py "{{args.city}}"'`, because outer ones are only YAML's own. A `"` inside the value still splits it, unless it's escaped with `string.replace '"' '\\"'`.
- Objects and lists are written as JSON by `ObjectToString` in `ScribanUtil`, whatever template they're in. Text isn't, as most templates aren't JSON, so text in JSON needs `object.to_json`.
- An object that a template makes, such as `{{ { page: 1 } }}`, is one of Scriban's own types, which Newtonsoft writes with its workings in it. So `ScribanEvaluate` turns it into a plain one with `ToPlain`.
- A side recipe isn't loaded until `FindRecipeProblems` has run in `Application.RunAsync`, so any check that looks inside one has to come after it.
- In a step with `repeat_until`:
  - `model` is the same every go without a `repeat_model`, so a condition needs `this_model`.
  - Its saves are done every go, not only at the end.
  - `ActionExecuteCount` and `IsRetryLeft` start again for each go.
  - After the last go, `model` is what that go was given, including in `new_variables` and the fail hole. The pictures show what the first go was given.
- `peer_index` is 0 in the steps after the one that fans out, so a filename with only that in it clashes. `fan_out_no` carries on, but needs quotes around it in JSON, as `2-1` isn't a number.
- The first step's `model` is null without `--stdin-model`, and a `load` leaves the model as it was. Fanning out with no model fails the step, but an empty list skips the rest without an error.
- The next step's `model` has only an http step's reply. To keep earlier data, set `new_variables`, as `test2.yaml` does.
- `response` is only in an `http` step, in the same places as `this_model`.
- `this_model` is only in `new_variables`, `repeat_until`, `repeat_model`, `display_image` and the saves inside other steps. Anywhere else `{{this_model}}` is blank without an error, but `{{this_model.x}}` fails the step.
- A `new_variables` value or a `repeat_model` only keeps its type if it is one `{{expression}}`. Anything else is text, even `value: 5`.
- `working_directory` is for data, so saves, loads and screenshots. `command_directory` is for what `run` and `python` steps run. Neither changes the other. A side recipe uses the main one's for any that it leaves out, so its `load`s look there too.
- In `GraphPage.html`, each redraw puts the graph back to how Graphviz has it, so `drawn` adds the page's own classes and attributes again. On the live page, `renderer.attributer` also adds `failed` and `chosen`, so that they show during animations, and a new class may need to be in both. A redraw and a zoom stop each other, so they take turns, using `movement` and `isRedrawing`.
- Reading `LogSequence.Record` while steps are running needs `Read`, which holds them up, so keep it quick.
- With `{{run_id}}` in `working_directory` the folder starts empty, so load input files with `{{start_directory}}/file`. A recipe that sets its own `run_id` uses the same folder every run, so it can have files from the last one.
- .NET properties are snake_case in templates, so `FailMessage` is `{{step.fail_message}}`. `ScribanUtil` renames them, and makes the C# name an error. Names in data, such as an API's `{{model.Id}}`, are never changed. Renaming a step's public properties breaks recipes.
- A `python` step gets the same names, when `model` has a `step` in the fail hole. Those come from the `SnakeCaseNamingStrategy` on `SequenceItemAbstract` and `CommandLineOptions`, not from `ScribanUtil`.
- A step takes its `unique_no` the first time `MakeScribanModel` is called, and keeps it. Every fan out takes one too, for its `fan_out_model`, so the numbers have gaps. Nothing should rely on them being a sequence of consecutive integers.
- When putting text into JSON in a template, use `object.to_json` to add the quotes and escaping. `string.literal` is nearly the same, but a null gives nothing at all, and rare control characters give escapes that JSON doesn't have, such as `\v` and `\x01`. Either makes the JSON invalid, so the result is text, without an error.
- Dates in JSON are kept as text, as Newtonsoft's own way changes their time zone, and Scriban would then write them without a time. `DataContext` in `ScribanUtil` lets Scriban's date functions take that text, but `<` and `>` compare it as text, so those need `date.parse`.
- Newtonsoft reads `010` as octal, so 8. `GetResponseItems` keeps a result that is only that as text, but can't tell inside an object or list.
- A header's value is sent without .NET's own checks, as APIs can want what it refuses, so `SequenceItemHttp` has to stop new lines itself.
- Scriban's `string.split` drops empty parts.
- Always run templates through `ScribanUtil`. By default Scriban stops loops at 1000 items, and cuts text short at about a million characters without an error. `MakeContext` turns those two limits off, so a template that loops forever will hang. Scriban's limit on nesting is still on, but only for what Scriban writes itself, as objects and lists are written as JSON.
- JSON nested more than 64 levels deep is treated as text, without an error. That is Newtonsoft.Json's protection against a crash, so leave it on.
- In the fail hole's first step, `model` is everything the failed step's templates could see. So it is `{{model.step.fail_message}}`, as in `test1.yml`.

## Proposals

In the order to do them. Breaking changes are fine, as the only recipes that use PlainSequencer so far are in this project.

1. Create Markdown or HTML documentation of the steps, with examples
   - Observation: Markdown is probably best, as one `docs/steps.md` with a section for each kind of step. GitHub shows it as it is, changes to it are easy to review, and it can be read in an editor next to a recipe. HTML would look nicer and could have a search or runnable examples, but GitHub only shows its source, so it would need hosting. It could be made from the Markdown later.
   - Observation: each section could have what the step is for, a small example, a table of its settings, what its result is, and what makes it fail. The README has some of this already, so move the detail out of there and link to it, rather than have it twice.
   - Observation: the main risk is it going out of date. A test could load every example with the strict loader, and check that every setting in `SequenceRecipe.cs` is mentioned. The comments there explain many of the settings, so start from those, but not most of the `http` ones, which need working out from `SequenceItemHttp.cs`.
   - Observation: some settings work on every kind of step, such as the retries, fan-out, breadcrumbs and `display_` ones. Explain those once, in a section of their own. The README's "Choosing what the pictures show" is already like that.
   - Observation: start with `http`. It's the main kind of step, but the README has nothing that lists all of its settings together. Its examples of a `header` and a `query` are in the sections on other recipes, skipping and methods.
   - Observation: cover the settings at the top of a recipe and in the `fail_hole` too, not only the steps. The README doesn't mention `client_timeout_seconds`, `is_silent_on_stderr` or `take_only_n` at all, and only mentions `is_output_after_failure` for `recipe` and `fork` steps.
   - Observation: most of the README's YAML examples, over 60 so far, are either whole recipes or steps that only need putting in a `sequence`. Some are only part of a step or recipe, 1 is wrong on purpose, and some use another recipe's file, so the test needs a way to mark those.
   - Observation: loading an example doesn't check its templates, so it should go through `RecipeChecker` too, which finds the broken ones. `RecipeHints` finds `{{modle.x}}`, but not `{{model.nmae}}`, so the test should also run the examples that need nothing from outside, such as an API.
   - Observation: the test should look for each setting in the section it belongs to, as words such as `name` and `check` are everywhere.
   - Observation: GitHub skips the tests for pushes that only change `.md` files, so `tests.yml` needs an exception for the files that the test reads.
   - Observation: moving the Python and browser sections out of the README takes out about 320 of its lines, which is nearly a fifth of it. Leave a short example and a link for each.
2. Add to the `--live` page
   - Thought: the live page could have a 'save as'
   - Observation: a 'save as' could give the same file as `--graph-file run.html`, if the page puts together what it has been sent. The program has gone by the end of a run, which is when someone would want it.
   - Observation: a graph of hundreds of items is too wide to read as a whole, so a button to follow the running steps could help.
   - Observation: other ideas are showing the steps that haven't run yet in grey, a live railway line, and buttons to pause or stop. `ShapeMaker.cs` can already make the steps that haven't run. Those buttons would change the run, so they need the same checks as an answer to an `ask`.
   - Observation: a server that stays running and starts recipes from the page is a different and much bigger idea, as recipes can run any command.
3. Add a REALLY DEEP list to "What templates can use" in the README, with everything inside each variable, as deep as is useful
   - Without repeating what is clear elsewhere. For example, `settings` is only the step's settings, so it doesn't need expanding, but every member of `step` does.
   - Observation: `prev_step` has the same members as `step`, about 24 of them, so one list covers both.
   - Observation: some kinds of step add members of their own, such as `working_uri`, `working_method` and `working_body` for `http`.
   - Observation: `.parent` and `.children` are steps too, with the same list, so say that once rather than go deeper. `response.request_message` is .NET's own, so show the useful parts and link to Microsoft's documentation for the rest.
   - Observation: `{{step | object.keys | array.join ", "}}` lists them from a real run. Leave out any that are public but no use in a template, such as `http_client_provider`.
   - Observation: put it in another `<details>`, so that the section stays short. A test could check that no member is missing, but GitHub skips the tests for pushes that only change `.md` files, so look at that with it.
4. Let `recipe` and `fork` steps have their steps written inside them, instead of a `file`
   - Observation: it would join up a fan-out without needing a second file. `SideRecipe` would have a `sequence`, which `SideRecipes.cs` uses in place of loading one. Wait until a real recipe has a second file that is annoyingly small.
5. Add `is_utf8_console_off` to `run` steps, if a program ever needs it
   - Observation: it would start the program without `Utf8Console.cs`, for one that goes wrong in a UTF-8 console on Windows. Those are rare, and we don't know of one that anyone uses here, so wait until there is one to test with.
   - Observation: its output would still be read as UTF-8, so letters that aren't plain English would be garbled. If that matters, a setting for the encoding to read might be needed instead.
   - Observation: it's worded as 'off' because a missing true or false setting means false, as with `is_display_off`.

## Conventions

- A recipe is the YAML or JSON file of steps that PlainSequencer runs. 'Script' is only for other things, such as the Python and shell scripts that a step can run, or the JavaScript in a page. Scriban's own classes, such as `ScriptObject`, have it in their names too.
- Stdout has progress, the diagram, then the result. Stderr only has errors. `--quiet` and `--progress-file` must leave only the result on stdout, ready for piping. Progress is only breadcrumbs unless `--verbose` is set, so use `VerboseLine` for details, not `ProgressLine`. Write through `IConsoleOutputter`, not `Console`.
- Text going to or from commands, files and redirected output is UTF-8, without a byte order mark. Dotnet's defaults for these use the console's old code page on Windows, so set the encoding. Tests that start a program need to set it too.
- Recipe settings are `snake_case`, and a missing one should mean the default. A blank true/false setting is a loading error, so make those `bool`, not `bool?`. Any other blank setting should mean the default.
- Everything in the web page must go through `Hide`, then `Encode`. An SVG goes through `Hide` before it's made into base64, as it couldn't be found after that. Hide before cutting text short, or part of a secret can be left.
- Text in the DOT notation must go through `Hide`, then be shortened, then `Quote`, for the same reason.
- The sequence diagram, progress and errors don't go through `Hide`, so they can show secrets. The README warns about that.
- A `browser` step must never show what it typed, or a session's cookies. Playwright's own errors can have what was typed, so `FillAsync` leaves those lines out.
- Never commit API keys, including in `launchSettings.json`. Pass them with `--args` and use `{{args.name}}` in the recipe.
- Update `README.md` when options or recipe settings change.
- If something can go wrong in a recipe without an error, add it to "What goes wrong quietly" in `README.md`, or make it an error.
