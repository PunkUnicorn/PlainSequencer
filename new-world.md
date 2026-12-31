# New world

Where PlainSequencer could go next, from a review in December 2026. The steps are in the order to do them.

| Step | Status |
|---|---|
| 1. Move to .NET 10 | Done |
| 2. Stop losing non-English text | Done |
| 3. Refactor the steps | Done |
| 4. HTML output, next to the diagram | To do |
| 5. `python` step | To do |
| 6. `browser` step | To do |

The refactor comes before the features because HTML output needs the run recorded differently, and each new kind of step is easier to add after it. The browser comes last so that its screenshots can go in the HTML.

## 1. Move to .NET 10

Only the target framework needed to change. .NET 10 was picked over .NET 11 because [both lose support on the same day](https://dotnet.microsoft.com/platform/support/policy/dotnet-core), 14 November 2028, and 10 is the long-term release.

The test packages, such as PactNet 2.5.5, are old but still work, so they were left alone.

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

`LogSequence` turns everything into diagram text as it records it, and failed attempts that get retried aren't recorded at all. So first split it:

1. A record of the run that is only facts: each step, its parent, times, attempts, data, notes and failure.
2. Writers that read it: one for the sequence diagram, one for HTML, and room for more.

The HTML would be a single file that needs nothing else, from an option such as `--html-file run.html`. It would show a tree of steps that opens and closes, with fan-outs, timings, retries and data. Stdout stays as it is.

To decide:

- How to hide secrets. The file would have any API key that is in a url, and is easier to pass around than console output. Hiding the values of `--args` is a start.
- Whether the fail hole's `stderr_template` should be able to use it. It draws its own diagram, with `SequenceDiagramNotation`.
- What to do with very large data.

## 5. `python` step

Run the Python that is already installed, as a separate process.

| Option | Verdict |
|---|---|
| Installed Python | Best fit. Works with any package, and a crash can't take PlainSequencer down |
| [IronPython](https://github.com/IronLanguages/ironpython3/releases) | Supports .NET 10, but is based on Python 3.4 and can't use packages like NumPy |
| [Python.NET](https://www.nuget.org/packages/pythonnet), [CSnakes](https://www-1.nuget.org/packages/CSnakes.Runtime) | Run Python inside PlainSequencer, which is more setup than small scripts need |

A `run` step can already do it, with `exec: python` and `args: -X utf8 script.py`. A step of its own would add:

- code written in the script itself, or a filename
- `model` ready to use, and a simple way to give a result
- UTF-8 without having to ask for it
- a setting for which Python to use, such as one in a virtual environment

It should share its process code with `run`. The code shouldn't be a Scriban template, because Python's own braces would clash. Pass values in as data instead.

## 6. `browser` step

Use [Playwright](https://www.nuget.org/packages/Microsoft.Playwright). It [waits for elements to be ready](https://betterstack.com/community/guides/scaling-nodejs/playwright-vs-selenium/) by itself, and can [use an installed Edge or Chrome](https://playwright.dev/dotnet/docs/browsers) instead of downloading a browser. Selenium mainly makes sense for using its existing grids or drivers. Playwright hasn't been tried here yet, so start with a small experiment.

It would be one step with a short list of actions, not a step for each click:

```yaml
  - name: search the shop
    browser:
      url: https://example.com
      actions:
        - fill: { selector: '#search', text: '{{model.product}}' }
        - click: '#go'
        - read: { selector: '.price', variable: price }
        - screenshot: 'price of {{model.product}}.png'
```

The names are only a sketch. Each step gets its own page, because sharing one between steps clashes with fan-out: each item runs all its later steps before the next item starts, so item 2 would get the page as item 1 left it. Staying signed in between steps would need the cookies saving and loading instead.
