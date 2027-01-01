# PlainSequencer

A boutique sequencer for testers, more a piece of art than a practical tool. It runs a YAML or JSON script of steps (http, command line, load, check, transform, save), then explains the run as sequence diagram notation. Keep its character: fix and extend it, but don't redesign or restyle it unless asked.

`README.md` describes it for users. `PlainSequencer/test1.yml` and `test2.yaml` are the best example scripts.

## Build and test

The projects target .NET 10, so they need its SDK or a newer one.

```
dotnet build PlainSequencer.sln
dotnet test TestsOpen
dotnet test TestsClosed
dotnet run --project PlainSequencer -- --yaml PlainSequencer/test1.yml
```

- `HttpSequencer_BugHunt.cs` runs whole scripts. Put new regression tests there, one per bug.
- `HttpSequencer_ScriptSettings.cs` covers `new_variables`, `this_model`, `retry_type`, `working_directory`, `command_directory`, what fails a command, and unknown or clashing settings with small YAML scripts, and is a good pattern to copy.
- `HttpSequencer_HtmlFile.cs` covers the web page, `HttpSequencer_GraphFile.cs` covers the graph, its images and its interactive page, and `HttpSequencer_StdInModel.cs` covers `--stdin-model`.
- `HttpSequencer_Pictures.cs` covers `display_icon`, `display_title`, `display_model_title` and `is_display_off`, in all of the pictures of a run.
- `HttpSequencer_RunText.cs` covers the encoding of text to and from `run` steps.
- `HttpSequencer_Python.cs` covers the `python` step, and needs Python installed.
- `HttpSequencer_Browser.cs` covers the `browser` step, against a small shop that it serves itself. It needs Edge on Windows, or Chrome on Linux.
- `HttpSequencer_FanOut.cs` covers `is_fan_out`, `fan_out_model`, `fan_out_max_at_once`, and having nothing to fan out.
- `HttpSequencer_SavedFiles.cs` covers `fan_out_no`, `is_append`, and items that save to the same file.
- `HttpSequencer_SharedParts.cs` covers what steps share during a run, such as the log and `unique_no`.
- `HttpSequencer_Breadcrumbs.cs` covers the progress output, and `HttpSequencer_ExpandableDiagram.cs` covers the diagram's groups and titles.
- `HttpSequencer_FreeApis.cs` runs `test1.yml` and `test2.yaml` against canned replies. Its live tests are skipped unless `PLAINSEQUENCER_LIVE_TESTS=1`, and can fail because an API is down. If either script changes, change the canned replies, and the lists of steps and icons there too. A step with `is_display_off` isn't in the list. Real replies are random, so only check their shape in the live tests. For example, asking for a collie can give a border collie.
- `HttpSequencer_UnfinishedRun.cs` covers how a run is drawn before it ends, and `HttpSequencer_LivePage.cs` covers `--live`, with `HttpSequencer_BrowserLivePage.cs` for its page in a real browser. Give tests their own `LivePage`, as the usual one opens the real browser.
- New tests should run scripts with `ScriptRunner.Run`, and shouldn't check the most time something takes. Blocking directly on `RunAsync` lets tests that run together stall each other.
- To test that items run at the same time, have them wait for each other, as `MeetingApi` does in `HttpSequencer_FanOut.cs`.
- Don't check the wording of an operating system's error, because Windows and Linux differ. To test a failure, fail a `check` step, whose message is our own.
- `ScriptRunner.Run` skips `Program.cs`. To test options, exit codes or stdin, start the real program, as `RunProgram` does in `HttpSequencer_BugHunt.cs`.
- `TestsClosed` checks every request that is sent, with `ExpectedRequests`, which stands in for an API without a server. `CannedApis` is simpler, for when only the replies matter.

### On Linux

Command steps start programs differently on Windows and Linux, and their tests have a command for each. GitHub runs every test on Linux after each push, from `.github/workflows/tests.yml`, so check that it passed before merging. Nothing does that for Windows, so ask for a run there if you're on Linux. A push that only changes `.md` files is skipped.

### Running them together

