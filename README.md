# PlainSequencer

Performs a sequence of http actions, and/or command line actions, etc, then plots a sequence diagram notation of its journey:

![](TestsClosed/FansOutThree_ExpectSuccess.png?raw=true)

The last swimlane called 'Result' is the console output at the end. It is json as text.

A sequence step can be a command line action, and for these the sequence step's previous model is passed as input through the command program's stdin, as well as your own templated parameters. Then what the command line program outputs to stdout becomes the input to the next sequence step.

This is done with Scriban templating, having Scriban templates in the sequence definition.

The sequence can either fan-out with arrays or pass the array as one whole thing. It can read from csv and json files, transform data using dynamic types with more templating, and it can also perform validation checks.

![](TestsClosed/FourSequences_Get_Load_Transform_Check%20-%20Diagnostic.png?raw=true)

That one has full diagnostics turned on, here's the same journey but without diagnostics:

![](TestsClosed/FourSequences_Get_Load_Transform_Check.png)

Mostly though, I use this tool to chain two or three http requests together, sometimes starting with a csv file. But csv files can be loaded on route to be transformed with an http's response.

The first journey in this readme was a success path, but here's the first journey again but shown when things go wrong. This will exit with an error code on the console but still output what it can to stdout:

![](TestsClosed/FansOutThree_ExpectedFailForOne%20outputDespiteErrors=True.png)

The same but with error console output turned off. It will still exit with an error code but not output anything to stdout:

![](TestsClosed/FansOutThree_ExpectedFailForOne%20outputDespiteErrors=False.png)

HTTP responses can be saved to file for later post-mortum.

## Building it

It needs the .NET 10 SDK or newer. From the project's folder:

```
dotnet build PlainSequencer.sln
```

The program is then in `PlainSequencer/bin/Debug/net10.0`. Building the solution includes the optional part for `browser` steps. To leave that out, build only `PlainSequencer`.

