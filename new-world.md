# New world

Where PlainSequencer could go next, from a review in December 2026. The steps are in the order to do them.

| Step | Status |
|---|---|
| 1. Move to .NET 10 | Done |
| 2. Stop losing non-English text | Done |
| 3. Refactor the steps | Done |
| 4. HTML output, next to the diagram | Done |
| 5. `python` step | Done |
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

`LogSequence` used to turn everything into diagram text as it recorded it. Now it is split:

1. `RunRecord` is only facts: each step, its parent, times, tries, data, notes and failure.
2. `SequenceDiagramWriter` and `HtmlWriter` read it, and there is room for more.

`--html-file run.html` writes the page. It is one file that needs nothing else, and stdout stays as it is.

What was decided:

- **Secrets:** the values of `--args` with names like `api_key` are hidden, and `--html-hide` names others. It can't hide what is written in the script, or comes from a reply.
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