All of the tests can be run in one go. Those with time limits that a busy computer could go over are in the `OneAtATime` collection, which xUnit runs by themselves after the rest. They are the classes whose names start with `HttpSequencer_Browser`, so a `--filter` can pick them out or leave them out.

- A test's own server must run in a `Task.Run`. Otherwise it's stuck on xUnit's few threads, and can't answer while other tests are blocking them all. That used to make every `browser` step test time out when run with the rest.
- Get ports from `FreePort`. Asking for any free port can give one that something else has taken before it's used.
- If one of them times out, find out what is stuck before giving it longer.

## How it works

- `Program.cs` wires everything up with Autofac. `Application.cs` loads the script, runs it, prints the result and handles the fail hole.
- `Script/SequenceScript.cs` is the script format: every setting a script can use is here, and so is the list of what templates can use. Explain new ones in the comments there.
- `SequenceItemActions/` has a class for each kind of step, all based on `SequenceItemAbstract`. Each step runs the next one itself, so a run is a tree of steps, not a loop.
- `SequenceItemAbstract` does the retries, failing, new variables and progress. A step's class only has `AttemptAsync`, and `Prepare` for anything that every retry shares. Throw to fail an attempt. To fail the last one but still save, as `http` and `check` do, check `IsRetryLeft` then call `Fail`. Throw a `NoRetryException` if another attempt can't help, as `SavedFiles.cs` does.
- `SequenceItemActions Support/CompositeSequenceItemAction.cs` does the fan-out for `is_fan_out`. `FindFanOutModels` in `SequenceItemAbstract` chooses the list. It isn't a step, so it isn't in the tree. Everything after the fan-out runs once per item, and never joins up again.
- `Logging/LogSequence.cs` records the run in a `RunRecord`, which is only facts. Its `Steps` are as if they ran one at a time, whatever order they started in, and a fail hole's first step has the failed step as its `CausedBy`. A step's `Number` is the order it started in, which never changes, while its place in `Steps` can until the run ends. `SequenceDiagramWriter.cs`, `HtmlWriter.cs`, `DotWriter.cs` and `GraphPageWriter.cs` each draw it, so put how something looks in those, and add another writer for another kind of output. The page's styles are in `HtmlPage.html`. The diagram of a failure is wrapped by the default `stderr_template` in `SequenceScript.cs`, so change both if you change the groups.
- `Stuff/SavedFiles.cs` writes every file that a step saves, including screenshots, and remembers which step wrote which piece. That is how it stops items replacing each other's files, and keeps `is_append` in order. A step's `Place`, from `PlaceInRun.cs`, is where it is in the tree, and gives its `fan_out_no`. It's from the lists, so it's never affected by the order that steps ran in.
- `Graphs/GraphDrawer.cs` writes the `--graph-file` files, from `DotWriter`'s notation. For images it uses `InstalledGraphviz.cs`, or else `BrowserGraphviz.cs`, which runs `Graphs/wasm-graphviz` in Edge or Chrome without Playwright. Always give that browser a new profile, as reusing one sometimes makes it hang.
- `Logging/GraphPageWriter.cs` and `GraphPage.html` make the `--graph-file run.html` page. The page draws `DotWriter`'s notation itself, with the scripts in `Graphs/d3-graphviz`, so writing it needs no Graphviz or browser. It finds a step's details by its id in the notation. `HtmlDetailsWriter.cs` writes those details for both web pages. Only put data in the page as encoded HTML, never inside a script.
- `Live/LivePage.cs` serves the `--live` page with .NET's `HttpListener`, and `LiveAddress.cs` reads the option. It's the same `GraphPage.html`, which starts empty and is sent updates as server-sent events. An update has the whole notation, and the details of each step that has changed since the last one, going by its `Version`. Anything new that changes the `RunRecord` must go through `Change` or `Changed` in `LogSequence`, or the page won't be told.
- `SequenceItemActions/Breadcrumb.cs` makes the line shown when each step starts, succeeds or fails. A mistake in a breadcrumb template falls back to a default, and never fails the step.
- `Breadcrumb.cs` also fills in a step's `display_title` and `display_model_title`, before `StartItem`, so that they are in its `StepRecord` from the start. They are kept as they were written, because tidying their spaces before `Hide` could stop a secret from being found. The writers shorten them after hiding.
- In the sequence diagram, a `display_icon` needs a `participant "🌍 name" as name` line. SequenceDiagram.org puts participants in the order it reads them, so if any step has an icon, all of them get a line.
- `Logging/DrawnSteps.cs` decides which steps are in the pictures, and where their arrows come from, for `is_display_off`. Anything that draws a run must use it, instead of a step's own `Parent` and `CausedBy`. Counts and ids are still from all of the steps, so an id in the notation matches its details.
- `MakeScribanModel` in `SequenceItemAbstract` is what templates can see. `model` is the previous step's result. `WithThisModel` adds `this_model`, for the templates used once the step has its own result.
- `SequenceItemActions/PythonWrapper.py` is what a `python` step really runs. It gets the code and data as JSON through stdin, and replies through stdout. `ProcessRunner.cs` starts the program for both `run` and `python`.
- On Windows, `Utf8Console.cs` makes a `run` step's console UTF-8. A console's encoding can only be changed from inside it, so `ProcessRunner` starts another PlainSequencer as a helper in a hidden console, which changes it then starts the real program. `Program.Main` checks for the helper before anything else, so that it starts quickly. It isn't done with `cmd` and `chcp`, because `cmd` changes characters such as `%`, `&` and `^` in the arguments.
- `PlainSequencer.JitBrowserStep` is the half of the `browser` step that uses Playwright, and is optional because of its size. It builds into PlainSequencer's `jit_browser_step` folder, and `Browser/JitBrowserStep.cs` loads it from there the first time it's needed. `Browser/IBrowser.cs` is all that the two share, so only use types there that are in .NET itself. PlainSequencer must never reference that project or Playwright.

