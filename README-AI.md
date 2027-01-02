# PlainSequencer for AI

The short version, for an AI that writes or fixes recipes. It's written by hand from the long ones: [docs/steps.md](docs/steps.md) explains every setting, and [README.md](README.md) is the guide. Only read those for more detail.

PlainSequencer runs a YAML or JSON recipe of steps, one after another. Each step's result is the next one's `{{model}}`. Then it draws the run as sequence diagram notation.

```
PlainSequencer --yaml r.yml --args city=Rome key=abc   # also --json r.json, --args-file f.txt
PlainSequencer --yaml r.yml --check-recipe             # finds mistakes and gives hints, without running it. Always do this first
PlainSequencer --yaml r.yml --quiet                    # only the result on stdout
```

Others: `--html-file run.html`, `--graph-file run.svg`, `--live 8080` (a page to watch the run in, which can be saved when it ends), `--draw-recipe`, `--stdin-model` (the first step's model), `--verbose`, `--progress-file`, `--hide name`. Exit codes: 0 worked, 1 a step or the recipe failed, 2 wrong option, 130 stopped.

## Every setting

Text is a Scriban template, unless marked `plain`. An unknown setting is an error. A step has one kind, or none if it has `is_fan_out` or `new_variables`, and then its result is the model it was given. Values below are examples, and comments have the defaults.

```yaml
name: Title of the pictures
run_id: '{{args.run}}'                   # 8 random characters
working_directory: 'out/{{run_id}}'      # saves, loads, uploads, screenshots. Default: where it was started
command_directory: tools                 # where run and python steps run. Default: where it was started
client_timeout_seconds: 90
python_exec: python3                     # python on Windows
browser_channel: chrome                  # msedge on Windows. Or use browser_executable_path, not both
is_output_after_failure: false           # true gives what results there are, despite a fail
sequence:
  - name: any step can have these        # plain
    skip_if: '{{model.total == 0}}'      # true: does nothing, and passes on its model. Blank is false
    is_fan_out: true                     # this step and ALL later ones run once per item. They never join up again, except by ending inside a recipe step
    fan_out_model: '{{model.items}}'     # {{model}}
    fan_out_max_at_once: 5               # 1
    max_retries: 3                       # 0
    retry_type: auto                     # plain. slow-backoff, fast-backoff, auto
    repeat_until: '{{this_model.status == "ready"}}' # not for load, check, save, fork
    repeat_model: '{{this_model}}'       # the next go's model. Default {{model}}, so the same each go
    max_repeats: 60                      # 100, then the step fails
    repeat_wait_seconds: 5               # 0
    take_only_n: 10                      # the first items of a list result
    is_continue_on_failure: false        # true: carry on with a blank model. The run still counts as failed
    new_variables:                       # for all later steps. Here this_model is the result, and model what the step was given
      - key: place
        value: '{{this_model.results[0]}}' # one lone expression keeps its type, and anything else is text
    display_icon: 🌍                     # plain
    display_title: 'weather in {{model.city}}'
    display_model_title: '{{model.city}}'
    display_image: chart.png             # or a list
    is_display_off: false                # can't be true with is_fan_out
    start_breadcrumb: '{{run_id}} - {{breadcrumb}} - Started'
    success_breadcrumb: '{{run_id}} - {{breadcrumb}} - Success'
    fail_breadcrumb: '{{run_id}} - {{breadcrumb}} - Failed'
    skip_breadcrumb: '{{run_id}} - {{breadcrumb}} - Skipped'
    http:                                # result: the reply, as data if it's JSON
      method: post                       # get, even with a body
      url: 'https://example.com/{{model.id}}'
      query: [ { key: q, value: '{{args.city}}' } ] # encoded for you
      header: [ { key: Authorization, value: 'Bearer {{args.key}}' } ] # not content-type
      content_type: application/json     # text/plain. Also what it accepts
      body: '{ "name": {{model.name | object.to_json}} }' # only one of body, body_file, form
      expect_status: [ 200, 404 ]        # 200 to 299. Or 404, 4xx, any
      breadcrumb: 'look up {{model.id}}' # every kind can have a breadcrumb
      save:                              # every kind but save and fork can have a save, and saves: a list of them
        filename: 'reply {{fan_out_no}}.json' # nothing is saved without it
        working_directory: replies       # inside the recipe's
        content_template: '{{this_model.x}}' # the whole result
        is_content_binary: false         # true saves the exact bytes, such as of a picture
        is_append: false                 # true adds to the file, in the list's order
      saves: [ { filename: again.json } ]
  - name: upload
    http:
      method: post
      url: https://example.com/files
      form:                              # multipart/form-data. Don't set the http's content_type
        - { key: title, value: My photo }
        - { key: photo, file: me.jpg, filename: you.jpg, content_type: image/jpeg } # the last two are optional
  - name: upload a raw file
    http: { method: put, url: 'https://example.com/picture', body_file: me.jpg }
  - name: run a program                  # result: its stdout, as data if it's JSON. Stdin is the model as JSON
    run:
      exec: my-program
      args: '--city "{{args.city}}"'     # split at spaces, so put double quotes around values
      is_ignore_exitcode: false          # false: fails unless the exit code is 0
      is_fail_on_stderr: false
  - name: run python                     # result: whatever it sets result to. It has model, args, variables, working_directory
    python:
      file: functions.py                 # runs before the code, if there are both
      code: |                            # plain, so no {{ }}
        result = [x for x in variables["csv"] if int(x["age"]) > int(args["min_age"])]
      exec: python3.12                   # the recipe's python_exec
  - name: use a web page                 # result: what it read, by name
    browser:
      url: https://shop.example/
      max_wait_seconds: 30
      is_visible: false
      session: shop                      # from an earlier step's save_session
      save_session: shop
      actions:                           # one thing in each. Quote selectors, as # starts a comment
        - fill: { selector: '#user', text: '{{args.user}}' }
        - select: { selector: '#size', options: [ Large ] }
        - check: '#gift'
        - uncheck: '#news'
        - click: 'text=Buy'
        - press: { selector: '#search', key: Enter }
        - hover: '#menu'
        - drag: { from: '#tea', to: '#basket' }
        - wait_for: '#done'
        - read: { selector: 'h1 >> nth=0', name: title }   # plain name. Later actions have {{read.title}}
        - read_all: { selector: '.item b', name: items }
        - screenshot: 'page {{fan_out_no}}.png'
  - name: load a csv                     # result: the model it was given. The file goes in a variable
    load:
      csv: people.csv                    # every value is text
      variable_name: people              # plain. Default: csv, json, text or binary
  - name: load others
    load: { json: a.json }               # only one of csv, json, text, binary
  - name: load text
    load: { text: a.txt }
  - name: load bytes
    load: { binary: a.png }
  - name: check something                # result: the model it was given
    check:
      pass_template: '{{model.size > 0}}' # has to give true
      fail_info_template: 'Got {{model}}'
  - name: make something                 # result: what it made, as data if it's JSON
    transform:
      new_model_template: '{ "total": {{model.size}} }'
      is_new_model_plain_text: false     # true keeps it as text
  - name: only save                      # result: the model it was given. Has no this_model
    save: { filename: all.json }
  - name: another recipe, then back      # result: the other recipe's, so a fan out inside it comes back as one list
    recipe:
      file: other.yml                    # plain. Relative to this recipe's folder
      args: [ { key: city, value: '{{args.city}}' } ] # all it gets, apart from the model
  - name: another recipe on the side     # result: the model it was given
    fork: { file: log.yml, args: [ { key: id, value: '{{model.id}}' } ] }
  - name: ask a person                   # result: the answer, always text
    ask:
      question: Does it look right?
      choices: [ Yes, No ]               # any text
      text: '{{model}}'
      picture: page.png                  # or a list
      default_answer: No                 # needed if there may be nobody to ask, such as in a build
      max_wait_seconds: 300              # for ever
fail_hole:
  is_fail_to_sequence: true              # needed with a sequence, or it's a mistake
  is_silent_on_stderr: false
  stderr_template: '{{step.name}}: {{step.fail_message}}' # a diagram
  sequence:                              # its first model is all that the failed step's templates had
    - name: keep the error
      save: { filename: 'failed {{model.step.name}}.txt', content_template: '{{model.step.fail_message}}' }
```

Instead of `browser_channel`, there's `browser_executable_path`, which is the full path of another browser based on Chromium.

## What templates have

- **Everywhere in a step:** `model`, `args.name`, any variable, `now`, `run_id`, `is_windows`, `start_directory`, `working_directory`, `command_directory`, `command_args`, `unique_no`, `settings`, `step`, `prev_settings`, `prev_step`, `next_settings`.
- **Which one it is:** `fan_out_no` is text such as `3` or `2-1`, in every step after a fan out. `peer_index` is a number, but 0 after the step that fans out. `repeat_no` is which go it is.
- **Only once there's a result**, so in `new_variables`, `repeat_until`, `repeat_model`, `display_image` and saves inside a step: `this_model`. In an `http` step they also have `response`, with `.status`, `.headers.location`, `.headers["retry-after"]`, `.reason_phrase` and `.content_length`.
- **Inside `step` and `prev_step`:** `.name`, `.model`, `.action_result`, `.is_skipped`, `.is_fail`, `.fail_message`, `.action_execute_count` (1 without a retry), `.started`, `.finished`, `.peer_count`, `.parent` and `.children`. Write times with `date.to_string`, or the time of day is left out. [The README](README.md#what-templates-can-use) has all of them.
- **Only in a `browser` step's actions and saves:** `read`.
- **Only in the `_breadcrumb` and title settings:** `breadcrumb`.
- **At the top of the recipe:** `name`, `run_id` and the two folders only have `args`, `command_args`, `start_directory`, `is_windows` and `now`. All but `run_id` have `run_id` too.

A variable can't have any of these names.

## Easy mistakes

- A `save` goes inside the `http`, `run` or other section, not beside it.
- A wrong name, such as `{{modle}}` or `{{args.not_given}}`, is blank without an error. Anything inside one, such as `{{modle.id}}`, fails the step.
- A `load` doesn't change the model. Use its variable, as in `fan_out_model: '{{csv}}'`.
- The first step has no model, unless there's `--stdin-model`.
- The next step only gets the last result. To keep anything else, put it in `new_variables`.
- After a fan out, items that save to the same file fail. Put `{{fan_out_no}}` in the filename, or use `is_append: true`.
- To work on a whole list after a fan out, put the fan out in another recipe, and run that with a `recipe` step.
- In JSON, objects and lists can go straight in, as in `{ "a": {{model}} }`. Text needs `{{x | object.to_json}}`, which adds the quotes. JSON that is broken becomes text, without an error.
- `args`, and values from a CSV, are text. Use `string.to_int` before comparing them with numbers.
- Dates in data are text too. Use `date.parse` before comparing them.
- A step whose `skip_if` is true passes on its own model, so the next step has to cope with either.
- Quote any YAML value that starts with `{{`, or has a `#` or `: ` in it.
- Pass keys and passwords with `--args`, and never write them in the recipe.
- To check that an API refuses something, use `expect_status`, not `is_continue_on_failure`.
