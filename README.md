# PlainSequencer

Performs a sequence of http actions, and/or command line actions, etc, then plots a sequence diagram notation of its journey:

![](PactTests_ClosedTests/FansOutThree_ExpectSuccess.png?raw=true)

The last swimlane called 'Result' is the console output at the end. It is json as text.

A sequence step can be a command line action, and for these the sequence step's previous model is passed as input through the command program's stdin, as well as your own templated parameters. Then what the command line program outputs to stdout becomes the input to the next sequence step.

This is done with Scriban templating, having Scriban templates in the sequence definition.

The sequence can either fan-out with arrays or pass the array as one whole thing. It can read from csv and json files, transform data using dynamic types with more templating, and it can also perform validation checks.

![](PactTests_ClosedTests/FourSequences_Get_Load_Transform_Check%20-%20Diagnostic.png?raw=true)

That one has full diagnostics turned on, here's the same journey but without diagnostics:

![](PactTests_ClosedTests/FourSequences_Get_Load_Transform_Check.png)

Mostly though, I use this tool to chain two or three http requests together, sometimes starting with a csv file. But csv files can be loaded on route to be transformed with an http's response.

The first journey in this readme was a success path, but here's the first journey again but shown when things go wrong. This will exit with an error code on the console but still output what it can to stdout:

![](PactTests_ClosedTests/FansOutThree_ExpectedFailForOne%20outputDespiteErrors=True.png)

The same but with error console output turned off. It will still exit with an error code but not output anything to stdout:

![](PactTests_ClosedTests/FansOutThree_ExpectedFailForOne%20outputDespiteErrors=False.png)

HTTP responses can be saved to file for later post-mortum.

## Running a script

Give it a YAML or JSON file, or use `--stdin` to read the script itself from stdin, in either format:

```
PlainSequencer --yaml script.yml
PlainSequencer --json script.json
make-a-script | PlainSequencer --stdin
```

Use `--stdin-model` to give the first step its `{{model}}` from another program instead. JSON is loaded as data, and anything else is text:

```
get-customers | PlainSequencer --yaml script.yml --stdin-model
```

If that's a list, the first step can use `is_model_array: true` to run once for each item. Without `--stdin-model`, stdin is ignored and the first step has no model. It can't be used with `--stdin`, because that reads the script.

## Console output

By default, stdout has the progress, then the sequence diagram notation of a successful run, then the result. Stderr only has errors, including the diagrams of what failed.

To pipe the result into another program, use `--quiet` to leave out the progress and diagram, or `--progress-file progress.txt` to put them in a file. Stdout then only has the result:

```
PlainSequencer --yaml script.yml --quiet | jq .
```

The progress is a line when each step starts and finishes. Add `--verbose` to also see what each step does in between, such as the data it was given and what it made of it. These details go wherever the progress goes, so `--verbose --progress-file progress.txt` puts everything in the file, and `--quiet` hides them too. The diagram has them either way.

Use `--errors-to-stdout` to send errors to stdout instead of stderr.

When output goes to a file or another program, it's UTF-8. Windows PowerShell expects an older encoding, so if letters such as `é` come out wrong there, run `[Console]::OutputEncoding = [Text.Encoding]::UTF8` first.

The progress has a line when each step starts, and another when it succeeds or fails. They have the run ID, which item it is if the steps have fanned out, then the step's `breadcrumb`:

```
3f9a1c07 - [2 of 3] get cat fact https://catfact.ninja/fact - Started
3f9a1c07 - [2 of 3] get cat fact https://catfact.ninja/fact - Success
```

`breadcrumb` is a template that goes inside the step's `http`, `run`, `load`, `check`, `transform`, `save`, `python` or `browser` section. By default it's the step's name, along with the url, program or file it uses. To change the whole line, set `start_breadcrumb`, `success_breadcrumb` or `fail_breadcrumb` on the step itself, where `{{breadcrumb}}` is the item and the step's own breadcrumb:

```yaml
  - name: get pokemon
    fail_breadcrumb: '{{run_id}} - {{breadcrumb}} - Failed: {{sequence_item_run.FailMessage}}'
    http:
      breadcrumb: 'look up pokemon number {{model.pokemon_id}}'
      method: get
      url: https://pokeapi.co/api/v2/pokemon-form/{{model.pokemon_id}}
```

The run ID is the script's `run_id`. Without one, each run gets a new one of 8 random letters and numbers.

The diagrams use SequenceDiagram.org's `expandable` groups. Each arrow has a short title, with all of its data in a group below, and each step's notes are in a group too. They all start collapsed, so click one to open it. Use `--no-expandable` to leave the groups out, for other tools that can't read them. The arrows then have all of their data on them. It covers the diagrams of what failed too, unless the script has its own `stderr_template`.