Steps can run at the same time, with `fan_out_max_at_once`, so anything they share, such as `LogSequence`, `Application`, `JitBrowserStep` and `IConsoleOutputter`, must be safe for that. A step's `Children` is a list that never changes, which `AddChildren` replaces, because another item's templates can be reading it.

To add a kind of step: add its settings to `SequenceItem` as an `IStepSettings`, or `IStepSettingsWithSaves` if it can save its result, write its class, then add both to the list in `StepType.cs`. Everything else, such as its breadcrumb and the check for steps with more than one kind, comes from that list. A test checks that nothing is missing from it.

## Like this on purpose

- The fail hole is passed along from step to step. Steps inside it need a different one, so that their own fails don't go back into it.
- A `browser` step opens a new page each time, and only shares the browser. A shared page clashes with fan-outs, as each item runs all its later steps before the next item starts, and a failed page gets in the way of a retry.
- `browser_channel` and `browser_executable_path` are named after Playwright's `channel` and `executablePath`, so that people who know it recognise them. They are only for `browser` steps, as drawing graphs finds its own browser.
- A `save_session` belongs to the step that saved it, and `session` looks back through `CameFrom` for the nearest with that name. So items can use the same name, but never each other's, however they are timed. That's why it isn't an error, as a filename clash is.
- Settings that only change how a step is drawn share the `display_` prefix, to group them together, or `is_display_` for a true or false one. Breadcrumbs don't have it, as they are for the progress.
- `display_model_title` belongs to the step that receives the data, because after a fan-out the step before only has the whole list. `display_title` isn't used for a diagram's participants, as 100 items would then be 100 lifelines.
- Pictures can't be customised with colours, as red and amber already mean failed and running, or with Font Awesome, as only SequenceDiagram.org has it built in. Nor are there templates for a whole output, which would tie scripts to how the writers work inside. Leaving out a whole kind of step at once could be added, if setting `is_display_off` on each one gets tedious.
- There are no default icons, and an emoji never changes which program draws a graph. Some older ones, such as 🌦 and 🏛, are boxes in a `.png` from an installed Graphviz on Windows, even with U+FE0F after them. The README suggests ones that work.
- `is_fan_out` is the only switch for a fan-out, so that a script reads clearly. `fan_out_model` and `fan_out_max_at_once` are its details, and forgetting the switch beside them is a mistake that `ScriptChecker.cs` finds. With `is_fan_out: false` they're ignored.
- Items run one at a time unless `fan_out_max_at_once` is set, because many requests at once can overload an API or be refused by it. Each fan-out has its own limit, so 5 inside 5 can be 25 at once.
- `fan_out_no` is text even when it's only `3`, so that a template doesn't break when a second fan-out is added. It isn't called an id, because it's the item's place in the list, and changes if the list does.
- Items that save to the same file fail, unless `is_append` is set. They used to replace each other's without an error. A step can still replace what earlier steps of its own item saved.
- `is_append` starts the file again each run, keeps to the lists' order, and allows binary files, as MP3s can be joined. It adds nothing between the pieces.
- A step can't be started in the background while the rest carries on. Something later would have to wait for it, and nothing in a run joins up again. The commented-out `Fork` in `SequenceScript.cs` was an earlier idea like this.
- The `--live` page can only be looked at, and only from this computer. It checks the request's `Host`, as a website can point its own name at localhost, and a port gets a random code in its address. Trouble with the page never changes how a run goes.
- A `--live` step is sent with all of its details, rather than when it's clicked, because the program has gone by the end of the run.
- While a run is going on, its graph doesn't say how long a step has taken so far. Otherwise it would change all the time, and be redrawn.
- The `--live` page turns off `tweenPaths` in d3-graphviz, which took 5 seconds for each redraw of 100 items.
- The browser part is only ever loaded from its own folder. A script can't choose what is loaded, because it has code to run.
- A `python` step runs the installed Python as a separate program, so that any package works, and a crash can't take PlainSequencer down.
- The code in a `python` step isn't a Scriban template, because Python's own braces would clash. It gets its values as data instead.