Some kinds of step need something else installed: `python` steps need [Python](#python), and `browser` steps need [Edge or Chrome](#web-browser), or [another browser based on Chromium](#using-another-browser).

## Running a recipe

A recipe is a YAML or JSON file of steps to run, which other tools might call a script. Give PlainSequencer the file, or use `--stdin` to read the recipe itself from stdin, in either format:

```
PlainSequencer --yaml recipe.yml
PlainSequencer --json recipe.json
make-a-recipe | PlainSequencer --stdin
```

Each step gets the last one's result as its `{{model}}`:

```yaml
name: hello
sequence:
  - name: make a list
    transform:
      new_model_template: '[ "Ann", "Bob" ]'
  - name: greet
    is_fan_out: true
    transform:
      is_new_model_plain_text: true
      new_model_template: 'Hello {{model}}'
```

Give a recipe values with `--args`, and use them as `{{args.name}}`. This is the way to pass passwords and keys too, rather than writing them in the recipe:

```
PlainSequencer --yaml recipe.yml --args city=Rome api_key=abc123
```

If there are a lot of them, put them [in a file](#values-from-a-file) and use `--args-file settings.txt`.

Use `--stdin-model` to give the first step its `{{model}}` from another program instead. JSON is loaded as data, and anything else is text:

```
get-customers | PlainSequencer --yaml recipe.yml --stdin-model
```

If that's a list, the first step can use `is_fan_out: true` to run once for each item. Without `--stdin-model`, stdin is ignored and the first step has no model. It can't be used with `--stdin`, because that reads the recipe, or with `--args-file stdin`.

For example, if `people.json` has `[ { "name": "Ann" }, { "name": "Bob" } ]`, this greets both of them:

```yaml
sequence:
  - name: greet
    is_fan_out: true
    transform:
      is_new_model_plain_text: true
      new_model_template: 'Hello {{model.name}}'
```

```
cat people.json | PlainSequencer --yaml greet.yml --stdin-model --quiet
```

If the list is inside something else, such as `{ "people": [...] }`, add `fan_out_model: '{{model.people}}'`.

### Values from a file

`--args-file` reads more `--args` from a file, with one on each line:

```
# settings.txt, for the test server
city=Rome
url=http://localhost:8080/search?a=1,b=2
greeting=Hello, and welcome
```

```
PlainSequencer --yaml recipe.yml --args-file settings.txt
```

They're used in the same way, such as `{{args.city}}`. Everything after the first `=` is the value, so it can have any of `,`, `|`, `:` and `=` in it. Blank lines and those starting with `#` are ignored.

A file with only one line can have all of them on it, separated by `,`, `|` or `:`:

```
city=Rome, url=http://localhost:8080, units=celsius
```

- A separator only counts when another `name=` comes straight after it. That's why the colons in the `url` are left alone.
- The first one that counts is the separator for the whole line, so the other two can be in the values.
- If a value has something in it that looks like the next one, put quotes around it, as in `filter="a=1,b=2",city=Rome`.

Spaces around names and values are ignored. So are `"` or `'` quotes around a whole value, which keep any spaces inside them.

To change one of them for a single run, add `--args`, which always win over those in a file:

```
PlainSequencer --yaml recipe.yml --args-file settings.txt --args city=Paris
```

There can be several files, such as `--args-file common.txt test-server.txt`. If a name is in more than one, the last file wins.

Use `stdin` in place of a file, or `-`, to get them from another program, written in the same way:

```
echo city=Rome,units=celsius | PlainSequencer --yaml recipe.yml --args-file stdin
```

On Linux, `env | PlainSequencer --yaml recipe.yml --args-file stdin` gives a recipe all of the environment variables, as long as none of them have a new line in their value.

Anything without an `=` in a file or in `--args`, a name that's there twice, or a file that doesn't exist, is an error. Passwords and keys are [hidden](#the-run-as-a-web-page) wherever they came from, but remember to keep a file of them out of source control.

### Exit codes

| Code | Means |
|---|---|
| 0 | Every step succeeded |
| 1 | A step failed, or the recipe couldn't be loaded or has a [mistake](#mistakes-in-recipes), so none of it ran. With [`--check-recipe`](#checking-a-recipe-without-running-it), only these mistakes do |
| 2 | An option is wrong, or something went wrong outside of the steps, such as in the recipe's own `stderr_template` |
| 130 | The run was [stopped partway](#stopping-a-run), such as with Ctrl+C |

## Kinds of step

Each step has a `name`, and one of these:

| Kind | What it does | Its result |
|---|---|---|
| `http` | Makes an http request | The reply |
| `run` | Runs a program, which gets the model through stdin | What the program writes to stdout |
| `python` | Runs some [Python](#python) | What the Python sets `result` to |
| `browser` | Does things on a [web page](#web-browser) | What it read from the page, by name |
| `load` | Loads one `csv`, `json`, `text` or `binary` file into a variable, named after which of those it is or its `variable_name` | What it was given |
| `check` | Fails unless its `pass_template` is `true` | What it was given |
| `transform` | Makes something new from a template | What it made |
| `save` | Saves a file | What it was given |
| `recipe` | Runs [another recipe](#using-other-recipes), then comes back | The other recipe's result |
| `fork` | Runs [another recipe](#going-off-on-another-trail) to its end, then carries on | What it was given |
| `ask` | Waits for a person to [answer a question](#asking-a-question) | The answer, as text |

If a result is JSON, it becomes data, so later templates can use parts of it, such as `{{model.price}}`.

Any kind of step can also have an icon and titles for the pictures of the run, or be left out of them. See [Choosing what the pictures show](#choosing-what-the-pictures-show). To only run a step some of the time, see [Skipping a step](#skipping-a-step), and to run it until something is true, see [Repeating a step](#repeating-a-step).

## What templates can use

Most settings are [Scriban](https://github.com/scriban/scriban) templates. These are the most useful things in them:

| Name | What it is |
|---|---|
| `model` | What the step was given, which is the previous step's result |
| `this_model` | The step's own result. Only in its `new_variables`, `display_image`, saves, and [`repeat_until` and `repeat_model`](#repeating-a-step), as there isn't one before that |
| `args` | The command line's `--args`, such as `{{args.city}}`, and any [from a file](#values-from-a-file) or stdin |
| Any variable | From the `new_variables` and loads of earlier steps, such as `{{csv}}` or `{{place.latitude}}` |
| `read` | What earlier actions in the same `browser` step read. Only in its actions and saves |
| `response` | The http response, such as `{{response.status}}`. Only in an `http` step, in the same places as `this_model` |
| `run_id` | The recipe's `run_id`, or 8 random letters and numbers |
| `fan_out_no` | Which item this is, in the step that fans out and every step after it, such as `3`, or `2-1` for the first item inside the second. It's blank without a fan out. See [Telling items apart](#telling-items-apart) |
| `peer_index` | Which item this is as a number, starting at 1. Only in the step that fans out, and 0 in any other |
| `unique_no` | This step's own number, which no other step in the run has. Each item of a fan out has its own, and retries keep the same one. The numbers can have gaps |
| `is_windows` | Whether this computer runs Windows. See [Commands for both Windows and Linux](#commands-for-both-windows-and-linux) |
| `start_directory`, `working_directory`, `command_directory` | See [Settings for longer sequences](#settings-for-longer-sequences) |

### Putting data into JSON

An object or a list is written as JSON, so it can go straight into the `body` of an `http` step, or any other JSON:

```yaml
body: '{ "customer": {{model}}, "tags": {{model.tags}} }'
```

Text, numbers, and true or false are written just as they are, so that they can be part of something else, such as a url. So put quotes around text, as in any other JSON:

```yaml
body: '{ "id": {{model.id}}, "name": "{{model.name}}" }'
```

If the text could have a `"`, a `\` or a new line in it, such as something that a person typed, use `object.to_json` instead. It adds the quotes, and escapes what's inside them:

```yaml
body: '{ "id": {{model.id}}, "comment": {{model.comment | object.to_json}} }'
```

`object.to_json` works on anything, so it also suits something that could be null, which is blank without it.

### What each setting can use

Most settings can use the same things, called "the usual" here. Expand the lists below for everything in them.

| Settings | What they can use |
|---|---|
| Most text settings in a step, such as `url`, `args`, `new_model_template`, `pass_template` or `skip_if` | The usual |
| `new_variables`, and a save inside another kind of step | The usual, and `this_model` |
| `display_image` | The usual, and `this_model`, which is blank if the step failed without a result |
| `repeat_until` and `repeat_model` | The usual, and `this_model`, which is the result of the go that has just ended |
| Any of the three above, in an `http` step | The usual, `this_model` and `response` |
| A `browser` step's actions | The usual, and `read` |
| A save inside a `browser` step | The usual, `this_model` and `read` |
| A `breadcrumb` | The usual, with the step's own settings filled in |
| `start_breadcrumb`, `success_breadcrumb`, `fail_breadcrumb`, `skip_breadcrumb`, `display_title` and `display_model_title` | The same as a `breadcrumb`, and the `breadcrumb` itself |
| `fan_out_model` | The usual, but from before the fan out, so `model` is the whole list |
| `python_exec`, `browser_channel` and `browser_executable_path`, at the top of the recipe | The usual, from the step that uses them |
| `name`, `run_id`, `working_directory` and `command_directory`, at the top of the recipe | Only a few things, as no step has started yet |
| `stderr_template`, in the `fail_hole` | The usual, from the step that failed |

<details>
<summary><b>The usual:</b> everything that most settings can use</summary>

| Name | What it is |
|---|---|
| `model` | What the step was given. In the first step of the `fail_hole`, it's all of this list, as the failed step had it |
| `args` | The command line's `--args`, such as `{{args.city}}`, and any [from a file](#values-from-a-file) or stdin. One that wasn't given is blank |
| Any variable | From the `new_variables` and loads of earlier steps. It [can't have the same name](#mistakes-in-recipes) as anything else that templates have |
| `now` | The date and time |
| `run_id` | The recipe's `run_id`, or 8 random letters and numbers |
| `is_windows` | Whether this computer runs Windows |
| `start_directory` | The folder PlainSequencer was started in |
| `working_directory` | The recipe's `working_directory` as a full path, or blank if it doesn't have one |
| `command_directory` | The folder that commands run in, as a full path |
| `fan_out_no` | Which item this is, in every step after a fan out too, such as `2-1`. Blank without a fan out |
| `peer_index` | Which item this is as a number, only in the step that fans out. 0 in any other |
| `repeat_no` | Which go this is as a number, in a step that [repeats](#repeating-a-step), and in any recipe that it runs. 0 in any other |
| `unique_no` | This step's own number |
| `settings` | This step's settings, as they are in the recipe, such as `{{settings.name}}` |
| `step` | What happened in this step, such as `.model`, `.started`, `.fail_message`, `.is_skipped`, and `.action_result` once it has one. Also its place in the run, such as `.name`, `.peer_index`, `.peer_count` and `.parent` |
| `prev_settings`, `prev_step` | The same two for the step before |
| `next_settings` | The settings of the steps after this one, as a list |
| `command_args` | The command line's options: `.yaml_file`, `.json_file`, `.is_std_in`, `.is_std_in_model`, `.direct`, `.args`, `.hide`, `.is_quiet`, `.is_verbose`, `.progress_file`, `.is_errors_to_std_out`, `.is_no_expandable`, `.html_file`, `.graph_files` and `.is_draw_recipe` |

In a `fan_out_model` there's no item yet, so `peer_index` is 0, `fan_out_no` is from any earlier fan out, and `unique_no` is the fan out's own, which none of its items has.

</details>

<details>
<summary><b><code>this_model</code>, <code>response</code> and <code>read</code>:</b> what some settings have as well</summary>

| Name | What it is |
|---|---|
| `this_model` | The step's own result, which the next step gets as its `model`. A `save` that is a step of its own doesn't have it, and saves its `model` |
| `response.status` | A number, such as `200` or `404` |
| `response.status_code` | The same in words, such as `OK` or `NotFound` |
| `response.reason_phrase` | The words the server sent with the status |
| `response.is_success_status_code` | True or false |
| `response.headers` | The reply's headers, with their names in lower case, such as `{{response.headers.location}}`. One with a `-` needs brackets, as in `{{response.headers["retry-after"]}}` |
| `response.content_length` | The size of the reply |
| `response.content` | The same as `this_model` |
| `response.request_message` | What was sent, such as `{{response.request_message.request_uri}}` |
| `read` | What earlier actions in the same `browser` step read, by name, such as `{{read.price}}` |

</details>

<details>
<summary><b>Breadcrumbs and titles:</b> how they differ</summary>

They have the usual, with these differences:

- `settings` has the step's settings filled in, so `{{settings.http.url}}` is the real address instead of its template.
- `breadcrumb` is which item of a fan out this is, then the step's own `breadcrumb`. That one can't use itself.
- There's no `this_model`, but `success_breadcrumb` can show the result with `{{step.action_result}}`. Titles can't, as they're filled in when the step starts.
- A mistake never fails the step. The default is used instead, without an error.

</details>

<details>
<summary><b>The name, run ID and folders at the top of the recipe:</b> the few things they can use</summary>

`name`, `run_id`, `working_directory` and `command_directory` can use `args`, `command_args`, `start_directory`, `is_windows` and `now`. The name and the two folders can use `run_id` too, and `command_directory` can use `working_directory`.

</details>

<details>
<summary><b>Not templates:</b> settings that are used just as they're written</summary>

- Names: a step's `name`, a load's `variable_name`, and the names of `read` values.
- `display_icon`.
- The `code` of a `python` step, and the contents of its `file`. They get their values [as data](#python) instead.
- Numbers, true or false settings, and `retry_type`.

</details>

## Console output

By default, stdout has the progress, then the sequence diagram notation of a successful run, then the result. Stderr only has errors, including the diagrams of what failed.

To pipe the result into another program, use `--quiet` to leave out the progress and diagram, or `--progress-file progress.txt` to put them in a file. Stdout then only has the result:

```
PlainSequencer --yaml recipe.yml --quiet | jq .
```

The progress is a line when each step starts and finishes, or only one if it's [skipped](#skipping-a-step). Add `--verbose` to also see what each step does in between, such as the data it was given and what it made of it. These details go wherever the progress goes, so `--verbose --progress-file progress.txt` puts everything in the file, and `--quiet` hides them too. The diagram has them either way.

Use `--errors-to-stdout` to send errors to stdout instead of stderr.

When output goes to a file or another program, it's UTF-8. Windows PowerShell expects an older encoding, so if letters such as `é` come out wrong there, run `[Console]::OutputEncoding = [Text.Encoding]::UTF8` first.

The progress has a line when each step starts, and another when it succeeds or fails. They have the run ID, which item it is if the steps have fanned out, then the step's `breadcrumb`:

```
3f9a1c07 - [2 of 3] get cat fact https://catfact.ninja/fact - Started
3f9a1c07 - [2 of 3] get cat fact https://catfact.ninja/fact - Success
```

`breadcrumb` is a template that goes inside the step's `http`, `run`, `load`, `check`, `transform`, `save`, `python`, `browser` or `ask` section. By default it's the step's name, along with the url, program or file it uses. To change the whole line, set `start_breadcrumb`, `success_breadcrumb`, `fail_breadcrumb` or `skip_breadcrumb` on the step itself, where `{{breadcrumb}}` is the item and the step's own breadcrumb:

```yaml
  - name: get pokemon
    fail_breadcrumb: '{{run_id}} - {{breadcrumb}} - Failed: {{step.fail_message}}'
    http:
      breadcrumb: 'look up pokemon number {{model.pokemon_id}}'
      method: get
      url: https://pokeapi.co/api/v2/pokemon-form/{{model.pokemon_id}}
```

The run ID is the recipe's `run_id`. Without one, each run gets a new one of 8 random letters and numbers. To choose it on the command line, use `--args`:

```yaml
run_id: '{{args.run}}'
```

Then `--args run=nightly-42` makes the run ID `nightly-42`. If `run` isn't given, or is blank, the run gets a random one as usual.

The recipe's `name` is the title of the diagram, web page and graph. It can be a template too, such as to say what was tested:

```yaml
name: 'Smoke test of {{args.environment}}'
```

The diagrams use SequenceDiagram.org's `expandable` groups. Each arrow has a short title, with all of its data in a group below, and each step's notes are in a group too. They all start collapsed, so click one to open it. Use `--no-expandable` to leave the groups out, for other tools that can't read them. The arrows then have all of their data on them. It covers the diagrams of what failed too, unless the recipe has its own `stderr_template`.


## The run as a web page

Use `--html-file` to also write the run as a web page, whether or not it succeeds:

```
PlainSequencer --yaml recipe.yml --html-file run.html
```

It draws the run as a railway line. Each step is a stop, which opens to show what it was given, what it did and its result. A fan out splits into a line for each item, and the result is at the end. It also has things that the diagram doesn't, such as how long each step took, and why each try failed before a retry. It's a single file that needs nothing else, and the other output stays the same.

Images are shown as images. That covers what an `http` step downloads, what `load` reads as `binary`, and any SVG that a step makes. They are recognised by what's in them, so the filename and content type don't matter. PNG, JPEG, GIF, WebP, AVIF, BMP and SVG all work, in this page, the [`.html` graph](#the-run-as-a-graph) and the `--live` page. Each image is part of the page, so one of over 5 MB is only a note instead. Any other binary data is a note too, such as a zip file, and the diagrams have that note for images as well. This doesn't change what the recipe's own templates are given.

**Check it before you share it.** The page has all of the run's data. It hides the values of any `--args`, including those from `--args-file`, with names ending in `key`, `token`, `secret`, `password`, `pwd`, `auth` or `credentials`, and you can name others with `--hide`:

```
PlainSequencer --yaml recipe.yml --args api_key=abc123 user=paul --html-file run.html --hide user
```

It can't hide secrets that are written in the recipe itself, or that come from a reply, such as a token from logging in. Nor can it hide anything in a screenshot or other image, apart from the text of an SVG.

Only the web pages and graphs hide secrets. The console output doesn't, including its progress, sequence diagram and errors, so check that before you share it too.

The page is most use when something fails, as you can open the step that failed and see everything it had. In a scheduled run or a build, keep the page along with the exit code, and nobody needs to run it again to see why.

## The run as a graph

Use `--graph-file` to also write the run as a graph, whether or not it succeeds. The end of the filename is its format, and you can give several:

```
PlainSequencer --yaml recipe.yml --graph-file run.html
PlainSequencer --yaml recipe.yml --graph-file run.dot run.svg run.png
```

| Ending | What it is | What it needs |
|---|---|---|
| `.html` | An interactive web page, to open in any browser | Nothing |
| `.svg` | An image that stays sharp at any size | Graphviz, Edge or Chrome |
| `.png` | An image that can be used anywhere | Graphviz, Edge or Chrome |
| `.dot` or `.gv` | DOT notation, which many editors and wikis can draw | Nothing |

It's an overview of the run's shape. Each step is a box with its name, its kind, how long it took and how many tries it needed. The arrows have a short title of the data that went along them. A fan out splits into a branch for each item, and they meet again at the result. Steps that were [skipped](#skipping-a-step) are grey and dashed. Steps that failed are red and say why, with a dashed arrow to the steps that the fail hole ran for them.

Data and errors are cut short to fit. In the `.html` page, click a step to see all of them: what it was given, what it did, its result, and why it failed. Drag to move around, and scroll to zoom. Tab and Enter work too.

The page is one file that needs nothing else, so it works offline and you can send it to someone. It draws the graph itself when it's opened, so even a computer with no screen or browser can write it. That makes each page about 1 MB. For the same details as a line of steps, use `--html-file`. You can write both in the same run.

Secrets are hidden in the same way, including any named with `--hide`, but **check it before you share it** too.

Images are drawn by [Graphviz](https://graphviz.org) if its `dot` program is in the path. Otherwise an installed Edge or Chrome draws them, with a small copy of Graphviz that comes with PlainSequencer. The two can look slightly different. On Windows there is usually nothing to install. On a computer without a browser, such as a server or a Raspberry Pi, install Graphviz:

```
sudo apt install graphviz
```

If there is nothing to draw an image with, that's an error before the recipe runs. If the drawing itself goes wrong, the recipe has already run, so its result is still there, but the exit code is 1.

## Drawing a recipe without running it

Use `--draw-recipe` to see what a recipe does before running it:

```
PlainSequencer --yaml recipe.yml --draw-recipe
PlainSequencer --yaml recipe.yml --draw-recipe --html-file shape.html --graph-file shape.svg
```

It loads and checks the recipe, including any [others that it uses](#using-other-recipes), then draws it. None of its steps run, so nothing is requested, started or saved, apart from the pictures. The output is a sequence diagram, and `--html-file` and `--graph-file` work as usual.

This is most of the output for [`parties.yml`](#a-recipe-for-each-item), to paste into [SequenceDiagram.org](https://sequencediagram.org):

```
note over list the parties:transform
loop for each of {{model}}
list the parties->invite people to each:
note over invite people to each:recipe party-guests.yml, 1 step
end
invite people to each->Result:
```

There's no data yet, so the pictures say what the recipe does instead:

- A step that fans out is there once, with where its list comes from, such as `for each of {{model.places}}`.
- A step with a [`skip_if`](#skipping-a-step) has its condition, such as `skipped if {{model.total == 0}}`. So does one with a [`repeat_until`](#repeating-a-step), such as `repeated until {{this_model.is_ready}}`.
- A step has its `name`, as its `display_title` could need data.
- Opening a step shows its settings, as they are in the recipe. What a `browser` step types is only shown if it's a template, such as `{{args.password}}`, but any other secrets that are written in the recipe are there to see.
- The `fail_hole` is in a group of its own.

The recipe's mistakes are found, and make the exit code 1. Mistakes inside templates aren't, as those need a run. It can't be used with `--live`, as there's nothing to watch.

To only find its mistakes, or to get hints too, use [`--check-recipe`](#checking-a-recipe-without-running-it) instead.

## Checking a recipe without running it

Use `--check-recipe` to look for anything wrong with a recipe before running it:

```
PlainSequencer --yaml recipe.yml --check-recipe
```

It finds the same [mistakes](#mistakes-in-recipes) as a run does before its first step, including those in any [other recipes](#using-other-recipes) that it uses. None of its steps run. Then it gives hints, for what works but might not be meant:

```
No mistakes found. Only running the recipe can show whether it works
Hints, for what might not be meant:
  'get people' uses this_model in http.url, which doesn't have it, so it's always blank there
  'tell the team' has an http body but no method, so it's sent as a get. To send it as a post, add method: post
```

There are hints for:

- A name that nothing in the recipe has, such as `{{modle}}`.
- A name that its setting [never has](#what-each-setting-can-use), such as `{{this_model}}` in a `url`.
- A template with a brace missing at the start, such as `{model.name}}`.
- A mistake in a breadcrumb, [title](#choosing-what-the-pictures-show) or `display_image`.
- `is_fan_out: false` beside `fan_out_model` or `fan_out_max_at_once`.
- A [`repeat_until`](#repeating-a-step) that only uses `model`, so its answer never changes, or a `transform` that gives the same result every go.
- An `http` step with a `body`, `body_file` or `form`, but no `method`.
- A variable with the same name as something of Scriban's own, such as `date`.
- Another recipe that uses `{{args.city}}`, when its step [doesn't give it](#what-the-other-recipe-gets) a `city`. There's no hint if it copes without one, as in `{{args.city ?? 'Rome'}}` or `{{if args.city}}`.

Mistakes go to stderr and make the exit code 1. Hints go to stdout and never change the exit code, so they can't fail a build.

Finding nothing doesn't mean that the recipe works. It can't find a typo inside data, such as `{{model.nmae}}`, as that depends on real replies. It also doesn't look at whether files to load are there, whether an `--args` is missing, or whether Python or a browser is installed. If the recipe's `name` or `run_id` can't be filled in without some `--args`, give those too.

It can't be used with `--draw-recipe`, `--live`, `--html-file` or `--graph-file`. A `--progress-file` is left as it was.

## Watching a run as it happens

Use `--live` with a port to watch the graph grow while the recipe runs:

```
PlainSequencer --yaml recipe.yml --live 8080
```

It opens a page in your browser, and the run starts once the page is ready, or after 10 seconds without it. Steps are amber while they're running, with a dashed border while they wait to retry. If one [asks a question](#asking-a-question), you can answer it at the top of the page. Click one to see what it has done so far. It's the same page as `--graph-file run.html`, so moving around works in the same way.

A step that runs [another recipe](#using-other-recipes) has a link, which opens a page to watch that recipe's own graph. When it ends, the link is replaced by the finished run.

When the run ends, the page keeps the finished graph for as long as it's open. It came from the run, so refreshing it then won't work. To keep a copy, use `--graph-file run.html` as well.

You can close the page at any time, and the run carries on. Apart from [answering questions](#asking-a-question), nothing in it can change the run. The result and the exit code are the same as without it.

| Option | What it does |
|---|---|
| `--live 8080` | Makes up an address on that port with a random code in it, such as `http://localhost:8080/3f9a1c07b2d4e6f8` |
| `--live http://localhost:8080/my-run` | Uses that address, so you know it beforehand |
| `--live-no-open` | Doesn't open the browser, and starts the run straight away. A page that you open later catches up |

The address is shown with the progress. `--quiet` hides that, so to use it with `--live-no-open`, give a whole address or a `--progress-file`.

Only the computer that's running the recipe can see the page. To watch from another one, such as for a Raspberry Pi without a screen, forward the same port with `ssh`:

```
ssh -L 8080:localhost:8080 pi@raspberrypi
PlainSequencer --yaml recipe.yml --live http://localhost:8080/my-run --live-no-open
```

Then open `http://localhost:8080/my-run` on your own computer while it runs.

Secrets are hidden in the same way as on the other pages, including any named with `--hide`. An address that you choose is easier to guess than a random one, for other programs and people using the same computer. Anything that can open the page can also answer its questions.

A graph of more than 200 steps is redrawn without an animation. One with hundreds of items is very wide, so zoom in to read it.

If the port is already in use, or the address isn't for `localhost`, that's an error before the recipe runs.

## Stopping a run

Press Ctrl+C to stop a run partway. Closing the window does the same, and so does `kill` on Linux.

Nothing else starts after that. A program that a `run` or `python` step is running is ended, along with everything it started. Requests, questions and waits are given up, and browsers are closed. The `--html-file` and `--graph-file` then have what happened so far, and say that the run was stopped.

Stopping isn't a fail, so the `fail_hole` doesn't run. There is no result, and the exit code is 130. Press Ctrl+C again to quit at once, without waiting for any of this.

If PlainSequencer is killed instead, such as by Task Manager, or the computer loses its power, it can't write anything. The files then say "This run didn't finish", as they do while a run is still going on. An `.svg` or `.png` is empty.

### Finding a program that was left behind

On Windows, killing PlainSequencer ends the program that a `run` or `python` step is running too. On Linux it's left running. So the progress has the process id of PlainSequencer, and of each program that it starts for a step:

```
PlainSequencer is process 20888
3f9a1c07 - tidy up sh - Started
3f9a1c07 - tidy up - Running sh as process 20903
```

To end one of those, and whatever it started, use its number:

| On | Command |
|---|---|
| Windows | `taskkill /pid 20903 /t /f` |
| Linux | `pkill -P 20903; kill 20903` |

`--quiet` hides the process ids, so use `--progress-file progress.txt` if you might need them.

A program that finishes by itself can leave something running on purpose, such as a server for the rest of the recipe. That's left alone.

## Choosing what the pictures show

These settings change how a step looks in the sequence diagram, the web page, the graph and `--live`. They go on the step itself, and nothing else about the run changes:

| Setting | What it does |
|---|---|
| `display_icon` | An emoji to go before the step's name |
| `display_title` | A template for what to call the step, instead of its `name`. Each item of a fan out can have its own |
| `display_model_title` | A template for the text on the arrow into the step. If the step fans out, the web page also calls each item this |
| `display_image` | A template for the filename of an [image to show](#showing-an-image-from-a-file) in the step's details, or a list of them. Only for the web pages |
| `is_display_off` | `true` leaves the step out, and joins up the arrows around it |

```yaml
  - name: get the weather
    display_icon: 🌍
    display_title: 'weather in {{model.city}}'
    display_model_title: '{{model.city}}, {{model.country}}'
    http:
      method: get
      url: https://example.com/weather/{{model.city}}

  - name: tidy up
    is_display_off: true
    transform:
      new_model_template: '{ "temperature": {{model.current.temperature}} }'
```

The titles can use the same things as a `breadcrumb`. They're filled in as the step starts, so they can't use its result. A title that is blank or has a mistake in it is ignored, and never fails the step.

In the sequence diagram, every item of a fan out shares one line for each step, so that line keeps the step's `name`. Its `display_title` is on the step's notes instead. With `--no-expandable`, and in the diagrams of what failed, the arrows have all of their data, so `display_model_title` isn't used.

A step with `is_display_off` still runs, and is still counted, such as "after 34 steps, 12 not drawn". If it fails, it's drawn anyway. It suits small steps that only tidy up data. It can't be used with `is_fan_out`, as that is where the picture splits.

Choose emojis that are in colour by default, such as 🌍 📖 🔍 ✅ 🏺. Older symbols, such as 🌦 and 🏛, can come out as empty boxes in a `.png`, or small and in black and white. How an emoji looks depends on the computer that draws it, and one without an emoji font, such as a server, can show boxes for all of them.

`test2.yaml` uses the titles and icons, and `test1.yml` uses `is_display_off`.

### Showing an image from a file

[Images that a step downloads or loads](#the-run-as-a-web-page) are shown without asking. For one that a `python` or `run` step saves to a file, such as a chart, use `display_image`:

```yaml
  - name: draw a chart
    display_image: chart.png
    python:
      code: |
        import matplotlib.pyplot as plt
        plt.bar(['Mon', 'Tue', 'Wed'], [3, 7, 5])
        plt.savefig(f'{working_directory}/chart.png')
```

It can also be a list:

```yaml
    display_image:
      - before.png
      - 'after {{model.version}}.png'
```

- **The folder:** filenames are relative to the recipe's `working_directory`, the same as for a `load`. But `python` and `run` steps start in the `command_directory`, so if the recipe sets either of those, a plain `chart.png` in the code could be in a different folder. There are two ways to have them match:
  - Give the code the full path. In a `python` step that's `working_directory`, as above. For a `run` step, pass it in the `args`, such as `args: draw.py "{{working_directory}}/chart.png"`. There it's blank if the recipe doesn't set one.
  - Or run everything in the same folder, with `command_directory: '{{working_directory}}'` at the top of the recipe. Then `chart.png` is enough, but the programs and Python files are looked for there too.
- **When:** it's worked out once the step has finished, so it can use the result, as in `'{{this_model.charts}}'`, which can be a list. After a [repeat](#repeating-a-step), it's only for the last go.
- **If the step fails:** the image is still shown, as it can help to explain why.
- **If there's a problem:** a file that is missing or isn't an image gives a note in the page, and so does a mistake in the template. None of them fail the step. A blank filename shows nothing.

## Mistakes in recipes

A setting that PlainSequencer doesn't know, such as a typo, stops the recipe before any of it runs. The error lists all of them, and where they are:

```
Unknown settings in the recipe:
  sequence[0].max_retrys (in step 'find the city')
```

Names starting with an underscore, such as `_note`, are left alone, so you can use them for your own notes.

A true or false setting with nothing after it, such as `is_continue_on_failure:`, also stops the recipe. Give it a value, or leave the line out for false.

A step can only be one kind, so one with both `http` and `load` stops the recipe too, before any of it runs. So does a recipe with no steps, a step with nothing to do, or a `load` of more than one file:

```
Mistakes in the recipe:
  'get people' has http and load. A step can only be one kind, so make each a step of its own
```

An `http` can only send one thing, so more than one of `body`, `body_file` and [`form`](#uploading-files) is a mistake too.

To save a step's result, put the `save` inside its `http`, `run` or other section, not next to it.

```yaml
  # Wrong, as the step is both an http and a save
  - name: get people
    http:
      method: get
      url: https://example.com/people
    save:
      filename: people.json
```

```yaml
  # Right
  - name: get people
    http:
      method: get
      url: https://example.com/people
      save:
        filename: people.json
```

A variable can't have the name of something that templates already have, such as `model`, `step` or `run_id`. [What each setting can use](#what-each-setting-can-use) lists them all. Otherwise it would replace that in every later step. If a name in `new_variables` is a template itself, it's only checked when its step runs, and fails the step. An `http` step's `method` is the same.

The names inside `step`, `prev_step`, `command_args` and `response` are all lower case with underscores, such as `{{step.fail_message}}`. They used to be like `{{step.FailMessage}}`, which now fails the step, with an error that says the right name. Names in your own data, such as `{{model.Id}}`, stay as they are.

A `recipe` or `fork` step has its other recipe checked too, before anything runs. It's a mistake if the `file` isn't there, or is a template, or if recipes use each other in a circle:

```
'b' in b.yml would go round in circles: a.yml -> b.yml -> a.yml
'c' in a.yml uses gone.yml, which isn't there: /home/ann/recipes/gone.yml
```

A [template](#what-templates-can-use) that could never work, such as an `if` with no `end`, stops the recipe as well. Otherwise it would only be found when its step runs, after all the steps before it. The place is the line and column inside that setting, not the recipe's file:

```
Mistakes in the recipe:
  'get people' has a broken template in http.url, at line 1, column 21: this {{ has no }} to end it, or has a quote inside it that isn't closed
  'tell the team' in the fail hole has a broken template in save.content_template, at line 1, column 18: Error while parsing if statement: The <end> statement was not found in: if <expression> ... end|else|else if
```

For an `end` that's missing, the place is where the last of the template's braces are, not the `if` that needs it. Every template is checked, even in a step that would be skipped. The exceptions are [breadcrumbs and titles](#choosing-what-the-pictures-show), which use their default instead. This only finds templates that are written wrongly, so a wrong name, such as `{{modle}}`, is still one of the things that [go wrong quietly](#what-goes-wrong-quietly).

All the mistakes are listed at once, including those in the `fail_hole`. Things that are meant to work together, such as `save` with `saves`, or a `python` step's `file` with `code`, aren't mistakes. Nor is a section with nothing in it.

## Working with dates

JSON has no dates of its own, so a date from an API is text. Scriban's date functions take that text as it is, but use `date.parse` before comparing dates or taking one from another:

| Template | Result |
|---|---|
| `{{"2027-03-26" \| date.to_string "%A %d %B %Y"}}` | `Friday 26 March 2027` |
| `{{"2027-03-26" \| date.add_days 7 \| date.to_string "%F"}}` | `2027-04-02` |
| `{{"2027-03-26" \| date.add_days (-7) \| date.to_string "%F"}}` | `2027-03-19`. A negative number needs the brackets |
| `{{(("2027-03-26" \| date.parse) - ("2027-01-02" \| date.parse)).days}}` | `83` |
| `{{("2027-03-26" \| date.parse) < date.now}}` | Whether it has passed |
| `{{"2027-03-26" \| date.to_string "%u"}}` | `5`, as Monday is 1 and Sunday is 7 |

A time with an offset, such as `2027-01-02T23:30:00-11:00`, is changed to this computer's time zone, which can be a different day. For only its date, use `{{model.time | string.slice 0 10}}`.

`PlainSequencer/test6.yaml` does most of this, as one of the [sequences to try](#sequences-to-try).

## What goes wrong quietly

These don't give an error, so they're worth knowing about if a recipe does something odd. [`--check-recipe`](#checking-a-recipe-without-running-it) gives hints for some of them:

| What's in the recipe | What quietly happens |
|---|---|
| A name that doesn't exist, such as `{{modle}}` or `{{model.nmae}}` | It's blank. Something inside it, such as `{{modle.id}}`, fails the step |
| An `--args` value that wasn't given, such as `{{args.city}}` | It's blank |
| Several lines in an [`--args-file`](#values-from-a-file), with more than one value on a line, such as `city=Rome,units=celsius` | It's one value, so `city` is `Rome,units=celsius` |
| One line in an `--args-file`, where a value has something like `,b=2` in it | That starts another value, unless it's in quotes |
| `{{this_model}}`, where there's [no result yet](#what-each-setting-can-use) | It's blank. Something inside it fails the step |
| A variable with the same name as one of Scriban's own groups of functions, such as `date` or `string` | It replaces them in later steps, so `{{date.now}}` is blank |
| An `http` step with a `body`, `body_file` or `form`, but no `method`, or one that its template leaves blank | It's sent as a [`get`](#http-methods), not a `post` |
| A file put in a `body` with a template, such as `body: '{{binary}}'` | It isn't the file's bytes that are sent, as a template is always text. Use [`body_file`](#uploading-files) |
| A template without its `{{`, such as `{model.name}}` | It's only text, so it's used just as it's written |
| A mistake in a breadcrumb or [title](#choosing-what-the-pictures-show) | The default is used instead |
| A [`display_image`](#showing-an-image-from-a-file) that can't be shown | The web page has a note to say why |
| A `display_image` whose file is left from an earlier run | The old image is shown, if the step didn't make a new one. Use `{{run_id}}` in the `working_directory` to start with an empty folder |
| An `ask` with a [`picture`](#asking-a-question) that can't be shown | The question is still asked, with a note to say why |
| An `ask` with a `default_answer`, when there's nowhere to ask, such as in a build | The default is used straight away. The step's notes say so |
| `is_fan_out: false` beside `fan_out_model` or `fan_out_max_at_once` | They're ignored, and the step [runs once](#doing-something-for-each-item-of-a-list) |
| A fan out with an empty list | The step and everything after it are skipped |
| A `skip_if` that is blank, such as from `{{modle}}` | The step [runs as usual](#skipping-a-step) |
| A `repeat_until` that is blank, such as from `{{this_model.redy}}` | It counts as not true yet, so the step [runs again](#repeating-a-step) until the limit |
| A `repeat_until` with no `repeat_model` | Every go has the same model, so nothing builds up from one to the next |
| A file that is saved by a step that [repeats](#repeating-a-step), or by a recipe it runs | Each go replaces the last one's, unless the filename has `{{repeat_no}}` in it, or the save has `is_append` |
| `{{args.name}}` in another recipe, when its step doesn't [pass that one in](#what-the-other-recipe-gets) | It's blank, even if the main recipe has it |
| Text put into JSON without quotes, as in `{ "name": {{model.name}} }`, or with them when it has a `"`, a `\` or a new line in it | It isn't JSON, so the result is text. See [Putting data into JSON](#putting-data-into-json) |
| A `load` in another recipe, when the main one has a `working_directory` | It looks in the main one's folder, unless the other recipe has its own. Use `{{start_directory}}/in.json` for a file that was there [before the run](#saving-in-the-same-folder) |
| `working_directory: 'runoutput/{{run_id}}'` in another recipe as well | It's a different folder, such as `3f9a1c07-4`, as the other recipe has a `run_id` of its own. Leave `working_directory` out there to [save in the same folder](#saving-in-the-same-folder) |
| A variable set inside another recipe | The main recipe doesn't have it, only the other recipe's result |
| A csv with a space after each comma, such as `name, city` | The space is part of the name, so `{{model.city}}` is blank. Take the spaces out of the file |
| A file that isn't in UTF-8, such as one that Excel saved as plain `CSV` | Letters such as `é` are lost. Save it as `CSV UTF-8` |
| A date in data compared with a real one, such as `{{model.end < date.now}}` | They're compared as text, so the answer can be wrong either way, as JSON's dates are text. Use `{{(model.end \| date.parse) < date.now}}`. Scriban's date functions, such as `date.to_string`, take either |
| A date format that Scriban doesn't have, such as `%-d` | It's written as it is, so the text has `%-d` in it |
| An object made in a template whose earlier name is the same as a variable, such as `{ first: 2, days: last - first }` | The `first` in `days` is the object's own, so 2. One called `date` or `string` hides Scriban's functions in the same way, which fails the step |
| A result that is only a number with zeros in front, such as `007` | It's text, as a number would lose them |
| `new_variables` on a step that is skipped | They aren't set, so later steps have any older value, or blank |
| A result that isn't quite JSON, such as `{ "a": 1, "b": }` | It's kept as text, so `{{model.a}}` won't find anything |
| A space in a `run` step's argument, as in `args: report.py {{args.city}}` for `New York` | The program gets two arguments, unless it's [in quotes](#quotes-around-arguments) |

To see what each step was really given, and what it gave, look at the [web page](#the-run-as-a-web-page) of the run.

## Doing something for each item of a list

A step is normally given the whole list. With `is_fan_out: true`, it runs once for each item instead, and so does everything after it. `{{model}}` is then the item:

```yaml
  - name: make a list
    transform:
      new_model_template: '[ "Ann", "Bob" ]'
  - name: greet
    is_fan_out: true
    transform:
      is_new_model_plain_text: true
      new_model_template: 'Hello {{model}}'
```

The list is the model, which is the previous step's result. To use another list, choose it with `fan_out_model`:

```yaml
  - name: load customers
    load:
      csv: customers.csv
  - name: get customer
    is_fan_out: true
    fan_out_model: '{{csv}}'
    http:
      method: get
      url: https://example.com/customers/{{model.id}}
```

It can also be part of the model, such as `'{{model.results}}'`. On the first step, which only has a model with `--stdin-model`, it can be from the command line, such as `'{{args.cities | string.split ","}}'`.

An empty list means there is nothing to do, so the step and everything after it is skipped. If there is no list at all, the step fails, as it does for a mistake in the template. A `load` doesn't change the model, so to fan out what it loaded, use `fan_out_model` with its variable, as above.

Nothing joins up again after a fan out, unless the fan out is in [another recipe](#joining-up-after-a-fan-out). To work on a whole list and then on each of its items, do the whole list first. For example, this keeps only the adults, then does the rest for each of them:

```yaml
sequence:
  - name: load people
    load:
      csv: people.csv
  - name: keep the adults
    python:
      code: |
        result = [person for person in variables["csv"] if int(person["age"]) > 17]
  - name: write letter
    is_fan_out: true
    save:
      filename: 'letter to {{model.name}}.txt'
      content_template: 'Dear {{model.name}}, you are number {{peer_index}}.'
```

### Telling items apart

`{{fan_out_no}}` says which item a step is for. Unlike `peer_index`, every step after the fan out has it too, so use it for anything that needs a different name for each item:

```yaml
  - name: get customer
    is_fan_out: true
    fan_out_model: '{{csv}}'
    http:
      method: get
      url: https://example.com/customers/{{model.id}}
  - name: save customer
    save:
      filename: 'customer {{fan_out_no}}.txt'
      content_template: '{{model.name}}'
```

A fan out inside another adds its own number on the end. So if each country fans out to its cities, and each city to its shops, `2-1-3` is the third shop, in the first city, of the second country.

It's the item's place in the list, so it's the same every run if the lists are. It's always text, like a phone number, so put quotes around it in JSON. In the `fail_hole`, it is the `fan_out_no` of the step that failed.

### Saving to the same file

An item can't replace a file that another item has saved in the same run, as that would lose it. The step fails instead. Either put `{{fan_out_no}}` in the filename to have a file each, or use `is_append: true` to share one:

```yaml
  - name: list the shops
    is_fan_out: true
    save:
      filename: shops.txt
      is_append: true
      content_template: |
        {{fan_out_no}}: {{model.name}}
```

- The pieces are always in the order of the list, even if a later item finishes first.
- Nothing is added between them. The `|` above ends each one with a new line.
- The first save of a run starts the file again, so nothing is left from the last run. An earlier step can save a heading first, without `is_append`.
- If a step is retried, it replaces its own piece, rather than adding another.
- Pieces of JSON one after another aren't a JSON file. For that, use the [result of the run](#console-output), which is already a list of every item's result.
- Nothing else should change the file during the run. If it has changed, the next step to add to it fails.
- If a step saves something but then fails, even after its retries, what it saved stays in the file.

Replacing another item's file, and adding to a file that something else has changed, fail without using any `max_retries`, as trying again can't help. An `http` step has already sent its request by then, but doesn't send it again.

It works with `is_content_binary` too, for the few kinds of file that can be joined end to end. MP3s usually can, if they have the same sample rate and number of channels, though players may show the wrong length. Pictures, `.wav`, `.mp4` and `.zip` files can't.

### Several items at the same time

Items run one after another, unless the step has `fan_out_max_at_once`. That's how many can run at the same time, which is quicker when each one spends a while waiting, such as for an API:

```yaml
  - name: get customer
    is_fan_out: true
    fan_out_model: '{{csv}}'
    fan_out_max_at_once: 5
    http:
      method: get
      url: https://example.com/customers/{{model.id}}
```

Each item does all of its later steps before the next item takes its place. The results stay in the list's order, and so do the steps in the diagram, web page and graph. If an item fails, the others carry on, and the `fail_hole` runs for one fail at a time.

Some things to watch for:

- Many requests at once can overload an API, or make it refuse them, so start with a small number.
- A fan out inside another has its own limit for each outer item, so 5 inside 5 can be 25 at once.
- Some things [change from run to run](#what-changes-from-run-to-run), and names that items share can [clash](#names-that-items-share).

`fan_out_max_at_once` must be at least 1, which is one at a time. That's the limit, not the number of items: an empty list is fine, and skips the step and everything after it.

Only `is_fan_out: true` makes a step fan out. Leaving it out beside `fan_out_model` or `fan_out_max_at_once` is a [mistake in the recipe](#mistakes-in-recipes), as it's easy to forget. To try a step without its fan out, set `is_fan_out: false`, and the other two are ignored.

### What changes from run to run

With `fan_out_max_at_once`, whichever item is quickest goes first, and that can be a different one each time. This looks up three prices at once, and saves each of them twice, to show the difference between `unique_no` and `fan_out_no`. The Python stands in for an API that is sometimes slow:

```yaml
sequence:
  - name: get price
    is_fan_out: true
    fan_out_model: '{{["tea", "milk", "jam"]}}'
    fan_out_max_at_once: 3
    python:
      code: |
        import random, time
        time.sleep(random.random())
        result = model
  - name: save by unique_no
    save:
      filename: 'unique {{unique_no}}.txt'
      content_template: '{{model}}'
  - name: save by fan_out_no
    save:
      filename: 'item {{fan_out_no}}.txt'
      content_template: '{{model}}'
```

Two runs of it could give:

| | First run | Second run | |
|---|---|---|---|
| Order that they finish in the progress | milk, jam, tea | jam, tea, milk | Changes |
| Files named by `unique_no` | `unique 5.txt` has milk<br>`unique 6.txt` has jam<br>`unique 9.txt` has tea | `unique 5.txt` has tea<br>`unique 6.txt` has jam<br>`unique 7.txt` has milk | Changes |
| Files named by `fan_out_no` | `item 1.txt` has tea<br>`item 2.txt` has milk<br>`item 3.txt` has jam | `item 1.txt` has tea<br>`item 2.txt` has milk<br>`item 3.txt` has jam | Always the same |
| The result | tea, milk, jam | tea, milk, jam | Always the same |

So:

| To | Do this |
|---|---|
| Find an item's file again after another run | Name it with `{{fan_out_no}}`, or something from the item itself, such as `{{model.id}}` |
| Compare two runs | Compare their results, from `--quiet`, or files named with `{{fan_out_no}}`. Don't compare the progress |
| Put everything in one file, in order | Use [`is_append`](#saving-to-the-same-file), which keeps to the list's order |
| Have the progress in order too | Leave out `fan_out_max_at_once`, so that items run one after another |

`fan_out_no` is the item's place in the list, so if the list itself can change, something like `{{model.id}}` is better.

### Names that items share

Every item runs the same steps, so a name without anything from the item in it is the same for all of them.

**Files.** Here every item saves to `price.txt`:

```yaml
  # Wrong
  - name: save price
    save:
      filename: price.txt
```

The first item to save keeps the file, and the others fail, even if they run one after another:

```
Item 1 of a fan out has already saved to 'price.txt', which item 2 would replace. Put {{fan_out_no}} in the filename to have a file each, or use is_append: true in the save to share one
```

With `fan_out_max_at_once`, which item is first can change, so a different one could succeed each time. Either of these puts it right:

```yaml
  # Right, with a file each
  - name: save price
    save:
      filename: 'price {{fan_out_no}}.txt'
```

```yaml
  # Right, with one file for all of them
  - name: save price
    save:
      filename: prices.txt
      is_append: true
      content_template: |
        {{model}}
```

**Browser sessions.** These can have the same name, as each item has its own. See [Signing in as someone different for each item](#signing-in-as-someone-different-for-each-item).

## Skipping a step

`skip_if` is a template for when not to run a step. This only looks for a picture if the search found any:

```yaml
  - name: get the picture
    skip_if: '{{model.total == 0}}'
    http:
      method: get
      url: https://example.com/pictures/{{model.ids[0]}}
```

If it's `true`, the step does nothing, and the next step gets the model that this one was given. Its saves and `new_variables` aren't done either. If it's `false` or blank, the step runs as usual. Anything else, such as a number, fails the step.

The steps after it still run, so they need to cope with either model. To help, `{{prev_step.is_skipped}}` is whether the step just before was skipped. Another way is to have them use a variable, which an earlier step gives a value for when there's nothing better.

To choose between two steps, give them opposite conditions. Use something that the first of them doesn't change, such as an `--args` or a variable, as the second gets the first one's result as its `model`:

```yaml
  - name: get the test data
    skip_if: '{{args.environment == "live"}}'
    load:
      json: test-data.json

  - name: get the live data
    skip_if: '{{args.environment != "live"}}'
    http:
      method: get
      url: https://example.com/data
      query:
        - key: day
          value: today
    new_variables:
      - key: json
        value: '{{this_model}}'
```

After either of these, `{{json}}` has the data.

With `is_fan_out`, `skip_if` is worked out for each item, where `model` is the item. An item that skips the step still goes on to the steps after it. To leave items out altogether, use a [`fan_out_model`](#doing-something-for-each-item-of-a-list) that doesn't have them in it.

A skipped step has one line in the progress, which is its `skip_breadcrumb`, and is grey in the web page and graph. In the sequence diagram its arrow is dashed, with a note that says `Skipped`.

## Repeating a step

A step with a `repeat_until` runs again and again until that is true. This rolls a dice until it gets a six, and needs nothing but Python, so it's an easy one to try:

```yaml
# dice.yml
sequence:
  - name: roll a dice
    repeat_until: '{{this_model == 6}}'
    python:
      code: |
        import random
        result = random.randint(1, 6)
    new_variables:
      - key: rolls
        value: '{{repeat_no}}'
  - name: say how long it took
    transform:
      is_new_model_plain_text: true
      new_model_template: 'A six, after {{rolls}} rolls'
```

| Setting | What it does | If left out |
|---|---|---|
| `repeat_until` | After each go, `true` stops, and `false` or blank has another go. Anything else fails the step | It runs once |
| `repeat_model` | What the next go has as its `{{model}}` | `{{model}}`, so every go has the same |
| `max_repeats` | The most goes to have, including the first | 100 |
| `repeat_wait_seconds` | How long to wait before each go after the first | No wait, so set it for an API |

Only `http`, `run`, `python`, `browser`, `transform`, [`recipe`](#using-other-recipes) and [`ask`](#asking-a-question) steps can repeat.

- **There is always at least one go**, as `repeat_until` is only worked out after each one. In it, `{{this_model}}` is the result of the go that has just ended.
- **The last go's result is the step's**, which the next step gets as usual.
- **`{{repeat_no}}` is which go it is**, starting at 1. It works anywhere in the step, such as in a `url`. In `new_variables` and `success_breadcrumb` it's how many goes there were.

The pictures have all of the goes as one step, with how many there were, and only have what the last three did.

| To | See |
|---|---|
| Wait for something to be ready | [Waiting for something](#waiting-for-something) |
| Cope with an API that sometimes fails as well | [Repeats and retries](#repeats-and-retries) |
| Choose what happens if it's never true | [Running out of goes](#running-out-of-goes) |
| Count up, build something up, or go through pages | [Carrying on from the last go](#carrying-on-from-the-last-go) |
| Repeat several steps together | [Repeating several steps](#repeating-several-steps) |
| Wait for each item of a list | [Repeating for each item](#repeating-for-each-item) |
| Keep what every go saved | [Saving every go](#saving-every-go) |

### Waiting for something

This asks for an order every 5 seconds until it's ready, for up to 5 minutes:

```yaml
# wait.yml
sequence:
  - name: wait for the order
    repeat_until: '{{this_model.status == "ready"}}'
    repeat_wait_seconds: 5
    max_repeats: 60
    http:
      method: get
      url: 'https://example.com/orders/{{args.id}}'
  - name: save order
    save:
      filename: order.json
```

The condition can be anything that a template can work out:

| To stop when | Use |
|---|---|
| The status is one of several | `'{{["ready", "cancelled"] \| array.contains this_model.status}}'` |
| A list has something in it | `'{{this_model.orders.size > 0}}'` |
| There are enough of them | `'{{this_model.orders.size >= args.wanted \| string.to_int}}'` |
| Something is there at all | `'{{this_model.tracking_number != null}}'` |
| It has changed from what the step was given | `'{{this_model.version != model.version}}'` |

This waits for another program to write a file:

```yaml
  - name: wait for the report
    repeat_until: '{{this_model}}'
    repeat_wait_seconds: 1
    python:
      code: |
        import os
        result = os.path.exists("report.csv")
```

And this looks at a [web page](#web-browser) until it says that the order has been sent. Each go opens the page again:

```yaml
  - name: wait for the page to say so
    repeat_until: '{{this_model.status == "Sent"}}'
    repeat_wait_seconds: 10
    browser:
      url: 'https://example.com/orders/{{args.id}}'
      actions:
        - read:
            selector: '#status'
            name: status
```

### Repeats and retries

A retry is for a step that failed. A repeat is for one that worked, but hasn't got what you want yet. A step can have both, and then each go has its own retries:

```yaml
  - name: wait for the order
    repeat_until: '{{this_model.status == "ready"}}'
    repeat_wait_seconds: 5
    max_retries: 3
    http:
      method: get
      url: 'https://example.com/orders/{{args.id}}'
```

| What the API says | What happens |
|---|---|
| `{ "status": "packing" }` | It worked, so wait 5 seconds and have another go |
| An error, such as 503 | It failed, so retry the same go, up to 3 times |
| An error, after 3 retries | The step fails, without another go |
| `{ "status": "ready" }` | The step is done |

### Running out of goes

If it still isn't true after `max_repeats`, the step fails, with the last result in the error. That's the time to give up, so it isn't retried, even with `max_retries`:

```
Still not true after 60 goes
repeat_until: {{this_model.status == "ready"}}
The last result: {"id":7,"status":"packing"}
```

To carry on with the last result instead, use `is_continue_on_failure`. The run still counts as failed, so the exit code is 1:

```yaml
  - name: wait for the order
    repeat_until: '{{this_model.status == "ready"}}'
    repeat_wait_seconds: 5
    max_repeats: 3
    is_continue_on_failure: true
    http:
      method: get
      url: 'https://example.com/orders/{{args.id}}'
  - name: note how far it got
    save:
      filename: order.txt
      content_template: 'It was {{model.status}}'
```

If giving up isn't a failure, have the condition stop by itself: `'{{this_model.status == "ready" || repeat_no == 3}}'`.

### Carrying on from the last go

Every go has the same `{{model}}`, unless there's a `repeat_model`. With `'{{this_model}}'`, each one gets the last one's result. This doubles a number until it's big enough, and gives `128`:

```yaml
# double.yml
sequence:
  - name: start
    transform:
      new_model_template: '1'
  - name: keep doubling
    repeat_until: '{{this_model > 100}}'
    repeat_model: '{{this_model}}'
    transform:
      new_model_template: '{{model * 2}}'
```

| `repeat_model` | The model of each go |
|---|---|
| Left out | 1, 1, 1... It never gets there, and fails after 100 goes |
| `'{{this_model}}'` | 1, 2, 4, 8, 16, 32, 64 |

It can also keep some of the model and change the rest. This goes through an API's pages for the same customer, and saves each one:

```yaml
  - name: get every page
    repeat_until: '{{this_model.next_page == null}}'
    repeat_model: '{{ {id: model.id, page: this_model.next_page} }}'
    http:
      method: get
      url: 'https://example.com/customers/{{model.id}}/orders?page={{model.page ?? 1}}'
      save:
        filename: 'page {{repeat_no}}.json'
```

If the pages are only numbered 1, 2, 3, there's no need for a `repeat_model`, as `{{repeat_no}}` can be the page. This stops at the first empty one:

```yaml
  - name: get every page
    repeat_until: '{{this_model.orders.size == 0}}'
    http:
      method: get
      url: 'https://example.com/orders?page={{repeat_no}}'
      save:
        filename: 'page {{repeat_no}}.json'
```

As in [`new_variables`](#settings-for-longer-sequences), a single expression keeps its type, and anything else is text. If it gives null, the step fails.

### Repeating several steps

To repeat several steps together, put them in [another recipe](#using-other-recipes), and repeat the step that runs it. This goes through the pages too, but joins all of their orders into one list. It starts with the first page and an empty list, and each go adds to the list and moves on a page:

```yaml
# all-orders.yml
sequence:
  - name: start
    transform:
      new_model_template: '{ "page": 1, "orders": [] }'
  - name: get every page
    repeat_until: '{{this_model.page == null}}'
    repeat_model: '{{this_model}}'
    recipe:
      file: one-page.yml
  - name: only the orders
    transform:
      new_model_template: '{{model.orders}}'
```

```yaml
# one-page.yml
sequence:
  - name: remember the orders so far
    transform:
      new_model_template: '{{model.page}}'
    new_variables:
      - key: so_far
        value: '{{model.orders}}'
  - name: get a page
    http:
      method: get
      url: 'https://example.com/orders?page={{model}}'
  - name: add its orders
    transform:
      new_model_template: |
        {
          "page": {{model.next_page ?? "null"}},
          "orders": {{array.concat so_far model.orders}}
        }
```

The `args` of the `recipe` step are worked out again for each go, so they can use `{{repeat_no}}` too. The steps in the other recipe have `{{repeat_no}}` without it being passed in.

### Repeating for each item

With `is_fan_out`, each item repeats by itself. Here each order has its own goes, up to three orders at a time:

```yaml
# wait-for-all.yml
sequence:
  - name: wait for each order
    is_fan_out: true
    fan_out_model: '{{[7, 8, 9]}}'
    fan_out_max_at_once: 3
    repeat_until: '{{this_model.status == "ready"}}'
    repeat_wait_seconds: 5
    http:
      method: get
      url: 'https://example.com/orders/{{model}}'
  - name: save it
    save:
      filename: 'order {{fan_out_no}}.json'
```

An item goes on to its next step as soon as it's ready, without waiting for the others.

### Saving every go

Each go does the saves inside the step, and replaces the file that the last go saved. To keep more than the last one:

| To have | Use |
|---|---|
| A file for each go | `filename: 'go {{repeat_no}}.json'` |
| A file for each go of each item | `filename: 'item {{fan_out_no}} go {{repeat_no}}.json'` |
| All of them in one file, in order | `is_append: true` |

This keeps a log of what it was waiting for:

```yaml
  - name: wait for the order
    repeat_until: '{{this_model.status == "ready"}}'
    repeat_wait_seconds: 5
    http:
      method: get
      url: 'https://example.com/orders/{{args.id}}'
      save:
        filename: waiting.txt
        is_append: true
        content_template: |
          {{date.now | date.to_string "%H:%M:%S"}} go {{repeat_no}}: {{this_model.status}}
```

```
06:30:00 go 1: new
06:30:05 go 2: packing
06:30:10 go 3: ready
```

## Asking a question

An `ask` step waits for a person, such as for a check that only they can do. Try this one in a console:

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
| The `--live` page | Always, if there is one. The page of [another recipe's run](#watching-a-run-as-it-happens) has every question too |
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

In a fan out, each question says which item it's for, such as `[2 of 3] look at it`. Usually they're asked one after another. With [`fan_out_max_at_once`](#several-items-at-the-same-time), the web page shows several at once, and the console still asks one at a time. The time to answer starts once a question is shown, so waiting for its turn in the console doesn't count.

### Asking again

To ask until the answer will do, use [`repeat_until`](#repeating-a-step):

```yaml
  - name: how many
    repeat_until: '{{this_model | string.to_int > 0}}'
    ask:
      question: 'How many orders should it make?{{if repeat_no > 1}} It has to be a number above 0{{end}}'
```

## Using other recipes

A `recipe` step runs another recipe file as one step, then comes back. Its result is the other recipe's result. So recipes can share steps, such as for signing in:

```yaml
  - name: sign in
    recipe:
      file: sign-in.yml
      args:
        - key: user
          value: '{{args.user}}'
        - key: password
          value: '{{args.password}}'
  - name: get orders
    http:
      method: get
      url: https://example.com/orders
      header:
        - key: Authorization
          value: 'Bearer {{model.token}}'
```

There are two kinds of step for this, and they differ in what happens afterwards:

| | [`recipe`](#joining-up-after-a-fan-out) | [`fork`](#going-off-on-another-trail) |
|---|---|---|
| The next step's `{{model}}` | The other recipe's result | The same as the fork was given |
| If the other recipe fails | The main recipe stops, unless the step has `is_continue_on_failure` | The main recipe carries on, but the exit code is 1 |
| A `save` inside it | Saves the other recipe's result | Can't have one |
| Good for | Sharing steps, and joining up after a fan out | Something extra, such as a log, a download or a message |

If the recipe of a `recipe` step fails, so does the step. The step can have retries, a `save`, `new_variables` and `is_fan_out`, like any other, and a retry runs the whole of the other recipe again.

### What the other recipe gets

- **The model.** The first step of the other recipe has this step's `{{model}}`, as it would from `--stdin-model`.
- **Its `args`.** These are only what the step gives it. They are always text, as they are from the command line, so the same file also works by itself with `--args`.

This is what it gets from the main recipe, and what it doesn't:

| From the main recipe | In the other recipe |
|---|---|
| `{{model}}` | Its first step has it |
| `{{args.name}}` | Blank, unless the step passes it in |
| Variables | Blank. Pass them in as `args` |
| Cookies from `http` steps | Shared, both ways |
| A browser's saved `session` | Not shared. Sign in again there |
| `working_directory` and `command_directory` | [The same](#saving-in-the-same-folder), unless it sets its own |
| `{{run_id}}` | Its own, such as `3f9a1c07-4`. Pass in the main one's if it needs that |
| `{{fan_out_no}}` | Carries on, so `2-1` is the first item there, inside the main recipe's second |
| `{{repeat_no}}` | Carries on, and is which go this is if the step that runs it [repeats](#repeating-a-step) |
| Names of saved files | Shared, so items [can't replace each other's](#names-that-items-share) |
| The `fail_hole` | Not shared. It uses its own, and then the main recipe's runs too if the step fails |

Nothing else comes back from it, such as its own variables, apart from the result of a `recipe` step.

The `file` is relative to the folder of the recipe that uses it. It can't be a template, so that all of the files are checked before anything runs. The other recipe is a complete one, with its own `fail_hole` and other settings. If it sets a `working_directory` or `command_directory`, those are relative to the folder that PlainSequencer was started in, the same as the main recipe's. If it doesn't, it uses the main recipe's. Its `run_id` is the main run's with a dash and a number on the end, such as `3f9a1c07-4`, unless it sets its own.

### Trying one by itself

As the other recipe is an ordinary one, it can be run without the main one. Its first step needs a model, which `--stdin-model` can give it. This uses `invite.yml` from the next example:

```
echo '[ "Dee" ]' | PlainSequencer --yaml invite.yml --stdin-model --args event=bingo
```

The result is `[ "Dee to bingo" ]`.

### Joining up after a fan out

A fan out inside another recipe ends when that recipe does. So the next step runs once, with a list of all the results. These two files need nothing else, so they are an easy way to try it:

```yaml
# party.yml
sequence:
  - name: list the guests
    transform:
      new_model_template: '[ "Ann", "Bob", "Cy" ]'
  - name: write to them
    recipe:
      file: invite.yml
      args:
        - key: event
          value: Ann's party
  - name: see who was invited
    transform:
      is_new_model_plain_text: true
      new_model_template: 'Invited {{model.size}}: {{model | array.join ", "}}'
```

```yaml
# invite.yml
sequence:
  - name: write an invitation
    is_fan_out: true
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model}} to {{args.event}}'
```

The result is `Invited 3: Ann to Ann's party, Bob to Ann's party, Cy to Ann's party`. If the fan out was in `party.yml` instead, its last step would run three times.

This does the same with an API:

```yaml
# main.yml
sequence:
  - name: list customers
    http:
      method: get
      url: https://example.com/customers.json
  - name: get them all
    recipe:
      file: get-customer.yml
      args:
        - key: site
          value: https://example.com
  - name: count them
    transform:
      new_model_template: '{{model | array.size}}'
```

The other recipe gets the list as its model, and has the fan out:

```yaml
# get-customer.yml
sequence:
  - name: get customer
    is_fan_out: true
    http:
      method: get
      url: '{{args.site}}/customers/{{model.id}}'
```

If one item fails, the step does too. To carry on with the others, put `is_output_after_failure: true` at the top of the other recipe, and `is_continue_on_failure: true` on the step that runs it. The list then leaves out the items that failed. The exit code is still 1.

### A recipe for each item

A `recipe` step can fan out itself, so that the other recipe runs once for each item. Here the other recipe also has a fan out of its own:

```yaml
# parties.yml
sequence:
  - name: list the parties
    transform:
      new_model_template: |
        [
          { "event": "the summer fair", "guests": [ "Ann", "Bob" ] },
          { "event": "bingo",           "guests": [ "Cy" ] }
        ]
  - name: invite people to each
    is_fan_out: true
    recipe:
      file: party-guests.yml
      args:
        - key: event
          value: '{{model.event}}'
```

```yaml
# party-guests.yml
sequence:
  - name: write an invitation
    is_fan_out: true
    fan_out_model: '{{model.guests}}'
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model}} to {{args.event}}'
      save:
        filename: 'invitation {{fan_out_no}}.txt'
```

Each party has a list of its own in the result, as only the fan out inside the other recipe has joined up:

```json
[
  [ "Ann to the summer fair", "Bob to the summer fair" ],
  [ "Cy to bingo" ]
]
```

The files are `invitation 1-1.txt`, `invitation 1-2.txt` and `invitation 2-1.txt`. To run several parties at once, add [`fan_out_max_at_once`](#several-items-at-the-same-time).

### Choosing between recipes

The `file` can't be a template, so to choose one, use two steps with opposite [`skip_if`](#skipping-a-step)s:

```yaml
# choose.yml
sequence:
  - name: use the test data
    skip_if: '{{args.environment == "live"}}'
    recipe:
      file: test-data.yml
  - name: use the live data
    skip_if: '{{args.environment != "live"}}'
    recipe:
      file: live-data.yml
  - name: count it
    transform:
      new_model_template: '{{model.size}}'
```

With `--args environment=live` it uses `live-data.yml`, and otherwise `test-data.yml`. Both files are checked before anything runs, even the one that's skipped.

### Sharing what to do about a fail

A `fail_hole` can use other recipes too, so that several recipes can report their fails in the same way:

```yaml
# shop.yml
sequence:
  - name: is the shop open
    check:
      pass_template: 'false'
      fail_info_template: The shop is shut
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: report it
      recipe:
        file: report.yml
        args:
          - key: step
            value: '{{model.step.name}}'
          - key: problem
            value: '{{model.step.fail_message}}'
```

```yaml
# report.yml
sequence:
  - name: write the report
    save:
      filename: 'failed {{args.step}}.txt'
      content_template: '{{args.step}} went wrong: {{args.problem}}'
```

This saves `failed is the shop open.txt`.

### Saving in the same folder

The other recipe uses the main one's `working_directory` and `command_directory`, unless it sets its own. So there's nothing to pass in, and everything from a run is saved together:

```yaml
# main recipe
working_directory: 'runoutput/{{run_id}}'
sequence:
  - name: write the notes
    recipe:
      file: notes.yml
```

```yaml
# notes.yml
sequence:
  - name: write a note
    save:
      filename: note.txt
      content_template: Hello from {{run_id}}
```

Run by itself, `notes.yml` saves in the folder that you started PlainSequencer in.

If you'd like it to have a new folder when it's run by itself too, give it a `working_directory` of its own, and pass in the main recipe's with `value: '{{working_directory}}'`:

```yaml
# notes.yml
working_directory: "{{args.folder ?? ('runoutput/' + run_id)}}"
```

Look out for these:

- **Loads use the same folder as saves.** A `load: { json: in.json }` in the other recipe looks in the main one's folder, which is new and empty if it has `{{run_id}}` in it. Use `{{start_directory}}/in.json` for files that were there before the run.
- **A fan out runs the other recipe once for each item, all in one folder.** Put `{{fan_out_no}}` in its filenames, or use `is_append`. Otherwise the first item keeps the file, and the rest [fail](#names-that-items-share).
- **The other recipe's `{{run_id}}` isn't the main one's.** It's that with a dash and a number on the end, such as `3f9a1c07-4`. So `working_directory: 'runoutput/{{run_id}}'` in both gives two folders.

### Going off on another trail

A `fork` step also runs another recipe, with the same settings, but doesn't come back with anything. The next step gets the model from before the fork:

```yaml
  - name: get order
    http:
      method: get
      url: https://example.com/orders/1
  - name: tell the warehouse
    fork:
      file: tell-warehouse.yml
  - name: save order
    save:
      filename: order.json
```

The main recipe waits for the fork to end before it carries on. If the fork fails, the main recipe still finishes, but the exit code is 1. To have its result as well, put `is_output_after_failure: true` at the top of the main recipe. Its `fail_hole` runs for a failed fork too, if there is one.

A fork can't have a `save` inside it, as it has no result. Put it in the other recipe instead.

### A log from every item

Every item can fork to the same recipe, and add to the same file with `is_append`. The log is saved in the main recipe's folder, as the other one doesn't set its own:

```yaml
# audit.yml
sequence:
  - name: list the orders
    transform:
      new_model_template: '[ { "id": 7, "total": 20 }, { "id": 8, "total": 35 } ]'
  - name: note it
    is_fan_out: true
    fork:
      file: audit-line.yml
  - name: double it
    transform:
      new_model_template: '{{model.total * 2}}'
```

```yaml
# audit-line.yml
sequence:
  - name: add a line
    save:
      filename: audit.txt
      is_append: true
      content_template: |
        Order {{model.id}} was {{model.total}}
```

The result is `[ 40, 70 ]`, as each item carried on from its order. This is `audit.txt`, which is always in the list's order:

```
Order 7 was 20
Order 8 was 35
```

`test4.yaml` does this with pictures, as one of the [sequences to try](#sequences-to-try).

### How they're drawn

Every picture has the other recipe as one step. In the web pages, opening that step shows its whole run in a frame, which is part of the same file. A fork is beside the line instead of on it, as nothing follows from it.

`{{fan_out_no}}` carries on inside the other recipe, so that files named after it don't clash. If the second item of a fan out runs a recipe, `2-1` is the first item of a fan out inside that.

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

`this_model` also works in the `save` and `saves` of an `http`, `run`, `load`, `check`, `transform`, `python`, `browser` or `recipe` step, for the filename, folder and content. The next step gets the same result as its `model`:

```yaml
  - name: get cat fact
    http:
      method: get
      url: https://catfact.ninja/fact
      save:
        filename: 'fact about {{model.name}}.txt'
        content_template: '{{this_model.fact}}'
```

An `http` step also has `response` in these places, such as `{{response.status}}` or `{{response.headers.location}}`. To use one in a later step, put it in `new_variables`.

Without a `content_template`, the whole result is saved. Templates that are used before there is a result, such as a `url`, don't have `this_model`. On its own it's blank there, and something inside it, such as `{{this_model.fact}}`, is an error.

`retry_type` on a step sets how long to wait before each of its `max_retries`. The wait doubles each time:

- `slow-backoff` starts at 1 second, up to 30.
- `fast-backoff` starts at a tenth of a second, up to 2 seconds.
- `auto`, or leaving it out, is slow for up to 5 retries and fast for more.

`working_directory` at the top of a recipe is the folder that its saves and loads use, instead of the one you started PlainSequencer in. It's made if it doesn't exist. A save's own `working_directory` is relative to it. Use `{{run_id}}` for a new folder each run:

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

Templates can use all three, and they are always full paths, except that `{{working_directory}}` is blank if the recipe doesn't have one. A recipe that's run by [another one](#saving-in-the-same-folder) uses the other one's folders for any that it leaves out.

| Setting | Used by | If left out |
|---|---|---|
| `working_directory` | Saves, loads, [uploads](#uploading-files), screenshots and pictures of failed pages | Where you started PlainSequencer |
| `command_directory` | The programs of `run` steps, and the code and files of `python` steps | Where you started PlainSequencer |

This uses all three. It loads a file from where you started, saves in a new folder each run, and has its Python files in a folder called `tools`:

```yaml
working_directory: 'runoutput/{{run_id}}'
command_directory: tools
sequence:
  - name: load people
    load:
      csv: '{{start_directory}}/people.csv'
  - name: score people
    python:
      file: scoring.py
      code: |
        result = [{"name": person["name"], "score": score(person)} for person in variables["csv"]]
      save:
        filename: scores.json
```

## Http methods

An `http` step's `method` can be `get`, `post`, `put`, `patch`, `delete`, `head`, `options` or any other, in capitals or not. It's `get` if left out or blank. Its `body` is sent with whichever method you choose:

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
- `connect` is a [mistake](#mistakes-in-recipes), as it's for asking a proxy for a connection instead of making a request.
- A reply that's compressed with `gzip`, `deflate` or `br` is expanded, including in its saves. Requests don't ask for one, unless you add an `accept-encoding` to the `header`.
- To send a file, such as a photo, see [Uploading files](#uploading-files).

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

- **The folder:** filenames are relative to the recipe's [`working_directory`](#settings-for-longer-sequences), the same as for a `load`. So a step can upload what an earlier one saved, such as a screenshot, or a picture from an `http` reply that was saved with `is_content_binary`.
- **The type:** it goes by the file's name, such as `image/jpeg` for a `.jpg`. Kinds that PlainSequencer doesn't know are sent as `application/octet-stream`, which only means a file. To say something else, set the `content_type`, beside `body_file` or inside the form's entry. A `form` itself is always `multipart/form-data`, so it's a [mistake](#mistakes-in-recipes) to set one beside it.
- **The name:** an entry's `filename` is what to say that the file is called, if it isn't its own name. That's also a way to test what an API does with an odd one.
- **Several files:** give each an entry of its own. They can have the same `key`, if that's what the API wants.
- **The reply:** anything is accepted, unless the `header` has an `accept`. Otherwise sending a picture would ask for one back.
- **Size:** a file is read all at once, and can't be over 2 GB. Sending it has to fit in the recipe's `client_timeout_seconds`, which is 90 if left out.

An `http` can only have one of `body`, `body_file` and `form`. The step fails if a file isn't there. The pictures of the run say which files were sent, and how big they were. To show one in the web pages too, add a [`display_image`](#showing-an-image-from-a-file) with the same filename.

### Expecting an API to refuse

An `http` step usually fails if its reply's status isn't a success, which is 200 to 299. To check that an API refuses something, say which status it should give:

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
- `args`, the command line's `--args`, and any [from a file](#values-from-a-file) or stdin, such as `args["min_age"]`. These are always text, so use `int(args["min_age"])` for a number.
- `variables`, from the `new_variables` and loads of earlier steps, such as `variables["place"]`
- `working_directory`, the full path of the folder for [saves and loads](#settings-for-longer-sequences), such as `open(f"{working_directory}/notes.txt", "w")`. The code itself runs in the `command_directory`. If the recipe doesn't set a `working_directory`, it's where you started PlainSequencer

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

- `file` is a template, and is relative to the recipe's `command_directory`. `code` isn't a template, because Python uses braces itself.
- Python is started as `python` on Windows and `python3` elsewhere. To use another, such as one in a virtual environment, set `python_exec` at the top of the recipe, or `exec` in the step.
- Every step starts Python again, for each item of a fan out. For a long list, it's much quicker to loop inside one step.
- A `python` step can have a `save`, `new_variables`, `max_retries` and everything else that other steps can.

This uses everything the code has: the `model`, a number from `--args`, and what an earlier step loaded:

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

## Web browser

A `browser` step does things on a web page, in a browser that you already have. It needs an optional part of PlainSequencer, which adds about 110 MB. To make it, run this from the project's folder:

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
- `read_all` reads a list, which can be used with `is_fan_out` and `fan_out_model`. It waits for the first one, and fails if there are none.
- `screenshot` saves what can be seen of the page as a png, which is also shown in the `--html-file` page and the `.html` graph.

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
- `is_visible: true` shows the browser while it works.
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

## Text in commands

A `run` step gives the model to its program as UTF-8, and expects UTF-8 back. What `--stdin`, `--stdin-model` and `--args-file` read should be UTF-8 too. On Windows, PlainSequencer sets up commands to work that way, so this keeps every letter of the file names:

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

## When a step fails

An `http` step fails if its reply's status isn't a success, such as a 404. What the API said is in the error, as it often says why. For one that should be refused, see [Expecting an API to refuse](#expecting-an-api-to-refuse).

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

To do something about any step that fails, give the recipe a `fail_hole` with steps of its own. In the first of them, `model` is everything that the failed step's templates could use:

```yaml
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: save fail
      save:
        filename: 'failed {{model.step.name}}.txt'
        content_template: '{{model.step.fail_message}}'
```

A `browser` step can fail because a page was slow, so it can be worth a retry, with less of a wait for each try:

```yaml
sequence:
  - name: is the shop open
    max_retries: 2
    browser:
      url: https://shop.example/
      max_wait_seconds: 10
      actions:
        - wait_for: 'text=Open now'
        - read: { selector: h1, name: shop }
```

Only the last try counts as a fail, and it has the picture of the page. With `--html-file`, the page also shows why each earlier try failed.

## Sequences to try

These chain several free APIs that need no key.

`PlainSequencer/test1.yml` gets three cats, then for each one a cat fact, whose length picks a Pokémon, then two dogs of the same random breed, then a cat saying the Pokémon's name. It ends with a forum post for each cat. The steps that only tidy up data are left out of the pictures, with `is_display_off`.

`PlainSequencer/test2.yaml` visits three cities that Paul wrote letters to. The temperature in each one picks a verse of its letter, which it gets in English and Greek, along with something ancient from a museum. It saves a postcard from each city, and uses `new_variables`, `this_model`, `retry_type` and `working_directory`. Its steps and arrows have their own titles and icons in the pictures.

The next three use [other recipes](#using-other-recipes), whose files start with the same name:

- `PlainSequencer/test3.yaml` asks three colleagues why they missed the company's away day, then writes one letter with all of their excuses. It has a `recipe` step, which joins up after a fan out.
- `PlainSequencer/test4.yaml` is a very small zoo. It finds a picture of a dog, a fox and a duck, and writes a sign for each. On the way, a `fork` step downloads each picture and puts it in an album.
- `PlainSequencer/test5.yaml` is a comedy night, with three acts, a heckler and a poster. It has both kinds of step, and a `skip_if` to leave out the heckler, who can be quite rude: `--args is_polite=true`.

`PlainSequencer/test6.yaml` plans your long weekends. It finds the next public holidays, and works out which days to book off work to join each one to a weekend. Then it checks whether your boss's country is on holiday too, and writes a leave request for each. It's an example of [working with dates](#working-with-dates), and does other countries too: `--args country=US zone=America/New_York boss=GB`.

These are harder, as they're to find what PlainSequencer can't cope with. Their APIs are made for testing, and need no key:

| Recipe | What it does |
|---|---|
| `PlainSequencer/challenge1.yaml` | An obstacle course at httpbin.org, with compressed replies, redirects, cookies, sign ins, a teapot and every alphabet |
| `PlainSequencer/challenge2.yaml` | Orders something from Total Shift Left's pretend shop, then checks that REST, GraphQL and SOAP agree about it |
| `PlainSequencer/challenge3.yaml` | QA Automation Labs' API on a bad day. It's slow, unreliable and sends broken JSON. Then it checks the sums on every order |
| `PlainSequencer/challenge4.yaml` | Gets 500 comments from jsonplaceholder.typicode.com, with up to 20 requests at once, and checks that none are mixed up |
| `PlainSequencer/challenge5.yaml` | A relay race at postman-echo.com, with a baton of awkward JSON that has to be the same at the finish |
| `PlainSequencer/challenge6.yaml` | Adds people to a pretend shop, changes them and removes them, several at once. The shop also has to refuse everything that it should, which is in `challenge6-refusals.yaml` |
| `PlainSequencer/challenge7.yaml` | 13 ways to sign in, each of which has to work with its key and not without it |

`challenge3.yaml`, `challenge4.yaml`, `challenge5.yaml` and `challenge7.yaml` need Python.

They are a good way to try [`--draw-recipe`](#drawing-a-recipe-without-running-it), `--live` and `--html-file`:

```
PlainSequencer --yaml test2.yaml
PlainSequencer --yaml test4.yaml --draw-recipe
PlainSequencer --yaml test4.yaml --live 8080 --html-file zoo.html
```

The tests in `HttpSequencer_FreeApis.cs` run the recipes that start with `test` against canned replies, and `HttpSequencer_Challenges.cs` has the challenges. To also run them against the real APIs, set the environment variable `PLAINSEQUENCER_LIVE_TESTS=1`. Those tests are skipped otherwise, because they fail whenever one of the APIs is down.