## The run as a web page

Use `--html-file` to also write the run as a web page, whether or not it succeeds:

```
PlainSequencer --yaml script.yml --html-file run.html
```

It draws the run as a railway line. Each step is a stop, which opens to show what it was given, what it did and its result. A fan out splits into a line for each item, and the result is at the end. It also has things that the diagram doesn't, such as how long each step took, and why each try failed before a retry. It's a single file that needs nothing else, and the other output stays the same.

**Check it before you share it.** The page has all of the run's data. It hides the values of any `--args` with names ending in `key`, `token`, `secret`, `password`, `pwd`, `auth` or `credentials`, and you can name others with `--html-hide`:

```
PlainSequencer --yaml script.yml --args api_key=abc123 user=paul --html-file run.html --html-hide user
```

It can't hide secrets that are written in the script itself, or that come from a reply, such as a token from logging in. Nor can it hide anything in a screenshot.

## Mistakes in scripts

A setting that PlainSequencer doesn't know, such as a typo, stops the script before any of it runs. The error lists all of them, and where they are:

```
Unknown settings in the script:
  sequence[0].max_retrys (in step 'find the city')
```

Names starting with an underscore, such as `_note`, are left alone, so you can use them for your own notes.

A true or false setting with nothing after it, such as `is_model_array:`, also stops the script. Give it a value, or leave the line out for false.

A step can only be one kind, so one with both `http` and `load` stops the script too, before any of it runs. So does a step with nothing to do, or a `load` of more than one file:

```
Mistakes in the script:
  'get people' has http and load. A step can only be one kind, so make each a step of its own
```

To save a step's result, put the `save` inside its `http`, `run` or other section, not next to it.

## Doing something for each item of a list

`fan_out_model` on a step chooses a list, and runs the step once for each item in it. Everything after the step also runs once for each item. `{{model}}` is then the item:

```yaml
  - name: load customers
    load:
      csv: customers.csv
  - name: get customer
    fan_out_model: '{{csv}}'
    http:
      method: get
      url: https://example.com/customers/{{model.id}}
```

It can be part of the model, such as `'{{model.results}}'`. On the first step, which only has a model with `--stdin-model`, it can be from the command line, such as `'{{args.cities | string.split ","}}'`.

If the model is already the list, `is_model_array: true` does the same as `fan_out_model: '{{model}}'`.

An empty list means there is nothing to do, so the step and everything after it is skipped. If there is no list at all, the step fails, as it does for a mistake in the template. A `load` doesn't change the model, so to fan out what it loaded, use `fan_out_model` with its variable, as above.

## Settings for longer sequences

`new_variables` on a step sets variables that any later step can use, however far on it is:

```yaml
  - name: find the city
    http:
      method: get
      url: https://geocoding-api.open-meteo.com/v1/search?name=Rome&count=1
    new_variables:
      - key: place
        value: '{{this_model.results[0]}}'
```

Later steps can then use `{{place.latitude}}`. In `new_variables`, `this_model` is the step's result, and `model` is still what the step was given. Variables are only set if the step succeeds, and each one can use those above it.

A value that is a single expression, like this one, keeps its type, so lists and objects stay usable. Anything else is text, even a number such as `value: 5`. To get another type, use an expression for it:

| For | Use |
|---|---|
| A number | `'{{5}}'` |
| A number from text, such as an `--args` | `'{{args.min_age \| string.to_int}}'` |
| A list | `'{{["x", "y"]}}'` |
| An object | `'{{ {name: "Ann", age: 3} }}'` |
| True or false | `'{{this_model.age > 17}}'` |
| Data from text that is JSON | `'{{some_text \| object.from_json}}'` |

`this_model` also works in the `save` and `saves` of an `http`, `run`, `load`, `check`, `transform`, `python` or `browser` step, for the filename, folder and content. The next step gets the same result as its `model`:

```yaml
  - name: get cat fact
    http:
      method: get
      url: https://catfact.ninja/fact
      save:
        filename: 'fact about {{model.name}}.txt'
        content_template: '{{this_model.fact}}'
```

The saves in an `http` step also have `response`, such as `{{response.StatusCode}}`.

Without a `content_template`, the whole result is saved. Templates that are used before there is a result, such as a `url`, don't have `this_model`. On its own it's blank there, and something inside it, such as `{{this_model.fact}}`, is an error.

`retry_type` on a step sets how long to wait before each of its `max_retries`. The wait doubles each time:

- `slow-backoff` starts at 1 second, up to 30.
- `fast-backoff` starts at a tenth of a second, up to 2 seconds.
- `auto`, or leaving it out, is slow for up to 5 retries and fast for more.