## Easy to trip over

- With `fan_out_max_at_once`, the following things change from run to run: the order of the progress and fails, which item has which `unique_no`, a step's `Number`, and so the step ids in the `--live` page. Everything else stays in the list's order, including the ids in the finished files. For a name that's the same every run, use `fan_out_no`.
- An `--args` value that wasn't given is blank in the real program, even without any `--args`. But in tests that make their own `CommandLineOptions`, `Args` is null unless it's set, so `{{args.name}}` fails the step there.
- A `run` step's `args` is one line of text, which is split at the spaces after its template is filled in. So `script.py {{args.city}}` gives `New York` as two arguments, without an error. Put quotes around anything that could have a space in it, as in `script.py "{{args.city}}"`. This is the same for any program, not only Python.
- Those quotes have to reach the program. In `args: "script.py {{args.city}}"` they are YAML's own, and do nothing. If the whole value needs quotes, use `args: 'script.py "{{args.city}}"'`. A `"` inside the value still splits it, unless it's escaped with `string.replace '"' '\\"'`.
- Items that save to the same file clash, even one at a time. The first to save wins and the others fail, unless they use `is_append`. With `fan_out_max_at_once`, which one is first can change.
- `peer_index` is 0 in the steps after the one that fans out, so a filename with only that in it clashes. `fan_out_no` carries on.
- `{{fan_out_no}}` needs quotes around it in JSON. Without them `3` works, but `2-1` isn't JSON, so the result is text.
- The first step's `model` is null without `--stdin-model`, and a `load` leaves the model as it was. Fanning out with no model fails the step, but an empty list skips the rest without an error.
- An http step's reply is its `this_model`, like any other step's result, so the next step's `model` has only the reply. To keep earlier data, set `new_variables`, as `test2.yaml` does. `test1.yml` does it the older way, with transforms that read `prev_sequence_item_run.Model`.
- `this_model` is only in `new_variables` and the saves inside other steps. Anywhere else there is no result yet, so `{{this_model}}` is blank without an error, but `{{this_model.x}}` fails the step.
- A `new_variables` value only keeps its type if it is one `{{expression}}`, ignoring any spaces around it. Anything else is text, even `value: 5`. There's no setting for a type, because an expression can already give any of them, as the README shows.
- The script's `working_directory` is for data, so saves, loads and screenshots. `command_directory` is for what `run` and `python` steps run, and is the folder PlainSequencer was started in if left out. Neither changes the other.
- In `GraphPage.html`, each redraw puts the graph back to how Graphviz has it, so `drawn` adds the page's own classes and attributes again. On the live page, `renderer.attributer` also adds `failed` and `chosen`, so that they show during animations, and a new class may need to be in both. A redraw and a zoom stop each other, so they take turns, using `movement` and `isRedrawing`.
- Reading `LogSequence.Record` while steps are running needs `Read`, which holds them up, so keep it quick.
- With `{{run_id}}` in `working_directory` the folder starts empty, so load input files with `{{start_directory}}/file`. If the script sets its own `run_id`, every run uses the same folder, so it can have files from the last one.
- In a `browser` step's actions, `read` has what its earlier actions read. The `save` and `saves` inside the step have it too, but nothing after that does. The same things are in `this_model`, or the next step's `model`.
- .NET properties keep their C# names in templates, so it is `.Model`, not `.model`. Renaming a step's public properties breaks scripts.
- A step takes its `unique_no` the first time `MakeScribanModel` is called, and keeps it. Every fan out takes one too, for its `fan_out_model`, so the numbers have gaps. Nothing should rely on them being in a row.
- When putting text into JSON in a template, use `string.literal` to add the quotes and escaping. A null gives nothing at all, and rare control characters give escapes that JSON doesn't have, such as `\v` and `\x01`. Either makes the JSON invalid, so the result is text, without an error.
- Scriban's `string.split` drops empty parts.
- Always run templates through `ScribanUtil`. By default Scriban stops loops at 1000 items, and cuts text short at about a million characters without an error. `MakeContext` turns those two limits off, so a template that loops forever will hang. Scriban's limit on nesting is still on, so writing out data that is nested about 20 levels deep, such as with `{{model}}`, fails the step.
- JSON nested more than 64 levels deep is treated as text, without an error. That is Newtonsoft.Json's protection against a crash, so leave it on.
- In the fail hole's first step, `model` is everything the failed step's templates could see. So it is `{{model.sequence_item_run.FailMessage}}`, as in `test1.yml`.

