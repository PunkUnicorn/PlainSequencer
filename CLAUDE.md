# PlainSequencer

A boutique sequencer for testers, more a piece of art than a practical tool. It runs a YAML or JSON script of steps (http, command line, load, check, transform, save), then explains the run as sequence diagram notation. Keep its character: fix and extend it, but don't redesign or restyle it unless asked.

`README.md` describes it for users. `PlainSequencer/test1.yml` and `test2.yaml` are the best example scripts.

## Build and test

The projects target .NET 5, which is out of support. With a newer SDK, set `DOTNET_ROLL_FORWARD=LatestMajor` to run them.

```
dotnet build PlainSequencer.sln
dotnet test PactTests_OpenTests
dotnet test PactTests_ClosedTests
dotnet run --project PlainSequencer -- --yaml PlainSequencer/test1.yml
```

- `HttpSequencer_BugHunt.cs` runs whole scripts and needs no Pact server. Put new regression tests there, one per bug.
- `HttpSequencer_ScriptSettings.cs` covers `new_variables`, `retry_type`, `working_directory` and unknown settings with small YAML scripts, and is a good pattern to copy.
- `HttpSequencer_Breadcrumbs.cs` covers the progress output, and `HttpSequencer_ExpandableDiagram.cs` covers the diagram's groups and titles.
- `HttpSequencer_FreeApis.cs` runs `test1.yml` and `test2.yaml` against canned replies. Its live tests are skipped unless `PLAINSEQUENCER_LIVE_TESTS=1`, and can fail because an API is down. If either script changes, change the canned replies and the list of steps there too.
- New tests should run scripts with `ScriptRunner.Run`, and shouldn't check the most time something takes. Blocking directly on `RunAsync` lets tests that run together stall each other.
- Don't check the wording of an operating system's error, because Windows and Linux differ. To test a failure, fail a `check` step, whose message is our own.
- `UnitTests_ClosedTests` is an empty placeholder.

### On Linux

The projects only reference `PactNet.Windows`, so every Pact test fails asking for `PactNet.Linux.x64`. To run them, add an uncommitted `Directory.Build.targets` in the root:

```xml
<Project><ItemGroup Condition="$(MSBuildProjectName.StartsWith('PactTests'))"><PackageReference Include="PactNet.Linux.x64" Version="2.5.5" /></ItemGroup></Project>
```

Command steps start programs differently on Windows, so ask for a run there if you touch them.

## How it works

- `Program.cs` wires everything up with Autofac. `Application.cs` loads the script, runs it, prints the result and handles the fail hole.
- `Script/SequenceScript.cs` is the script format: every setting a script can use is a property here.
- `SequenceItemActions/` has a class for each kind of step, all based on `SequenceItemAbstract`. Each step runs the next one itself, so a run is a tree of steps, not a loop.
- `SequenceItemActions Support/CompositeSequenceItemAction.cs` does the fan-out for `is_model_array`. Everything after the fan-out runs once per item, and never joins up again.
- `Logging/LogSequence.cs` records the run and draws the diagram. The diagram of a failure is wrapped by the default `stderr_template` in `SequenceScript.cs`, so change both if you change the groups.
- `SequenceItemActions/Breadcrumb.cs` makes the line shown when each step starts, succeeds or fails. A mistake in a breadcrumb template falls back to a default, and never fails the step.
- `MakeScribanModel` in `SequenceItemAbstract` is what templates can see. `model` is the previous step's result.

To add a kind of step: add its settings to `SequenceItem`, write its class, then register it in `Program.cs` and choose it in `AutofacSequenceItemActionFactory.cs`. Add it to `GetTemplate` and `FilledIn.From` in `Breadcrumb.cs` too, or its breadcrumb will be wrong without any error.

## Easy to trip over

- An http step's reply replaces `model`. To keep earlier data, set `new_variables`, as `test2.yaml` does. `test1.yml` does it the older way, with transforms that read `prev_sequence_item_run.Model`.
- In `new_variables`, `model` is the step's result, but in the step's other templates it is the previous step's.
- A `new_variables` value only keeps its type if it is exactly one `{{expression}}`. Even a space outside the braces makes it text.
- The script's `working_directory` applies to saves, loads and commands. With `{{run_id}}` in it the folder starts empty, so loading an input file needs a full path.
- .NET properties keep their C# names in templates, so it is `.Model`, not `.model`.
- When putting text into JSON in a template, use `string.literal` to add the quotes and escaping.
- Scriban's `string.split` drops empty parts.
- Any stderr output fails a command step, even with exit code 0. This may be deliberate, so ask before changing it.

## Proposals

In the order to do them. Breaking changes are fine, as the only scripts that use PlainSequencer so far are in this project.

1. Let a non-zero exit code be the only fail indicator for a command step, and make an optional setting to set whether stderr output triggers a fail
   - Observation: small, and stands alone. Many programs write progress or warnings to stderr, which at the moment fails the step and discards its output.
   - Observation: when the exit code is non-zero, include the stderr text in the fail message, or the reason is lost. The new setting can sit beside `is_ignore_exitcode`.
2. In `new_variables` this steps result could be called `this_model` leaving `model` for the previous step's result
   - Observation: medium. Do it together with 3, so that `model` means the same thing in all of a step's templates.
   - Observation: old `new_variables` templates would quietly read the wrong data, and the check for unknown settings can't spot that. Of the example scripts, only `test2.yaml` needs changing.
3. An http step's reply could be called `this_model` leaving `model` for the previous step's result
   - Observation: this is taken to cover only the http step's own templates, so the next step still gets the reply as `model`.
4. The script's `working_directory` could be split into two: `temp_directory` for saves and loads, and `command_directory` for commands
   - Observation: medium, and needs a decision first about loads. They are often input files, so with `{{run_id}}` in `temp_directory` they would still need full paths. Loading from the folder PlainSequencer was started in might suit better, with `{{temp_directory}}/file` to read back something saved earlier.
5. `new_variables` could optionally allow us to specify a type (perhaps including arrays?)
   - Observation: medium, and the least needed so far. A value that is a single `{{expression}}` already keeps its type, including arrays.
   - Observation: the main trap is that a space outside the braces makes it text. Ignoring that space is a much smaller fix, and may be enough.

## Previous trip-over points, now resolved

- Unknown settings in a script are an error, from `StrictDeserializer.cs`, except names starting with an underscore, which are for notes. Settings built in code, as `Direct` does in tests, aren't checked.

## Conventions

- Stdout has progress, the diagram, then the result. Stderr only has errors. `--quiet` and `--progress-file` must leave only the result on stdout, ready for piping. Progress is only breadcrumbs unless `--verbose` is set, so use `VerboseLine` for details, not `ProgressLine`. Write through `IConsoleOutputter`, not `Console`.
- Script settings are `snake_case`, and a blank or missing one should mean the default.
- Never commit API keys, including in `launchSettings.json`. Pass them with `--args` and use `{{args.name}}` in the script.
- Update `README.md` when options or script settings change.
