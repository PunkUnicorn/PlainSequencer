# Every step and setting

This is the full list of what can go in a PlainSequencer recipe. [The README](../README.md) is the guide to running one, and explains the bigger ideas with examples. There's a [short version for AI](../README-AI.md) too.

- [The top of a recipe](#the-top-of-a-recipe)
- [Any step](#any-step): skipping, retries, repeats, fan outs, variables and pictures
- [A step with no kind](#a-step-with-no-kind): only fanning out, or making variables
- [Saving a result](#saving-a-result)
- The kinds of step:
  - [`http`](#http) makes an http request
  - [`run`](#run) runs a program
  - [`python`](#python) runs some Python
  - [`browser`](#browser) does things on a web page
  - [`load`](#load) loads a file into a variable
  - [`check`](#check) fails unless something is true
  - [`transform`](#transform) makes something new from a template
  - [`save`](#save) saves a file
  - [`recipe`](#recipe) runs another recipe, then comes back
  - [`fork`](#fork) runs another recipe on the side
  - [`ask`](#ask) asks a person a question
- [The fail hole](#the-fail-hole)

Nearly all text in a recipe is a [Scriban](https://github.com/scriban/scriban) template, such as `{{model.price}}`. [What templates can use](../README.md#what-templates-can-use) lists what can go in one. The tables say where a setting isn't a template.

Blank is the same as leaving a setting out, unless its table says otherwise. Settings that start with `is_` are `true` or `false`, and are `false` if left out. For those, blank is an error.

## The top of a recipe

Only the `sequence` is needed. Here are two steps, and a name for the run's pictures:

```yaml
name: How many guests
sequence:
  - name: list the guests
    transform:
      new_model_template: '[ "Ann", "Bob", "Cy" ]'
  - name: count them
    transform:
      new_model_template: '{{model.size}}'
```

The result is what the last step gives:

<!-- example: gives -->
```json
3
```

| Setting | What it does | If left out |
|---|---|---|
| `sequence` | The steps, in order | It's needed |
| `name` | The title of the diagram, web page and graph | They have a usual title |
| `run_id` | What to call this run, such as in the progress | 8 random letters and numbers |
| `working_directory` | The folder for saves, loads, uploads and screenshots. It's made if it isn't there. See [Settings for longer sequences](../README.md#settings-for-longer-sequences) | Where you started PlainSequencer |
| `command_directory` | The folder that `run` and `python` steps run in. It's made if it isn't there | Where you started PlainSequencer, whatever the `working_directory` is |
| `client_timeout_seconds` | How long to wait for each `http` reply. It isn't a template | 90 |
| `python_exec` | The Python that `python` steps use | `python` on Windows, and `python3` elsewhere |
| `browser_channel` | The installed browser that `browser` steps use, such as `msedge` or `chrome`. See [Using another browser](#using-another-browser) | `msedge` on Windows, and `chrome` elsewhere |
| `browser_executable_path` | The full path of another browser to use instead | The `browser_channel` is used |
| `is_output_after_failure` | `true` still gives the result if a step fails. A fan out's list then leaves out the items that failed. The exit code is 1 either way | A run that fails has no result |
| `fail_hole` | What to do about a step that fails. See [The fail hole](#the-fail-hole) | The error goes to stderr |

In a recipe that [another one](../README.md#using-other-recipes) runs, a folder that's left out is the other one's.

`name`, `run_id` and the two folders are worked out before any step starts, so they can only use [a few things](../README.md#what-each-setting-can-use), such as `args`.

## Any step

These go on the step itself, beside its `http`, `run` or other section. This uses a few of them:

```yaml
sequence:
  - name: list the cities
    transform:
      new_model_template: '{ "cities": [ "Rome", "Oslo", "Cork" ] }'
  - name: shout
    is_fan_out: true
    fan_out_model: '{{model.cities}}'
    skip_if: '{{model == "Oslo"}}'
    display_title: 'shout {{model}}'
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model | string.upcase}}'
```

<!-- example: gives -->
```json
[ "ROME", "Oslo", "CORK" ]
```

**Its name and result**

| Setting | What it does | If left out |
|---|---|---|
| `name` | What to call the step, such as in the pictures and errors. It isn't a template | `unnamed` |
| `new_variables` | Makes variables for later steps, as a list of `key` and `value`. See [Settings for longer sequences](../README.md#settings-for-longer-sequences) | None are made |
| `take_only_n` | If the result is a list, keeps only this many from its start. For a `load`, it's the loaded list that is cut short. It makes no difference to a plain text `transform`, a `browser`, `check`, `save`, `fork` or `ask`, or a step with no kind | All of it is kept |
| `is_continue_on_failure` | `true` carries on with the next step even if this one fails. That step's model is then blank, and the run still counts as failed | A fail stops the steps after it |

**Running it only sometimes, or more than once**

| Setting | What it does | If left out |
|---|---|---|
| `skip_if` | If it gives `true`, the step does nothing and passes on its model. See [Skipping a step](../README.md#skipping-a-step) | It always runs |
| `max_retries` | How many more times to try if the step fails | 0 |
| `retry_type` | How long to wait before each retry, doubling each time. `slow-backoff` is from 1 to 30 seconds, and `fast-backoff` is from 0.1 to 2. It isn't a template | `auto`, which is slow for up to 5 retries, and fast for more |
| `repeat_until` | Runs the step again and again until this gives `true`. See [Repeating a step](../README.md#repeating-a-step) | It runs once |
| `repeat_model` | What the next go has as its model | `{{model}}`, so every go has the same |
| `max_repeats` | The most goes to have, including the first | 100 |
| `repeat_wait_seconds` | How long to wait before each go after the first | No wait |
| `is_fan_out` | `true` runs this step, and everything after it, once for each item of a list. See [Doing something for each item of a list](../README.md#doing-something-for-each-item-of-a-list) | It runs once, with the whole list |
| `fan_out_model` | The list to fan out | `{{model}}` |
| `fan_out_max_at_once` | How many items can run at the same time | 1 |

Only `http`, `run`, `python`, `browser`, `transform`, `recipe` and `ask` steps can have a `repeat_until`.

**How it looks in the pictures**

[Choosing what the pictures show](../README.md#choosing-what-the-pictures-show) has more about these:

| Setting | What it does | If left out |
|---|---|---|
| `display_icon` | An emoji to go before the step's name. It isn't a template | No icon |
| `display_title` | What to call the step, instead of its `name` | Its `name` |
| `display_model_title` | The text on the arrow into the step | A short form of the model |
| `display_image` | The filename of an image to show in the web pages, or a list of them | Only images that the step got or made |
| `is_display_off` | `true` leaves the step out of the pictures. It still runs | It's drawn |

**Its lines in the progress**

In these, `{{breadcrumb}}` is which item of a fan out it is, then the `breadcrumb` from inside the step's section. See [Console output](../README.md#console-output):

| Setting | When it's shown | If left out |
|---|---|---|
| `start_breadcrumb` | When the step starts | `{{run_id}} - {{breadcrumb}} - Started` |
| `success_breadcrumb` | When it succeeds | `{{run_id}} - {{breadcrumb}} - Success` |
| `fail_breadcrumb` | When it fails | `{{run_id}} - {{breadcrumb}} - Failed` |
| `skip_breadcrumb` | When it's skipped | `{{run_id}} - {{breadcrumb}} - Skipped` |

The section of every kind of step can have a `breadcrumb` of its own too. If it's left out, it's the step's name, and usually the url, program or file that it uses.

## A step with no kind

A step can leave out its `http`, `run` or other section if it has `is_fan_out` or `new_variables`. It only does those, and its result is what it was given. This one does both:

```yaml
sequence:
  - name: make an order
    transform:
      new_model_template: '{ "table": 4, "drinks": [ "tea", "coffee" ] }'
  - name: fan out per drink
    is_fan_out: true
    fan_out_model: '{{model.drinks}}'
    new_variables:
      - key: drink
        value: '{{model | string.capitalize}}'
  - name: call it out
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{drink}} is number {{fan_out_no}}'
```

<!-- example: gives -->
```json
[ "Tea is number 1", "Coffee is number 2" ]
```

- **With neither of them**, it's a mistake that stops the recipe, as the step would do nothing.
- **Any other setting for any step** works too, such as `skip_if`, apart from `repeat_until`.
- **In the pictures**, its kind is `pass on`.

## Saving a result

Every kind of step except `save` and `fork` can have a `save` inside its section, to keep its result in a file. To save more than one file, use `saves`, which is a list of them:

```yaml
sequence:
  - name: make a list
    transform:
      new_model_template: '[ "Ann", "Bob" ]'
      saves:
        - filename: guests.json
        - filename: how-many.txt
          content_template: 'There are {{this_model.size}}'
```

| Setting | What it does | If left out |
|---|---|---|
| `filename` | The file to save, relative to the recipe's `working_directory` | Nothing is saved |
| `working_directory` | A folder to put it in, relative to the recipe's `working_directory`. It's made if it isn't there | The recipe's `working_directory` |
| `content_template` | What to save. Inside a step, `{{this_model}}` is its result | The whole result. Data is saved as JSON |
| `is_content_binary` | `true` saves the exact bytes, such as of a picture that an `http` step gets. The `content_template` is then ignored | It's saved as text |
| `is_append` | `true` adds to what this run has already saved in the file. See [Saving to the same file](../README.md#saving-to-the-same-file) | It replaces the file |

`{{this_model}}` is only inside another kind of step. A `save` that's [a step of its own](#save) has `{{model}}`, and can't save exact bytes.

An `http` or `check` step still does its saves when it fails, so that you can look at what it had.

## `http`

Makes an http request. This asks for two days of weather, with a key from `--args`:

```yaml
sequence:
  - name: get the weather
    http:
      url: https://example.com/weather
      query:
        - key: city
          value: New York
        - key: days
          value: 2
      header:
        - key: Authorization
          value: 'Bearer {{args.api_key}}'
      save:
        filename: weather.json
```

That's sent to `https://example.com/weather?city=New%20York&days=2`, as spaces and so on are taken care of in a `query`.

| Setting | What it does | If left out |
|---|---|---|
| `url` | The full address, starting with `http://` or `https://` | It's needed |
| `method` | Such as `get`, `post`, `put`, `patch`, `delete`, `head` or `options`, in capitals or not. See [Methods](#methods) | `get` |
| `query` | Goes on the end of the `url`, as a list of `key` and `value` | Nothing is added |
| `header` | The request's headers, as a list of `key` and `value` | Only an `accept` |
| `body` | Text to send | Nothing is sent |
| `body_file` | A file to send as the whole body. See [Uploading files](#uploading-files) | Nothing is sent |
| `form` | A form to send, which can have files in it. See [Uploading files](#uploading-files) | Nothing is sent |
| `content_type` | What type the `body` is, such as `application/json`. It's also what the request accepts, unless there's an `accept` in the `header` | `text/plain`, or for a `body_file` it goes by the file's name |
| `expect_status` | Which statuses are a success. See [Expecting an API to refuse](#expecting-an-api-to-refuse) | 200 to 299 |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **Its result** is the reply. If that's JSON then it's data, and otherwise it's text. `{{response}}` has the rest of the reply, such as its status and headers, in the [places that `this_model` is](../README.md#what-each-setting-can-use).
- **It fails** if the status isn't one to expect, if there's no reply within the recipe's `client_timeout_seconds`, if a file to send isn't there, or if a `key` is blank.
- **Cookies** are kept, and sent with later requests in the same run.
- **Redirects** are followed.
- **The type of a `body`** goes in `content_type`. A `content-type` in the `header` fails the step.

### Methods

A `method` can be any that the API has, not only the common ones. The `body` is sent with whichever you choose:

```yaml
  - name: add a person
    http:
      method: post
      url: https://example.com/people
      content_type: application/json
      body: '{ "name": "Ann" }'
```

- Some APIs want a `body` with a `get`, such as for a search. Others ignore it or refuse it.
- Without a `body`, only `post`, `put` and `patch` send a content type. Some APIs refuse a `delete` that says it has JSON, but has nothing in it.
- A `head` has no reply to read, so its result is blank. Its saves and `new_variables` can use `response`, such as `{{response.headers["content-length"]}}`.
- `connect` is a [mistake](../README.md#mistakes-in-recipes), as it's for asking a proxy for a connection instead of making a request.
- A reply that's compressed with `gzip`, `deflate` or `br` is expanded, including in its saves. Requests don't ask for one, unless you add an `accept-encoding` to the `header`.

All of a request can come from templates: the `url`, `method`, `content_type`, `body`, `body_file` and everything in a `form`, and both the `key` and `value` of each `header` and `query`. So one step can send a whole table of test cases, such as `requests.csv`:

```
method,path,type,filter,filter_value,body
get,people,,name,Ann,
post,people,application/json,dry_run,true,"{ ""name"": ""Ann"" }"
delete,people/1,,reason,left,
```

```yaml
name: 'People API on {{args.host}}'
sequence:
  - name: load requests
    load:
      csv: requests.csv
  - name: send request
    is_fan_out: true
    fan_out_model: '{{csv}}'
    display_title: '{{model.method}} {{model.path}}'
    http:
      method: '{{model.method}}'
      url: https://{{args.host}}/{{model.path}}
      content_type: '{{model.type}}'
      query:
        - key: '{{model.filter}}'
          value: '{{model.filter_value}}'
      body: '{{model.body}}'
```

A blank `method` or `content_type` is the same as leaving it out, but a blank `key` fails the step.

### Uploading files

Some APIs want a file by itself, as the whole `body`. Give its filename as the `body_file`:

```yaml
  - name: change the picture
    http:
      method: put
      url: https://example.com/people/1/picture
      body_file: ann.jpg
```

Others want a form, as a web page sends one that has files in it. Each entry of the `form` has a `key`, and either a `value` or a `file`:

```yaml
  - name: add a photo
    http:
      method: post
      url: https://example.com/photos
      form:
        - key: title
          value: 'Photo of {{model.name}}'
        - key: photo
          file: 'photos/{{model.id}}.jpg'
```

If you don't know which one an API wants, look for `multipart/form-data` in its documentation, which means a `form`. So does `-F` in an example that uses `curl`.

Each entry of a `form` has:

| Setting | What it does | If left out |
|---|---|---|
| `key` | The name of the field | It's needed |
| `value` | Text to send. For a field with nothing in it, use `''` | It needs a `file` |
| `file` | A file to upload | It needs a `value` |
| `filename` | What to say that the file is called | The file's own name |
| `content_type` | What type to say it is | It goes by the file's name, and a `value` has none |

- **The folder:** filenames are relative to the recipe's [`working_directory`](../README.md#settings-for-longer-sequences), the same as for a `load`. So a step can upload what an earlier one saved, such as a screenshot, or a picture from an `http` reply that was saved with `is_content_binary`.
- **The type:** it goes by the file's name, such as `image/jpeg` for a `.jpg`. Kinds that PlainSequencer doesn't know are sent as `application/octet-stream`, which only means a file. To say something else, set the `content_type`, beside `body_file` or inside the form's entry. A `form` itself is always `multipart/form-data`, so it's a [mistake](../README.md#mistakes-in-recipes) to set one beside it.
- **The name:** an entry's `filename` is also a way to test what an API does with an odd one.
- **Several files:** give each an entry of its own. They can have the same `key`, if that's what the API wants.
- **The reply:** anything is accepted, unless the `header` has an `accept`. Otherwise sending a picture would ask for one back.
- **Size:** a file is read all at once, and can't be over 2 GB. Sending it has to fit in the recipe's `client_timeout_seconds`, which is 90 if left out.

An `http` can only have one of `body`, `body_file` and `form`. The step fails if a file isn't there. The pictures of the run say which files were sent, and how big they were. To show one in the web pages too, add a [`display_image`](../README.md#showing-an-image-from-a-file) with the same filename.

### Expecting an API to refuse

The step usually fails if its reply's status isn't a success, which is 200 to 299. To check that an API refuses something, say which status it should give:

```yaml
  - name: nobody has this id
    http:
      url: https://example.com/people/0
      expect_status: 404
```

Then only a 404 is a success, so the step fails if the API finds someone. What the API said is the step's result, so a `check` after it can look at the error.

| `expect_status` | What passes |
|---|---|
| Left out or blank | 200 to 299 |
| `404` | Only that one |
| `4xx` | 400 to 499, and the same for `2xx`, `3xx` and `5xx` |
| `[ 200, 404 ]` | Any in the list, which can have `4xx` in it too |
| `any` | Whatever it is, such as to work out what to do about it later |

- **It can be a template**, so a table of test cases can have a column for it, with `expect_status: '{{model.expect}}'`. Several in one column can have commas or spaces between them.
- **`max_retries` is for any status that isn't expected.** So with `expect_status: 404`, it tries again after a 200 or a 503.
- **Redirects are followed first**, so it's for the status of the page they end at.
- **No reply at all still fails**, such as from a wrong address, even with `any`.

`{{response.status}}` is the status as a number. This waits for something to be deleted, and keeps how long the API said to wait for the next request:

```yaml
  - name: wait until it has gone
    repeat_until: '{{response.status == 404}}'
    repeat_wait_seconds: 2
    http:
      url: https://example.com/orders/7
      expect_status: [ 200, 404 ]
    new_variables:
      - key: wait
        value: '{{response.headers["retry-after"]}}'
```

## `run`

Runs a program, which gets the model as JSON through stdin. This one counts a list:

```yaml
sequence:
  - name: make a list
    transform:
      new_model_template: '[ "Ann", "Bob" ]'
  - name: count it
    run:
      exec: '{{if is_windows}}python{{else}}python3{{end}}'
      args: -c "import json, sys; print(len(json.load(sys.stdin)))"
```

<!-- example: gives -->
```json
2
```

| Setting | What it does | If left out |
|---|---|---|
| `exec` | The program. It's looked for in the recipe's `command_directory` first, then as usual | It's needed |
| `args` | What to give the program, as on a command line. See [Quotes around arguments](#quotes-around-arguments) | Nothing |
| `is_ignore_exitcode` | `true` doesn't fail the step for its exit code | Any exit code but 0 is a fail |
| `is_fail_on_stderr` | `true` fails the step if the program writes anything to stderr, whatever its exit code | It doesn't matter |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **Its result** is what the program writes to stdout. If that's JSON then it's data, and otherwise it's text.
- **It fails** if the program can't be started, or its exit code isn't 0. Whatever the program wrote to stderr is in the error.
- **Stderr** doesn't fail the step by itself, as many programs write progress or warnings to it. It's in the diagram, and in the progress with `--verbose`, but never in the result.

### Text in commands

A `run` step gives the model to its program as UTF-8, and expects UTF-8 back. What `--stdin`, `--stdin-model` and `--args-file` read should be UTF-8 too. On Windows, PlainSequencer sets up commands to work that way, so this keeps every letter of the file names:

<!-- example: needs Windows -->
```yaml
sequence:
  - name: get directory listing
    run:
      exec: cmd
      args: /c dir
      save:
        filename: directory-listing.txt
```

`dir` isn't a program, but a command inside `cmd`, so `cmd` is what to run. The `/c` tells it to do one command, then finish.

### Quotes around arguments

`args` is split at its spaces, after its templates are filled in. So put quotes around anything that could have a space in it, or `New York` would be two arguments, without an error:

<!-- example: part of run -->
```yaml
      args: report.py "{{args.city}}"
```

If YAML needs quotes around the whole value as well, use single ones, as in `args: '"{{args.city}}" report.txt'`. In `args: "report.py {{args.city}}"` the quotes are only YAML's, and the program never gets them.

### Why the encoding matters

Programs hand each other bytes, not letters, so both sides have to agree which bytes mean which letters. PlainSequencer always reads a program's output as UTF-8, which covers every alphabet. But on Windows, each command window (a "console") has its own encoding, and it's usually an old one, such as 437, a set of 256 characters from the 1980s. Tools such as `cmd` and PowerShell write in whatever their console is set to. Plain English letters have the same bytes in both, so everything looks fine until a `é` or a `£` comes along and turns into `�`. Letters that the old encoding doesn't have at all, such as some Greek ones, are lost before PlainSequencer sees them, so it can't repair them afterwards.

So on Windows, PlainSequencer switches each `run` step's console to UTF-8 before the program starts. Both sides then agree, and the letters arrive whole. It only affects that step's own hidden console, not your terminal or the rest of Windows, and adds a fraction of a second to the step. Linux and Mac normally use UTF-8 already, so nothing is changed there.

If you still see `�` in a step's output, its program ignores the console and writes an older encoding of its own. Look for an option of the program's to change that. For example, Python 3 needs `-X utf8`, as in `args: -X utf8 script.py`, unless it's 3.15 or later. A `python` step does this for you.

### Commands for both Windows and Linux

The commands themselves are often different. `is_windows` is true on Windows, and false anywhere else, so a template can choose:

```yaml
sequence:
  - name: get directory listing
    run:
      exec: '{{if is_windows}}cmd{{else}}ls{{end}}'
      args: '{{if is_windows}}/c dir{{end}}'
```

This suits a word or two. If the commands are very different, a [`python` step](#python) is easier to read.

## `python`

Runs some Python. It needs Python 3.7 or later installed, and can use any packages that it has:

```yaml
  - name: average age
    python:
      code: |
        ages = [person["age"] for person in model]
        print("looking at", len(ages), "people")
        result = sum(ages) / len(ages)
```

| Setting | What it does | If left out |
|---|---|---|
| `code` | The Python to run. It isn't a template, because Python uses braces itself | The `file` is needed |
| `file` | A Python file to run, relative to the recipe's `command_directory`. If there's `code` too, the file runs first | The `code` is needed |
| `exec` | The Python to use, such as one in a virtual environment | The recipe's `python_exec` |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

The code must set `result`, which is the step's result. It can be anything that fits in JSON, such as a list, a dictionary, text or a number. To pass on what the step was given, use `result = model`. The code can use:

- `model`, the same as in templates
- `args`, the command line's `--args`, and any [from a file](../README.md#values-from-a-file) or stdin, such as `args["min_age"]`. These are always text, so use `int(args["min_age"])` for a number.
- `variables`, from the `new_variables` and loads of earlier steps, such as `variables["place"]`
- `working_directory`, the full path of the folder for [saves and loads](../README.md#settings-for-longer-sequences), such as `open(f"{working_directory}/notes.txt", "w")`. The code itself runs in the `command_directory`. If the recipe doesn't set a `working_directory`, it's where you started PlainSequencer

Anything it prints goes in the diagram, and in the progress with `--verbose`, but never in the result. An error fails the step, and says which line it was on.

Python can also be in a `file`. With both, the file runs first, then the code, which can use everything in the file:

```yaml
  - name: score customers
    is_fan_out: true
    fan_out_model: '{{csv}}'
    python:
      file: scoring.py
      code: |
        result = {"name": model["name"], "score": score(model)}
```

If both set `result`, the code's is used. With `code` as well, an `if __name__ == "__main__":` block in the file doesn't run, as if the file was imported.

- Every step starts Python again, for each item of a fan out. For a long list, it's much quicker to loop inside one step.

This uses everything the code has: the `model`, a number from `--args`, and what an earlier step loaded:

<!-- example: args adult_age=18 -->
```yaml
sequence:
  - name: load people
    load:
      csv: people.csv
  - name: get prices
    transform:
      new_model_template: '{ "adult": 12, "child": 5 }'
  - name: add up the tickets
    python:
      code: |
        adult_age = int(args["adult_age"])
        ages = [int(person["age"]) for person in variables["csv"]]
        adults = sum(1 for age in ages if age >= adult_age)
        result = {"adults": adults, "total": adults * model["adult"] + (len(ages) - adults) * model["child"]}
    new_variables:
      - key: total
        value: '{{this_model.total}}'
  - name: check the total
    check:
      pass_template: '{{total < 100}}'
      fail_info_template: 'It costs {{total}}, which is too much'
```

```
PlainSequencer --yaml tickets.yml --args adult_age=18
```

A `python` step or a `run` step can both run Python. Use `python` for code that is part of the recipe, or functions in a file. Use `run` for a program that already reads stdin and writes stdout.

### Python in a `run` step

A `run` step can use any version of Python, even Python 2, which a `python` step can't:

```yaml
  - name: use the old script
    run:
      exec: python2
      args: old_script.py "{{args.city}}"
```

`exec` can also be a full path, such as `C:\Python27\python.exe`. This could be `old_script.py`, which works in both Python 2 and 3:

```python
import json, sys

model = json.load(sys.stdin)
sys.stderr.write("Working on it\n")
print(json.dumps({"total": len(model), "city": sys.argv[1]}))
```

You do a few things yourself that a `python` step does for you:

| | `python` step | `run` step |
|---|---|---|
| Getting the model | `model` is already there | Read it from stdin, as JSON. Stdin is empty if there's no model |
| Getting `--args`, variables and the `working_directory` | `args`, `variables` and `working_directory` are already there | Put them in the step's `args`, such as `"{{args.city}}"`. Without the quotes, `New York` would be two arguments |
| Giving the result | Set `result` | Print it. If it's JSON, the next step gets it as data |
| Printing anything else | Kept out of the result | Goes in the result, so print it to stderr instead |
| Keeping every alphabet | Done for you | Python 3 on Windows needs `-X utf8`, as in `args: -X utf8 old_script.py`. In Python 2, encode any text that you print, such as `print(text.encode("utf-8"))`. What `json.dumps` gives is safe as it is. On Windows, Python 2 also can't read every alphabet from the step's `args`, so give it that text in the model instead |

## `browser`

Does things on a web page, in a browser that you already have. It needs an optional part of PlainSequencer, which adds about 110 MB. To make it, run this from the project's folder:

```
dotnet build PlainSequencer.JitBrowserStep
```

That puts it in a `jit_browser_step` folder next to PlainSequencer, where it's loaded just in time, when a recipe first needs it. Building the whole solution makes it too. To do without it, delete that folder. Everything but `browser` steps still works.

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

The step's result is whatever its actions read, by name, such as `{ "price": "£4.50", "products": [ "small", "large" ] }`.

| Setting | What it does | If left out |
|---|---|---|
| `url` | The page to start at | It's needed |
| `actions` | What to do on the page, in order | It only opens the page |
| `max_wait_seconds` | How long to wait for the page, and for each action. It isn't a template | 30 |
| `is_visible` | `true` shows the browser while it works | It's hidden |
| `save_session` | A name to keep this step's cookies and local storage as, such as to stay signed in | They're forgotten |
| `session` | Starts with what an earlier step kept under this name | It starts signed out |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

Each of the `actions` is one of these. They wait for what they need to be on the page:

| Action | What goes in it | What it does |
|---|---|---|
| `fill` | `selector`, `text` | Replaces what is typed in something. What was typed isn't shown in the progress or diagram, as it could be a password |
| `click` | A selector | Clicks something |
| `select` | `selector`, `options` | Chooses from a dropdown, by the text or the HTML `value` of each option |
| `check` | A selector | Ticks a check box or radio button. Unlike `click`, it doesn't matter how it was before |
| `uncheck` | A selector | Unticks a check box |
| `press` | `selector`, `key` | Presses a key, such as `Enter` or `Control+A` |
| `hover` | A selector | Moves the mouse over something, such as a menu that then opens |
| `drag` | `from`, `to` | Drags one thing on to another. Some websites have their own way of doing this, so it may not work on all of them |
| `wait_for` | A selector | Waits until something can be seen |
| `read` | `selector`, `name` | Reads one thing's text, or what is typed in it. A check box gives `true` or `false`, and a dropdown gives the text of what is chosen. It fails if the selector matches more than one, so use `>> nth=0` for the first |
| `read_all` | `selector`, `name` | Reads a list, which can be used with `is_fan_out` and `fan_out_model`. It waits for the first one, and fails if there are none |
| `screenshot` | A filename | Saves what can be seen of the page as a png, which is also shown in the `--html-file` page and the `.html` graph |

Selectors are CSS, or [any other that Playwright has](https://playwright.dev/dotnet/docs/other-locators), such as `text=Sign in`. For example:

<!-- example: part of browser -->
```yaml
      actions:
        - select: { selector: '#size', options: [ Large ] }
        - check: '#gift-wrap'
        - drag: { from: '#green-tea', to: '#basket' }
        - press: { selector: '#search', key: Enter }
```

`fill` also works for dates, written like `2026-12-31`. Some websites have dropdowns that aren't real ones, where `select` fails. For those, `click` to open it and then `click` the choice.

Later actions in the same step can use what was read, as `{{read.name}}`. This chooses the first option that contains "Large" and can be chosen, whatever else is in the list:

<!-- example: part of browser -->
```yaml
      actions:
        - read: { selector: '#size option:enabled:has-text("Large") >> nth=0', name: size }
        - select: { selector: '#size', options: [ '{{read.size}}' ] }
```

For anything that a selector can't do, read the whole list and use a template. Leave out any blank first choice, such as "Choose...", or `read_all` could stop waiting before the rest are there:

<!-- example: part of browser -->
```yaml
      actions:
        - read_all: { selector: '#size option:enabled:not([value=""])', name: sizes }
        - select: { selector: '#size', options: [ '{{read.sizes | array.last}}' ] }
```

If the template finds nothing, the option is blank, which fails the step.

A dropdown that fills in after another one is chosen works the same way, as each action waits for what it needs:

```yaml
sequence:
  - name: choose a shop
    browser:
      url: https://shop.example/
      actions:
        - select: { selector: '#country', options: [ Italy ] }
        - read: { selector: '#city option:enabled:not([value=""]) >> nth=0', name: city }
        - select: { selector: '#city', options: [ '{{read.city}}' ] }
```

`options` is always a list, because some dropdowns allow more than one. Choosing two in a dropdown that only allows one fails the step.

`{{read.name}}` isn't only for dropdowns. This looks up an order number that is somewhere else on the same page:

```yaml
sequence:
  - name: look up the last order
    browser:
      url: https://shop.example/
      actions:
        - read: { selector: '.order-number >> nth=0', name: order }
        - fill: { selector: '#search', text: '{{read.order}}' }
        - press: { selector: '#search', key: Enter }
        - read: { selector: '#status', name: status }
```

These selectors are often useful:

| To find | Selector |
|---|---|
| Something by its `id` | `'#basket'` |
| Something by the words on it | `'text=Sign in'` |
| A button by the words on it | `'button:has-text("Buy")'` |
| The button in the row for green tea | `'tr:has-text("Green tea") button'` |
| The first or third match | `'.price >> nth=0'` or `'.price >> nth=2'` |
| Every option of a dropdown that can be chosen | `'#size option:enabled'` |
| A field by its label | `'label:has-text("Email") >> input'`, if the label has the field inside it |

Quote selectors, because `#` starts a comment in YAML.

What a step reads is its result, so other kinds of step can use it. This reads a list from a page, then does the rest for each item in it:

```yaml
sequence:
  - name: read the products
    browser:
      url: https://shop.example/
      actions:
        - read: { selector: h1, name: shop }
        - read_all: { selector: '.item b', name: products }
      save:
        filename: products.json
    new_variables:
      - key: shop
        value: '{{this_model.shop}}'
  - name: describe
    is_fan_out: true
    fan_out_model: '{{model.products}}'
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{shop}} sells {{model}}'
```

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

- If the step fails, how the page was is saved in the recipe's `working_directory`, such as `failed 1a2b3c4d search the shop.png`.
- A page with an http status code of 400 or more, such as not found, fails the step.
- It uses Edge on Windows, and Chrome elsewhere. To change that, see [Using another browser](#using-another-browser).
- Pop-ups, downloads and embedded frames aren't supported yet.

### Using another browser

These go at the top of the recipe, and work like Playwright's `channel` and `executablePath`. Use one or the other:

| Setting | What it is |
|---|---|
| `browser_channel` | The name of an installed Edge or Chrome, such as `msedge`, `chrome` or `chrome-beta` |
| `browser_executable_path` | The full path of another browser's program. It has to be based on Chromium, so Firefox and Safari won't work |

Playwright only promises to work with the browsers it supports, so others might not do everything. Opera 142 passed the `browser` step's tests on Windows, where it's usually `C:\Users\<your name>\AppData\Local\Programs\Opera\opera.exe`.

A browser can be somewhere different on each computer, so rather than writing the path in the recipe, you could give it with `--args`:

```yaml
browser_executable_path: '{{args.browser}}'
sequence:
  - name: look at the shop
    browser:
      url: https://shop.example/
      actions:
        - read: { selector: h1, name: heading }
```

```
PlainSequencer --yaml shop.yml --args "browser=C:\Users\paul\AppData\Local\Programs\Opera\opera.exe"
```

Anyone who leaves out `browser=` gets Edge or Chrome as usual, because a blank path is the same as not setting it.

### Signing in as someone different for each item

Items of a fan out each have their own sessions, even with the same name and at the same time. This looks in the basket of each tester in `testers.csv`:

```yaml
  - name: load testers
    load:
      csv: testers.csv
  - name: sign in
    is_fan_out: true
    fan_out_model: '{{csv}}'
    fan_out_max_at_once: 2
    browser:
      url: https://shop.example/sign-in
      actions:
        - fill: { selector: '#user', text: '{{model.user}}' }
        - fill: { selector: '#password', text: '{{model.password}}' }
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

`session` finds the nearest one with that name in the steps that led to it. So to share one sign-in between all of the items, save it in a step before the fan out. An item can't use a session that only another item saved. In the `fail_hole`, it can use the sessions of the step that failed, and of those that led to it.

## `load`

Loads one file into a variable, for any later step to use. With this as `people.csv`:

<!-- example: file people.csv -->
```
name,age
Ann,34
Bob,12
```

This counts the adults:

```yaml
sequence:
  - name: load people
    load:
      csv: people.csv
      variable_name: people
  - name: count the adults
    transform:
      new_model_template: |
        {{adults = 0
          for person in people
            if (person.age | string.to_int) > 17
              adults = adults + 1
            end
          end
          adults}}
```

<!-- example: gives -->
```json
1
```

| Setting | What it does | If left out |
|---|---|---|
| `csv` | A CSV file, as a list with an item for each row. Its first line has the names. Every value is text, even `34` | One of the four is needed |
| `json` | A JSON file, as data | One of the four is needed |
| `text` | A text file. If it has JSON in it then it's data, and otherwise it's text | One of the four is needed |
| `binary` | Any other file, as its bytes | One of the four is needed |
| `variable_name` | What to call the variable. It isn't a template | `csv`, `json`, `text` or `binary`, whichever was loaded |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **Its result** is what it was given, as what it loaded is in the variable. So to fan out what it loaded, use `fan_out_model`, as in `fan_out_model: '{{people}}'`.
- **It fails** if the file isn't there, or if a CSV has two columns with the same name, more values on a line than columns, or a quote in the wrong place.
- **The folder** is the recipe's `working_directory`, unless it's a full path. Files should be UTF-8.

## `check`

Fails unless something is true:

```yaml
sequence:
  - name: get prices
    transform:
      new_model_template: '{ "tea": 3, "cake": 4 }'
  - name: is it cheap
    check:
      pass_template: '{{model.tea + model.cake < 10}}'
      fail_info_template: 'It costs {{model.tea + model.cake}}, which is too much'
```

| Setting | What it does | If left out |
|---|---|---|
| `pass_template` | `true` passes, and `false` fails. Anything else fails too, even blank | It's needed |
| `fail_info_template` | More to say in the error when it fails | Only the `pass_template` is in the error |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **Its result** is what it was given, so the next step has the same model.
- **It fails** if the `pass_template` doesn't give `true`. The steps after it then don't run, unless it has `is_continue_on_failure`.
- **To check several things**, join them with `&&`, or give each a step of its own so that it's clear which one failed.

## `transform`

Makes something new from a template, such as to keep only part of a reply, or to put two things together:

```yaml
sequence:
  - name: a pretend reply
    transform:
      new_model_template: '{ "customer": { "name": "Ann" }, "orders": [ 20, 35 ] }'
  - name: tidy it up
    transform:
      new_model_template: |
        {
          "name": {{model.customer.name | object.to_json}},
          "total": {{model.orders[0] + model.orders[1]}}
        }
```

<!-- example: gives -->
```json
{ "name": "Ann", "total": 55 }
```

| Setting | What it does | If left out |
|---|---|---|
| `new_model_template` | What to make | The result is blank |
| `is_new_model_plain_text` | `true` keeps the result as text, even if it looks like JSON, such as `12` | JSON becomes data |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **Its result** is what it made. If that isn't quite JSON, such as when a comma is missing, then it's text, without an error. See [Putting data into JSON](../README.md#putting-data-into-json).
- **It fails** only if the template does.

## `save`

Saves a file, as a step of its own. Most often it's simpler to put a `save` [inside the step](#saving-a-result) whose result you want. This is for when there isn't one, such as to save what several steps have put together:

```yaml
sequence:
  - name: write a letter
    transform:
      new_model_template: '{ "name": "Ann", "town": "Cork" }'
  - name: save it
    save:
      working_directory: letters
      filename: 'to {{model.name}}.txt'
      content_template: |
        Dear {{model.name}},
        How is {{model.town}}?
```

| Setting | What it does | If left out |
|---|---|---|
| `filename` | The file to save, relative to the recipe's `working_directory` | Nothing is saved, without an error |
| `working_directory` | A folder to put it in, relative to the recipe's `working_directory`. It's made if it isn't there | The recipe's `working_directory` |
| `content_template` | What to save. There's no `{{this_model}}` in it, only `{{model}}` | The model. Data is saved as JSON |
| `is_append` | `true` adds to what this run has already saved in the file. See [Saving to the same file](../README.md#saving-to-the-same-file) | It replaces the file |
| `is_content_binary` | Makes no difference here. To save exact bytes, put the `save` inside the `http` or `load` that has them | |

It can have a `breadcrumb`.

- **Its result** is what it was given, so the next step has the same model.
- **It fails** if the file can't be written, or if [another item of a fan out](../README.md#names-that-items-share) has already saved one with the same name.

## `recipe`

Runs another recipe as one step, then comes back with its result:

```yaml
  - name: sign in
    recipe:
      file: sign-in.yml
      args:
        - key: user
          value: '{{args.user}}'
```

| Setting | What it does | If left out |
|---|---|---|
| `file` | The other recipe, relative to the folder of this one. It isn't a template | It's needed |
| `args` | What the other recipe has as its `args`, as a list of `key` and `value`. They're always text there, and the keys aren't templates | It has no `args` |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **Its result** is the other recipe's result. So a fan out there comes back as one list.
- **It fails** if the other recipe does.
- **The other recipe** starts with this step's model, but doesn't have its variables or the command line's `args`.

[Using other recipes](../README.md#using-other-recipes) has examples, and everything that the two recipes share.

## `fork`

Runs another recipe to its end, then carries on as if it hadn't. It suits something extra, such as a log or a message:

```yaml
  - name: tell the warehouse
    fork:
      file: tell-warehouse.yml
```

| Setting | What it does | If left out |
|---|---|---|
| `file` | The other recipe, relative to the folder of this one. It isn't a template | It's needed |
| `args` | What the other recipe has as its `args`, the same as in a [`recipe`](#recipe) | It has no `args` |

It can have a `breadcrumb`, but no `save`, as it has no result of its own to keep.

- **Its result** is what it was given, so the next step has the same model.
- **It fails** if the other recipe does. The steps after it still run, but the run counts as failed.

See [Going off on another trail](../README.md#going-off-on-another-trail).

## `ask`

Waits for a person to answer a question, such as for a check that only they can do. Try this one in a console:

```yaml
# look.yml
sequence:
  - name: look at the shop
    ask:
      question: Does the shop's front page look right?
      choices: [Yes, No, Not sure]
  - name: it looks right
    check:
      pass_template: '{{model == "Yes"}}'
```

```
PlainSequencer --yaml look.yml
PlainSequencer --yaml look.yml --live 8080
```

With `--live` it's asked in the web page too, at the top. It's one question in both places, and **the first answer is used**. The other place then says what was answered, and where.

| Setting | What it does | If left out |
|---|---|---|
| `question` | What to ask | It's needed |
| `choices` | What the answer can be, as a list. They're buttons in the web page. In the console, type a choice's number or name | The answer can be any text, apart from blank |
| `text` | More to show with the question, such as a table or an API's reply. See [Asking about some text](#asking-about-some-text) | No text |
| `picture` | The filename of an image to show with the question, or a list of them. They're relative to the recipe's `working_directory` | No picture |
| `default_answer` | The answer if nobody gives one. In the console, pressing only Enter gives it too | The step fails if nobody answers |
| `max_wait_seconds` | How long to wait for an answer, from when it's shown | It waits for as long as it takes |

It can have a [`save` and `saves`](#saving-a-result), and a `breadcrumb`.

- **The result is the answer**, which is always text. So `{{model == "Yes"}}` works in the next step's `check` or `skip_if`. To keep it for later, use `new_variables` with `{{this_model}}`.
- **It doesn't pass on what it was given.** If later steps need that, keep it in the `ask`'s own `new_variables`, where `{{model}}` is still what it was given.
- **The answer is in the pictures**, along with the question and where it was answered. So don't ask for passwords.
- **Choices can come from data**, such as `choices: '{{model.names}}'`. They have to be text or numbers. If any are whole numbers then the console doesn't number them, as it wouldn't be clear which was meant.

### Asking about a picture

The web page shows the picture itself, and the console only shows its full path:

```yaml
working_directory: 'shop-check/{{run_id}}'
sequence:
  - name: open the shop
    browser:
      url: https://shop.example/
      actions:
        - screenshot: shop.png
  - name: look at it
    ask:
      question: Does this look right?
      choices: [Yes, No]
      picture: shop.png
```

A picture that is missing, or isn't an image, has a note in its place. It never fails the step.

### Asking about some text

A `question` can have several lines, but anything long is better in `text`. In the web page it's in a box that scrolls, below the buttons. In the console it's above the choices. Its columns line up in both:

```yaml
  - name: check the order
    ask:
      question: Does this order add up?
      choices: [Yes, No]
      text: |
        Customer: {{model.customer}}

        {{for item in model.items}}{{item.name | string.pad_right 20}}{{item.price | string.pad_left 6}}
        {{end}}{{"Total" | string.pad_right 20}}{{model.total | string.pad_left 6}}
```

`text: '{{model}}'` by itself lays out all of the data as JSON. It can be used with a `picture` too, such as to compare an API's reply with a web page.

### Where it can ask

| Place | When it's used |
|---|---|
| The `--live` page | Always, if there is one. The page of [another recipe's run](../README.md#watching-a-run-as-it-happens) has every question too |
| The console | Unless it's needed for something else. That's with `--quiet`, `--progress-file`, `--stdin`, `--stdin-model` or `--args-file stdin`, or if its input or output is a file or another program |

If that leaves nowhere, such as in a build, the recipe stops before any of it runs, rather than wait for ever:

```
'look at the shop' can't ask a question, because there's nowhere to ask it. The console can't be used because its input isn't a keyboard, and there is no --live page. Use --live, or give the step a default_answer
```

There are two ways to use the same recipe in a build:

- Give the step a `default_answer`. With nowhere to ask, it's used straight away.
- Skip the step, with `skip_if: '{{args.is_build}}'` and `--args is_build=true`. A step with a `skip_if` is only checked for somewhere to ask when it runs. The next step gets the model that this one was given, instead of an answer, so a `check` of the answer needs the same `skip_if`.

With `--live`, there's always somewhere to ask, even if nobody is looking at the page. So if nobody might be there, set a `max_wait_seconds` as well:

```yaml
  - name: look at it
    ask:
      question: Does this look right?
      choices: [Yes, No, Nobody looked]
      default_answer: Nobody looked
      max_wait_seconds: 300
```

### Asking about each item

In a fan out, each question says which item it's for, such as `[2 of 3] look at it`. Usually they're asked one after another. With [`fan_out_max_at_once`](../README.md#several-items-at-the-same-time), the web page shows several at once, and the console still asks one at a time. The time to answer starts once a question is shown, so waiting for its turn in the console doesn't count.

### Asking again

To ask until the answer will do, use [`repeat_until`](../README.md#repeating-a-step):

```yaml
  - name: how many
    repeat_until: '{{this_model | string.to_int > 0}}'
    ask:
      question: 'How many orders should it make?{{if repeat_no > 1}} It has to be a number above 0{{end}}'
```

## The fail hole

A `fail_hole` goes at the top of a recipe, beside its `sequence`, and says what to do about any step that fails. This one fails on purpose, and saves why in `failed is it open.txt`:

<!-- example: fails -->
```yaml
sequence:
  - name: is it open
    check:
      pass_template: 'false'
      fail_info_template: The shop is shut
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: save fail
      save:
        filename: 'failed {{model.step.name}}.txt'
        content_template: '{{model.step.fail_message}}'
```

| Setting | What it does | If left out |
|---|---|---|
| `is_fail_to_sequence` | `true` runs the steps of its `sequence` for each step that fails | It's a [mistake](../README.md#mistakes-in-recipes) if there are any steps, which stops the recipe before it starts. `false` turns them off |
| `sequence` | The steps to run | Only the error is written |
| `stderr_template` | What to write to stderr for each step that fails. It has the same things as the failed step's templates, such as `{{step.name}}` and `{{step.fail_message}}` | A diagram of the steps that led to the fail |
| `is_silent_on_stderr` | `true` doesn't write the `stderr_template`, or the result of the `sequence` | They're written |

- **The first step's model** is everything that the failed step's templates could use. So the failed step is `{{model.step}}`, and what it was given is `{{model.model}}`.
- **The result** of its steps goes to stderr. It's never part of the run's result.
- **A fail inside it** only writes an error, and doesn't start the fail hole again.
- **Retries come first.** Only the last try of a step counts as a fail.

[When a step fails](../README.md#when-a-step-fails) has more about fails.