## Proposals

In the order to do them. Breaking changes are fine, as the only scripts that use PlainSequencer so far are in this project.

1. Give what templates can use shorter names
   - Replace `sequence_item_run`, `sequence_item_result` and `sequence_item_node` with one name, `step`, and `prev_sequence_item_run` and `prev_sequence_item_result` with `prev_step`. So it would be `{{step.FailMessage}}` and `{{prev_step.Model}}`.
   - Observation: those three names are already the same object, and so are the two `prev_` ones, for the step before.
   - Also rename `sequence_item` to `settings`, and `prev_sequence_item` to `prev_settings`. So `settings` is what was written, such as `{{settings.http.url}}`, and `step` is what happened.
   - Also make it an error for a variable to have the same name as a built-in one. Now it replaces the built-in one in every later step, without an error, and short names such as `settings` and `step` are much more likely to clash. A variable called `step` would also break the default `stderr_template`, just when something has failed.
   - Observation: `ScriptChecker.cs` can find most of those before anything runs, from the keys of `new_variables` and the `variable_name` of loads. A key that is a template can only be checked when its step runs. `this_model`, `response`, `read` and `breadcrumb` are built-in names too, though only some templates have them.
   - Observation: `settings` can't just be `step.SequenceItem`, because in breadcrumbs and titles it has its templates filled in.
   - Observation: the old names are in the default `stderr_template`, the example scripts, the tests, the README and the comments in `SequenceScript.cs`. A mistake in a breadcrumb or title gives no error, so search for the old names rather than wait for something to fail.
   - Observation: do this and the next one before the documentation, or parts of it would need rewriting.