`working_directory` at the top of a script is the folder that its saves and loads use, instead of the one you started PlainSequencer in. It's made if it doesn't exist. A save's own `working_directory` is relative to it. Use `{{run_id}}` for a new folder each run:

```yaml
working_directory: 'runoutput/{{run_id}}'
```

A new folder starts empty, so to load a file from where you started PlainSequencer, use `{{start_directory}}`. Full paths are left alone:

```yaml
  - name: load people
    load:
      csv: '{{start_directory}}/people.csv'
```

`command_directory` is the folder that `run` and `python` steps run in, and it's made if it doesn't exist too. Their programs and files are looked for there first, then programs are looked for on the path as usual. If you leave it out, it's the folder you started PlainSequencer in, whatever the `working_directory` is. To give a command a file that was saved earlier, use `{{working_directory}}`:

```yaml
  - name: tidy up
    run:
      exec: python
      args: -X utf8 tidy.py "{{working_directory}}/people.json"
```

To run commands in the same folder as the saves, use `command_directory: '{{working_directory}}'`.

Templates can use all three, and they are always full paths, except that `{{working_directory}}` is blank if the script doesn't have one.

## Python

A `python` step runs some Python. It needs Python 3.7 or later installed, and can use any packages that it has:

```yaml
  - name: average age
    python:
      code: |
        ages = [person["age"] for person in model]
        print("looking at", len(ages), "people")
        result = sum(ages) / len(ages)
```

The code must set `result`, which is the step's result. It can be anything that fits in JSON, such as a list, a dictionary, text or a number. To pass on what the step was given, use `result = model`. The code can use:

- `model`, the same as in templates
- `args`, the command line's `--args`, such as `args["min_age"]`. These are always text, so use `int(args["min_age"])` for a number.
- `variables`, from the `new_variables` and loads of earlier steps, such as `variables["place"]`

Anything it prints goes in the diagram, and in the progress with `--verbose`, but never in the result. An error fails the step, and says which line it was on.

Python can also be in a `file`. With both, the file runs first, then the code, which can use everything in the file:

```yaml
  - name: score customers
    fan_out_model: '{{csv}}'
    python:
      file: scoring.py
      code: |
        result = {"name": model["name"], "score": score(model)}
```

If both set `result`, the code's is used. With `code` as well, an `if __name__ == "__main__":` block in the file doesn't run, as if the file was imported.

- `file` is a template, and is relative to the script's `command_directory`. `code` isn't a template, because Python uses braces itself.
- Python is started as `python` on Windows and `python3` elsewhere. To use another, such as one in a virtual environment, set `python_exec` at the top of the script, or `exec` in the step.
- Every step starts Python again, for each item of a fan out. For a long list, it's much quicker to loop inside one step.

## Web browser

A `browser` step does things on a web page, in a browser that you already have. It needs an optional part of PlainSequencer, which adds about 110 MB. To make it, run this from the project's folder:

```
dotnet build PlainSequencer.JitBrowserStep
```

That puts it in a `jit_browser_step` folder next to PlainSequencer, where it's loaded just in time, when a script first needs it. Building the whole solution makes it too. To do without it, delete that folder. Everything but `browser` steps still works.

```yaml
  - name: search the shop
    browser:
      url: https://shop.example/
      actions:
        - fill: { selector: '#search', text: '{{model.product}}' }
        - click: '#go'
        - read: { selector: '.price >> nth=0', name: price }
        - read_all: { selector: '.item b', name: products }
        - screenshot: '{{model.product}}.png'
```

The actions are done in order, and the step's result is whatever they read, such as `{ "price": "£4.50", "products": [ "small", "large" ] }`. Each one waits for what it needs to be on the page, for up to 30 seconds or the step's `max_wait_seconds`:

- `fill` replaces what is typed in something. What was typed isn't shown in the progress or diagram, as it could be a password.
- `click` clicks something.
- `select` chooses from a dropdown, by the text or the HTML `value` of each option.
- `check` ticks a check box or radio button, and `uncheck` unticks a check box. Unlike `click`, it doesn't matter how it was before.
- `press` presses a key, such as `Enter` or `Control+A`.
- `hover` moves the mouse over something, such as a menu that then opens.
- `drag` drags one thing on to another. Some websites have their own way of doing this, so it may not work on all of them.
- `wait_for` waits until something can be seen.
- `read` reads one thing's text, or what is typed in it. A check box gives `true` or `false`, and a dropdown gives the text of what is chosen. It fails if the selector matches more than one, so use `>> nth=0` for the first.
- `read_all` reads a list, which can be used with `fan_out_model`. It waits for the first one, and fails if there are none.
- `screenshot` saves what can be seen of the page as a png, which is also shown in the `--html-file` page.

