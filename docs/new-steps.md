# New steps

The plan for recipes that can use other recipes, and for drawing a recipe without running it. All of it is now built. This is a record of what was decided and why. `README.md` explains how to use what is finished.

## The ideas

| State | Idea | What it does | Main settings | Complexity |
|---|---|---|---|---|
| Done | `skip_if` | Skips a step and passes its model on | `skip_if`, `skip_breadcrumb` | Done |
| Done | `recipe` step | Runs another recipe file and comes back. Its result becomes the next step's model, which also covers join | `file`, `args` to pass in | 🟠 Medium |
| Done | `fork` step | Runs another recipe file to its end, then the main recipe carries on with the model it already had. If the fork fails, the main recipe still finishes, but counts as failed | `file`, `args` to pass in | 🟢 Low, after `recipe` |
| Done | Live links | Gives each side run its own `--live` page, with a link from its step | None | 🟠 Low to medium, after `recipe` |
| Done | `--draw-recipe` | Draws a recipe without running it, including its side recipes | None | 🟠 Low to medium |

`test3.yaml`, `test4.yaml` and `test5.yaml` show them working with some free public APIs.

## What each output needs

🟢 easy, 🟠 some work, 🔴 hard, ➖ doesn't apply. These were estimates from before any of it was built.

| Output | `recipe` | `fork` | `--draw-recipe` |
|---|---|---|---|
| Progress lines | 🟢 | 🟢 | ➖ |
| Result (JSON) | 🟢 | 🟢 | ➖ |
| Sequence diagram | 🟢 | 🟠 | 🟠 |
| Diagram of a fail | 🟢 | 🟢 | ➖ |
| Railway page (`--html-file`) | 🟢 | 🟠 | 🟠 |
| Graph page (`--graph-file .html`) | 🟢 | 🟠 | 🟠 |
| Graph notation (`.dot`, `.gv`) | 🟢 | 🟠 | 🟢 |
| Images (`.svg`, `.png`) | 🟢 | 🟠 | 🟢 |
| `--live`, side run framed when it ends | 🟢 | 🟠 | ➖ |
| `--live`, link to watch the side run | 🟠 | 🟠 | ➖ |

- `fork` is mostly amber because its trail should be seen leaving the main line. Drawn in line like any other step, those rows would be green, apart from the live link.
- `--draw-recipe` is amber where the output is built around times and data, which it doesn't have.

## What the words mean

- **Side recipe:** the other recipe's file. **Side run:** one run of it.
- **`recipe` comes back.** It's like calling a function. Its result is the next step's model.
- **`fork` goes off on a new trail.** The main recipe never sees its result.
- **Join isn't a step of its own.** A fan-out inside a side recipe ends with that recipe, so a `recipe` step gives the next step one list of all the results.

## Decisions

- **A side run is a complete run of its own, inside the same program.** The first idea was to put the other steps inside the main run's tree, but everything that reads the tree expects a step's children to be what comes after it. Starting another PlainSequencer also works, and can be done with a `run` step, but it takes about half a second each time, and its `--args` can be seen in the computer's list of programs.
- **The main recipe waits for a fork.** Running both at once would be truer to the name, but the output and saved files would be harder to follow, and nothing in a run joins up again to wait for it.
- **A fork that fails doesn't stop the main recipe, but the whole run counts as failed.** So a broken trail is never missed. A `recipe` step that fails stops things like any other step.
- **Each step lists the `args` it passes in.** The side recipe sees them as `{{args.name}}`, so the same file also works by itself from the command line. It gets the step's model too, as it would from `--stdin-model`.
- **The `file` is plain text, not a template.** So side recipes are loaded and checked before anything runs, and can be drawn by `--draw-recipe`.
- **The web pages hold the side run's page in a frame.** It is copied into the main page, which is still one file that needs nothing else. It's the railway page, at about 10 KB, as an interactive graph adds about 1 MB.
- **`--live` links to a page for each side run.** Drawing a side run inside the main live graph was the only hard part. A page that follows one run is what there is already. The link is for watching, and the frame that replaces it at the end is what you keep.
- **Images and the sequence diagram show a side run as one step**, because they can't hold a frame.
- **`--draw-recipe` marks a fan-out as "for each of" its list**, because the number of items isn't known yet. Steps show their settings instead of data.

## What changed while building it

- **An item that fails part way no longer leaves a stray value in the results.** With `1, 2, 3`, where a check fails for 2, a later step that multiplies by ten used to give `10, 2, 30` with `is_output_after_failure`. Now it gives `10, 30`, in any recipe.
- **`{{fan_out_no}}` carries on inside a side run**, so files named after it still don't clash.
- **A side run shares cookies with the main run**, so a side recipe can sign in for it. Saved browser sessions stay in the recipe that saved them.