2. Rename 'script' to 'recipe', because it's fun
   - Observation: it suits the project, and the rest still fits, as a recipe has steps. It also sets a recipe apart from the Python and shell scripts that its steps can run.
   - Observation: no setting or option has 'script' in its name yet, so recipes and commands wouldn't change. It's the words in the README, `--help`, comments and errors, and C# names such as `SequenceScript` and `ScriptChecker`. `--check-script`, from below, would be `--check-recipe`.
   - Observation: say once, early in the README, that a recipe is a YAML or JSON file of steps, as people will look for the word 'script'.
   - Observation: it would touch nearly every file, so do it by itself, and perhaps with the new name for PlainSequencer, as both change the same places.
   - Related side note: could rename PlainSequencer because it's no long plain. GraphSequencer seems more reasonable lol
3. Fix two things in `http` steps
   - Observation: a `body` on a `get` is dropped without an error, as `SequenceItemHttp.cs` only sends one with other methods. It could be a mistake that `ScriptChecker.cs` finds, or be sent, as some APIs want it. Otherwise it belongs in "What goes wrong quietly" in the README.
   - Observation: leaving out `method` fails the step with "Value cannot be null. (Parameter 'method')". It could default to `get`, as a missing setting should mean the default.
   - Observation: do this before the documentation, so that it doesn't have to explain them.
4. Create Markdown or HTML documentation of the steps, with examples
   - Observation: Markdown is probably best, as one `docs/steps.md` with a section for each kind of step. GitHub shows it as it is, changes to it are easy to review, and it can be read in an editor next to a script. HTML would look nicer and could have a search or runnable examples, but GitHub only shows its source, so it would need hosting. It could be made from the Markdown later.
   - Observation: each section could have what the step is for, a small example, a table of its settings, what its result is, and what makes it fail. The README has some of this already, so move the detail out of there and link to it, rather than have it twice.
   - Observation: the main risk is it going out of date. A test could load every example with the strict loader, and check that every setting in `SequenceScript.cs` is mentioned. The comments there explain many of the settings, so start from those, but not most of the `http` ones, which need working out from `SequenceItemHttp.cs`.
   - Observation: some settings work on every kind of step, such as the retries, fan-out, breadcrumbs and `display_` ones. Explain those once, in a section of their own. The README's "Choosing what the pictures show" is already like that.
   - Observation: start with `http`. It's the main kind of step, but the README has no example that sends a `body`, `header` or `query`.
   - Observation: cover the settings at the top of a script and in the `fail_hole` too, not only the steps. The README doesn't mention `client_timeout_seconds`, `is_output_after_failure`, `is_silent_on_stderr`, `take_only_n` or `body` at all.
   - Observation: of the README's 42 YAML examples, 37 load once any steps by themselves are put in a `sequence`. Another 4 are only part of a step, and 1 is wrong on purpose, so the test needs a way to mark those.
   - Observation: loading an example doesn't check its templates, so `{{modle.x}}` and an unclosed `{{model.x` both pass. The test should also run the examples that need nothing from outside, such as an API.
   - Observation: the test should look for each setting in the section it belongs to, as words such as `name` and `check` are everywhere.
   - Observation: GitHub skips the tests for pushes that only change `.md` files, so `tests.yml` needs an exception for the files that the test reads.
   - Observation: moving the Python and browser sections out of the README takes about 320 of its 1,205 lines. Leave a short example and a link for each.
5. Add to the `--live` page
   - Thought: the live page could have a 'save as'
   - Observation: a 'save as' could give the same file as `--graph-file run.html`, if the page puts together what it has been sent. The program has gone by the end of a run, which is when someone would want it.
   - Observation: a graph of hundreds of items is too wide to read as a whole, so a button to follow the running steps could help.
   - Observation: other ideas are showing the steps that haven't run yet in grey, a live railway line, and buttons to pause or stop. Those buttons would mean that the page is no longer only for looking, so think about who else could press them.
   - Observation: a server that stays running and starts scripts from the page is a different and much bigger idea, as scripts can run any command.
6. Find broken templates before a script runs
   - Observation: a template is only parsed when its step runs, so a missing `}}` or `end` in the last step is found after the rest have run. In the fail hole, it's only found once something else has failed.
   - Observation: Scriban's `Template.Parse` finds these without running anything, so `ScriptChecker.cs` could list them with its other mistakes, in every run.
   - Observation: it needs to know which settings are templates. The code in a `python` step isn't one. A mistake in a breadcrumb template never fails the step, so that can't become an error here. It could be a hint in the next proposal.
   - Observation: a test could check that no template setting is missed, as one does for the kinds of step.
