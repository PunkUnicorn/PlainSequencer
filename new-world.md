# New world

Where PlainSequencer could go next, from a review in December 2026. The steps are in the order to do them.

| Step | Status |
|---|---|
| 1. Move to .NET 10 | Done |
| 2. Stop losing non-English text | Done |
| 3. Refactor the steps | Done |
| 4. HTML output, next to the diagram | Done |
| 5. `python` step | Done |
| 6. `browser` step | Done |

The refactor comes before the features because HTML output needs the run recorded differently, and each new kind of step is easier to add after it. The browser comes last so that its screenshots can go in the HTML.

## 1. Move to .NET 10

Only the target framework needed to change. .NET 10 was picked over .NET 11 because [both lose support on the same day](https://dotnet.microsoft.com/platform/support/policy/dotnet-core), 14 November 2028, and 10 is the long-term release.

The test packages, such as PactNet 2.5.5, are old but still work, so they were left alone. PactNet has since been removed.

## 2. Stop losing non-English text

On Windows, text went to and from commands in the console's old code page, and so did PlainSequencer's own output when redirected. `περὶ` reached a command as two wrong bytes and `??`. Both now use UTF-8, and so does a script read with `--stdin`.

## 3. Refactor the steps

- **Shared code:** all six step classes repeated the same fail wrapper, retry policy and attempt counter. `SequenceItemAbstract` now does these, leaving each step with only what one attempt does.
- **One list of step types:** `StepType.cs` replaces the four places that each kind of step had to be added to. A test checks that none are missing.
- **Fan-out isn't a step:** `CompositeSequenceItemAction` no longer pretends to be one, so it has no members that throw.
- **Dead code:** removed from the steps, their builder and `Application.cs`.

Scripts run as before. 20 scripts, with retries, fails, fan-outs and saves, gave the same output, requests and files with the old and new versions.

The fail hole is still passed from step to step, which the plan was to stop. Steps inside the fail hole need a different one, so that their own fails don't go back into it, and passing it along is the simplest way to do that.

## 4. HTML output, next to the diagram

`LogSequence` used to turn everything into diagram text as it recorded it. Now it is split:

1. `RunRecord` is only facts: each step, its parent, times, tries, data, notes and failure.
2. `SequenceDiagramWriter` and `HtmlWriter` read it, and there is room for more.

`--html-file run.html` writes the page. It is one file that needs nothing else, and stdout stays as it is.

What was decided:

- **Secrets:** the values of `--args` with names like `api_key` are hidden, and `--hide` names others. It can't hide what is written in the script, or comes from a reply.
- **Very large data:** each piece is cut at 200,000 characters, with a note to say so.
- **The fail hole:** its steps are on the page, below the main line. Its `stderr_template` still only has the diagram.

## 5. `python` step

Run the Python that is already installed, as a separate process.

| Option | Verdict |
|---|---|
| Installed Python | Best fit. Works with any package, and a crash can't take PlainSequencer down |
| [IronPython](https://github.com/IronLanguages/ironpython3/releases) | Supports .NET 10, but is based on Python 3.4 and can't use packages like NumPy |
| [Python.NET](https://www.nuget.org/packages/pythonnet), [CSnakes](https://www-1.nuget.org/packages/CSnakes.Runtime) | Run Python inside PlainSequencer, which is more setup than small scripts need |

A `run` step could already do it, with `exec: python` and `args: -X utf8 script.py`. A step of its own adds:

- code written in the script itself, or a filename
- `model` ready to use, and a simple way to give a result
- UTF-8 without having to ask for it
- a setting for which Python to use, such as one in a virtual environment

It shares its process code with `run`. The code isn't a Scriban template, because Python's own braces would clash. Values are passed in as data instead.

What was decided:

- **`file` and `code` together:** the file runs first, then the code can use what's in it.
- **Not setting `result`:** this fails the step, so that a typo can't pass unnoticed.
- **Printing:** this goes in the step's notes, and can't get mixed up with the result.
- **A time limit:** left out, as `run` doesn't have one either.

## 6. `browser` step

Uses [Playwright](https://www.nuget.org/packages/Microsoft.Playwright) with the Edge or Chrome that is already installed. Selenium mainly makes sense for using its existing grids or drivers.

It is one step with a short list of actions, not a step for each click. The README has examples.

What was decided:

- **Optional:** Playwright's driver is about 110 MB, against 3 MB for PlainSequencer. So the half that uses it is a project of its own, `PlainSequencer.JitBrowserStep`, which is loaded just in time from the `jit_browser_step` folder. The settings and the step itself are always there, so scripts are still checked for typos.
- **Its name:** it isn't called an add-on, because that suggests something more general. It is one half of a built-in step.
- **MEF:** tried, and it works. But it is for finding parts that aren't known about, and here there is one, in a known place. It would suit letting people add their own kinds of step, which would also need the list of settings to be less fixed.
- **Only from its own folder:** a script can't choose what is loaded, because it has code to run.
- **A new page each time:** sharing one between steps clashes with fan-out, as each item runs all its later steps before the next item starts. A failed page also got in the way of a retry. The browser itself is shared, because starting one takes over a second.
- **Sessions:** kept in memory for one run, because the cookies are as good as a password.
- **Left out for now:** pop-ups, downloads and embedded frames.