Selectors are CSS, or [any other that Playwright has](https://playwright.dev/dotnet/docs/other-locators), such as `text=Sign in`. For example:

```yaml
      actions:
        - select: { selector: '#size', options: [ Large ] }
        - check: '#gift-wrap'
        - drag: { from: '#green-tea', to: '#basket' }
        - press: { selector: '#search', key: Enter }
```

`fill` also works for dates, written like `2026-12-31`. Some websites have dropdowns that aren't real ones, where `select` fails. For those, `click` to open it and then `click` the choice.

Later actions in the same step can use what was read, as `{{read.name}}`. This chooses the first option that contains "Large" and can be chosen, whatever else is in the list:

```yaml
      actions:
        - read: { selector: '#size option:enabled:has-text("Large") >> nth=0', name: size }
        - select: { selector: '#size', options: [ '{{read.size}}' ] }
```

For anything that a selector can't do, read the whole list and use a template. Leave out any blank first choice, such as "Choose...", or `read_all` could stop waiting before the rest are there:

```yaml
      actions:
        - read_all: { selector: '#size option:enabled:not([value=""])', name: sizes }
        - select: { selector: '#size', options: [ '{{read.sizes | array.last}}' ] }
```

If the template finds nothing, the option is blank, which fails the step.

Every step, retry and item of a fan out starts with a new page, which isn't signed in. To stay signed in, save the session by name, then use it in later steps:

```yaml
  - name: sign in
    browser:
      url: https://shop.example/sign-in
      actions:
        - fill: { selector: '#user', text: '{{args.user}}' }
        - fill: { selector: '#password', text: '{{args.password}}' }
        - click: '#sign-in'
        - wait_for: '#account'
      save_session: shop
  - name: look in the basket
    browser:
      session: shop
      url: https://shop.example/basket
      actions:
        - read: { selector: h1, name: heading }
```

Wait for something that is only there once signed in, as above, or the session could be saved too soon. Sessions are only kept in memory, until the end of the run.

- If the step fails, how the page was is saved in the script's `working_directory`, such as `failed 1a2b3c4d search the shop.png`.
- A page with an http status code of 400 or more, such as not found, fails the step.
- `is_visible: true` shows the browser while it works.
- It uses Edge on Windows, and Chrome elsewhere. For another, set `browser_channel` at the top of the script, such as `browser_channel: chrome`.
- Pop-ups, downloads and embedded frames aren't supported yet.

## Text in commands

A `run` step sends the model to its program as UTF-8, and expects UTF-8 back. What `--stdin` and `--stdin-model` read should be UTF-8 too. Some programs on Windows use an older encoding unless you ask them not to:

- Python needs `-X utf8`, as in `args: -X utf8 script.py`. A `python` step does this for you.
- Commands built into `cmd.exe`, such as `dir`, need `chcp 65001` and then another `cmd`, as in `args: /c "chcp 65001 >nul && cmd /c dir"`.

## When a step fails

A `run` step fails if its program's exit code isn't zero. Whatever the program wrote to stderr is in the error.

Many programs write progress or warnings to stderr, so on its own that doesn't fail the step. It's in the diagram, and in the progress with `--verbose`, but never in the result.

These settings go in the step's `run` section, and are both false if left out:

- `is_ignore_exitcode: true` doesn't fail the step for its exit code.
- `is_fail_on_stderr: true` fails the step if the program writes anything to stderr, whatever its exit code.

```yaml
  - name: strict step
    run:
      exec: my-program
      is_fail_on_stderr: true
```

To do something about any step that fails, give the script a `fail_hole` with steps of its own. In the first of them, `model` is everything that the failed step's templates could use:

```yaml
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: save fail
      save:
        filename: 'failed {{model.sequence_item_node.Name}}.txt'
        content_template: '{{model.sequence_item_run.FailMessage}}'
```

## Sequences to try

These chain several free APIs that need no key.

`PlainSequencer/test1.yml` gets three cats, then for each one a cat fact, whose length picks a Pokémon, then two dogs of the same random breed, then a cat saying the Pokémon's name. It ends with a forum post for each cat.

`PlainSequencer/test2.yaml` visits three cities that Paul wrote letters to. The temperature in each one picks a verse of its letter, which it gets in English and Greek, along with something ancient from a museum. It saves a postcard from each city, and uses `new_variables`, `this_model`, `retry_type` and `working_directory`.

```
PlainSequencer --yaml test2.yaml
```

The tests in `HttpSequencer_FreeApis.cs` run the same scripts against canned replies. To also run them against the real APIs, set the environment variable `PLAINSEQUENCER_LIVE_TESTS=1`. Those tests are skipped otherwise, because they fail whenever one of the APIs is down.