7. Add `--check-script`, which checks a script without running it, and gives hints too
   - Observation: do the one above first, as every run already finds the other mistakes before its first step. This adds not running the script, and the hints.
   - Observation: hints are for things that work but might not be meant. Examples are `is_fan_out: false` beside `fan_out_model` or `fan_out_max_at_once`, and `{{this_model}}` where it's always blank. Two or three good ones are needed to make this worthwhile.
   - Observation: "What goes wrong quietly" in the README is a list of more, so see which of those can be found without running the script.
   - Observation: only show hints with this option. Normal runs have no warnings, because stderr is only for errors, and stdout is for the progress and result.
   - Observation: only mistakes should change the exit code, so that a hint never fails a build.
   - Observation: it can't find a typo such as `{{model.nmae}}`, as the model depends on real replies. So it should say that it found no mistakes, not that the script works.
   - Observation: it isn't called `--check`, because `check` is a kind of step.
8. Add `is_utf8_console_off` to `run` steps, if a program ever needs it
   - Observation: it would start the program without `Utf8Console.cs`, for one that goes wrong in a UTF-8 console on Windows. Those are rare, and we don't know of one that anyone uses here, so wait until there is one to test with.
   - Observation: its output would still be read as UTF-8, so letters that aren't plain English would be garbled. If that matters, a setting for the encoding to read might be needed instead.
   - Observation: it's worded as 'off' because a missing true or false setting means false, as with `is_display_off`.
9. Add a REALLY DEEP list to "What templates can use" in the README, with everything inside each variable, as deep as is useful
   - Without repeating what is clear elsewhere. For example, `settings` is only the step's settings, so it doesn't need expanding, but every member of `step` does.
   - Observation: this uses the names from the first proposal. `prev_step` has the same members as `step`, about 24 of them, so one list covers both.
   - Observation: some kinds of step add members of their own, such as `WorkingUri`, `WorkingMethod` and `WorkingBody` for `http`.
   - Observation: `.Parent` and `.Children` are steps too, with the same list, so say that once rather than go deeper. `response.Headers` and `response.RequestMessage` are .NET's own, so show the useful parts and link to Microsoft's documentation for the rest.
   - Observation: `{{step | object.keys | array.join ", "}}` lists them from a real run. Leave out any that are public but no use in a template, such as `HttpClientProvider`.
   - Observation: put it in another `<details>`, so that the section stays short. A test could check that no member is missing, but GitHub skips the tests for pushes that only change `.md` files, so look at that with it.


## Conventions

- Stdout has progress, the diagram, then the result. Stderr only has errors. `--quiet` and `--progress-file` must leave only the result on stdout, ready for piping. Progress is only breadcrumbs unless `--verbose` is set, so use `VerboseLine` for details, not `ProgressLine`. Write through `IConsoleOutputter`, not `Console`.
- Text going to or from commands, files and redirected output is UTF-8, without a byte order mark. Dotnet's defaults for these use the console's old code page on Windows, so set the encoding. Tests that start a program need to set it too.
- Script settings are `snake_case`, and a missing one should mean the default. A blank true/false setting is a loading error, so make those `bool`, not `bool?`. Any other blank setting should mean the default.
- Everything in the web page must go through `Hide`, then `Encode`. Hide before cutting text short, or part of a secret can be left.
- Text in the DOT notation must go through `Hide`, then be shortened, then `Quote`, for the same reason.
- The sequence diagram, progress and errors don't go through `Hide`, so they can show secrets. The README warns about that.
- A `browser` step must never show what it typed, or a session's cookies. Playwright's own errors can have what was typed, so `FillAsync` leaves those lines out.
- Never commit API keys, including in `launchSettings.json`. Pass them with `--args` and use `{{args.name}}` in the script.
- Update `README.md` when options or script settings change.
- If something can go wrong in a script without an error, add it to "What goes wrong quietly" in `README.md`, or make it an error.
