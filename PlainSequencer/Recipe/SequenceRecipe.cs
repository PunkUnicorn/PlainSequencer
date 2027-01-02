using PlainSequencer.Scriban;
using PlainSequencer.Stuff;
using System.Collections.Generic;

namespace PlainSequencer.Recipe
{
    public class SequenceRecipe
	{
		/// <summary>
		/// The title of the diagram, web page and graph. They have a usual one if it's left out or blank.
		/// A scriban template with run_id, args, command_args, start_directory, is_windows and now
		/// </summary>
		public string name;

		/// <summary>
		/// False to return nothing on a failure, True to get all available results despite failures
		/// </summary>
        public bool is_output_after_failure;

        //public KeyVlueList header { get; set; }
        /// <summary>
        /// How long to wait for each http reply. 90 seconds if left out
        /// </summary>
        public int? client_timeout_seconds { get; set; }
		/// <summary>
		/// Folder that the recipe's saves and loads use, instead of the one PlainSequencer was started in. Saves make it if it doesn't exist.
		/// A save's own working_directory is relative to this. Full paths are left alone.
		/// If left out in a recipe that another one runs, it is the other one's.
		/// A scriban template with run_id, args, command_args, start_directory, is_windows and now.
		/// </summary>
		public string working_directory { get; set; }
		/// <summary>
		/// Folder that run and python steps run in, and where their programs and python files are looked for first. Made if it doesn't exist.
		/// If left out it is the folder PlainSequencer was started in, whatever the working_directory is,
		/// or in a recipe that another one runs, the other one's.
		/// A scriban template, with the same as working_directory has, and working_directory itself
		/// </summary>
		public string command_directory { get; set; }
		/// <summary>
		/// The Python that python steps use, unless they have an exec of their own. A scriban template.
		/// If left out it is python, or python3 on Linux and Mac
		/// </summary>
		public string python_exec { get; set; }
		/// <summary>
		/// The installed browser that browser steps use, such as msedge or chrome. A scriban template.
		/// If left out it is msedge on Windows, and chrome on Linux and Mac
		/// </summary>
		public string browser_channel { get; set; }
		/// <summary>
		/// The full path of another browser's program for browser steps to use, instead of a browser_channel. This is Playwright's executablePath. A scriban template.
		/// It has to be based on Chromium, so not Firefox or Safari. If left out or blank, it is as if neither was set.
		/// To give it on the command line, use {{args.browser}}, which is blank if it isn't given
		/// </summary>
		public string browser_executable_path { get; set; }

		public class FailHole
		{
			/// <summary>
			/// True to not write fails to stderr
			/// </summary>
			public bool is_silent_on_stderr { get; set; }
			/// <summary>
			/// What is written to stderr for each step that fails. By default it is a diagram of the steps that led to it
			/// </summary>
			public string stderr_template { get; set; } = @"{{if !command_args.is_no_expandable}}expandable+ {{step.name}} {{if step.peer_index > 0;}}FanOut#{{step.peer_index; end}}
{{end}}{{step.sequence_diagram_notation}}{{if !command_args.is_no_expandable}}
end{{end}}";
			/// <summary>
			/// True to run the sequence below for each step that fails. Having the sequence without this is a mistake, but false turns it off
			/// </summary>
			public bool is_fail_to_sequence { get => isFailToSequence ?? false; set => isFailToSequence = value; }
			private bool? isFailToSequence;
			/// <summary>Only to tell a mistake from a choice. A method, because a property would be a setting</summary>
			public bool IsFailToSequenceLeftOut() => isFailToSequence is null;
			public List<SequenceItem> sequence { get; set; }
        }
		public FailHole fail_hole { get; set; }
		/// <summary>
		/// What this run is called, such as in the progress. If left out or blank it is 8 random letters and numbers.
		/// A scriban template with args, command_args, start_directory, is_windows and now.
		/// To give it on the command line, use {{args.run}}, which is blank if it isn't given
		/// </summary>
		public string run_id { get; set; }
		public List<SequenceItem> sequence { get; set; }
	}

	/*
		Scriban substitute strings have access to this model:
            now = $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToShortTimeString()}";
            run_id = the recipe's run_id, or else 8 random letters and numbers
            working_directory = the recipe's working_directory, as a full path, or blank if it doesn't have one
            command_directory = the folder that commands run in, as a full path
            start_directory = the folder PlainSequencer was started in, such as to load {{start_directory}}/people.csv
            is_windows = whether this computer runs Windows, such as for {{if is_windows}}cmd{{else}}sh{{end}}
            command_args 
				.is_std_in
				.is_std_in_model
				.json_file
				.yaml_file
				.direct
				.args (args below is easier to use)
				.args_files
				.is_quiet
				.is_verbose
				.progress_file
				.is_errors_to_std_out
				.is_no_expandable
				.html_file
				.graph_files
				.hide
            args = the command line's --args, with any from --args-file, by name, such as args.output
            model = model from the previous step, or from stdin for the first step with --stdin-model. In the fail hole's first step, it is all of this as the failed step had it,
                such as model.step.fail_message
            this_model = this step's result, which the next step gets as its model. Only in new_variables, repeat_until and repeat_model, and in the save and saves
                of an http, run, load, check, transform, python, browser, recipe or ask, as the other templates are used before there is a result
            response = the http response. Only in an http step, in the same places as this_model. See Http below
            settings = this step's settings, as they are in the recipe, such as .name or .http.url
            step = what happened in this step, such as
                .model (what it was given), .action_result, .is_fail, .fail_message, .started, .action_execute_count
                .name, .peer_index, .peer_count, .parent, .children (its place in the run)
            peer_index = fan out index to separate many instances of the same sequence item. Starts at 1, or is 0 without a fan out
            fan_out_no = which item this is, in every step after a fan out too, such as 3, or 2-1 for the first item inside the second. Blank without a fan out.
                It's text, and goes by the lists' order, so it's the same every run if they are. In the fail hole, it is the failed step's
            repeat_no = which go this is, as a number from 1, in a step with repeat_until. If it runs another recipe, every step there has it too, unless it has a repeat_until of its own. 0 anywhere else
            prev_settings = the same as settings, for the step behind us
            prev_step = the same as step, for the step behind us
            next_settings = the settings of each step after this one, as a list
            unique_no = this step's own number, the same in all of its templates and retries. Each item of a fan out has its own, and so does its fan_out_model
            and any variables from the new_variables and loads of earlier steps. They can't have the name of anything here, which is an error. BuiltInNames.cs has the list for that

		Breadcrumb, display_title and display_model_title templates have the same model, except that anything in settings that is a template itself,
		in its http, run, load etc, has its filled in value. All but the breadcrumb of the http, run, load etc also have:
            breadcrumb = which item of a fan out this is, then the breadcrumb of the http, run, load etc
	*/


	/// <summary>The section of a step that says what kind it is, such as its http. Each kind is listed in StepType.cs</summary>
	public interface IStepSettings
	{
		string breadcrumb { get; }
	}

	/// <summary>A kind of step that can also save its result</summary>
	public interface IStepSettingsWithSaves : IStepSettings
	{
		Save save { get; }
		List<Save> saves { get; }
	}

	public class SequenceItem
	{
		[TextIs(TextKind.Plain)]
		public string name { get; set; }


		/// <summary>
		/// An emoji for this step in the sequence diagram, web page and graph. It goes before its name, and is the same for every item of a fan out, so it isn't a template
		/// </summary>
		[TextIs(TextKind.Plain)]
		public string display_icon { get; set; }
		/// <summary>
		/// A scriban template for what to call this step in the web page and graph, instead of its name, such as weather in {{model.city}}.
		/// In the sequence diagram it's the title of the step's notes, as each name there has a line of its own.
		/// It has the same as a breadcrumb has. It's only filled in once, as the step starts, so there is no this_model. If it's blank or has a mistake, the name is used
		/// </summary>
		[TextIs(TextKind.OnlyForShow)]
		public string display_title { get; set; }
		/// <summary>
		/// A scriban template for the text on the arrow into this step, and for what the web page calls each item if this step fans out.
		/// By default it sums up the model. It has the same as display_title has, and a mistake in it gives the default.
		/// With --no-expandable, and in the diagrams of fails, the arrow has all of the model instead
		/// </summary>
		[TextIs(TextKind.OnlyForShow)]
		public string display_model_title { get; set; }
		/// <summary>
		/// A scriban template for the filename of an image to show in the web pages, such as a chart that a python or run step makes. It can be a list of them.
		/// A single expression can give a list too, such as {{this_model.charts}}. Filenames are relative to the recipe's working_directory.
		/// It's worked out once the step has finished, even if it failed, and after the last go of a repeat_until. In it, this_model is the step's result.
		/// A file that is missing, or isn't an image, is a note in the page, and never fails the step. The same goes for a mistake in the template
		/// </summary>
		[TextIs(TextKind.OnlyForShow)]
		public OneOrMore display_image { get; set; }
		/// <summary>
		/// True to leave this step out of the sequence diagram, web page and graph, and join the arrows around it. It still runs, and is still counted.
		/// If it fails then it's drawn anyway. A step with is_fan_out can't be left out, as that is where the picture splits
		/// </summary>
		public bool is_display_off { get; set; }


		/// <summary>
		/// Scriban templates for the lines in the progress output when this step starts, and when it fails, succeeds or is skipped.
		/// In these, breadcrumb is the breadcrumb of the http, run, load etc below, after which item of a fan out this is.
		/// </summary>
		[TextIs(TextKind.OnlyForShow)]
		public string start_breadcrumb { get; set; } = "{{run_id}} - {{breadcrumb}} - Started";
		[TextIs(TextKind.OnlyForShow)]
		public string fail_breadcrumb { get; set; } = "{{run_id}} - {{breadcrumb}} - Failed";
		[TextIs(TextKind.OnlyForShow)]
		public string success_breadcrumb { get; set; } = "{{run_id}} - {{breadcrumb}} - Success";
		/// <summary>The only line for a step that is skipped. See <see cref="skip_if"/></summary>
		[TextIs(TextKind.OnlyForShow)]
		public string skip_breadcrumb { get; set; } = "{{run_id}} - {{breadcrumb}} - Skipped";


		/// <summary>
		/// A scriban template. If it gives true then this step does nothing, and the next one gets the model that this one was given.
		/// None of its new_variables are set, so later steps have any older values, or blank. Its saves aren't done either.
		/// False or blank runs the step as usual, and anything else is a fail. It's worked out once, before any retries.
		/// With is_fan_out it's worked out for each item, and the steps after it still run once for each
		/// </summary>
		public string skip_if { get; set; }


		/// <summary>
		/// Number of retries to do after a fail. See <see cref="retry_type"/> for the wait before each one.
		/// Saving over another item's file isn't retried, as it would only fail again
		/// </summary>
		public int? max_retries;

		/// <summary>
		/// How long to wait before each retry. The wait doubles each time
		/// slow-backoff (starts at 1 second, up to 30)
		/// fast-backoff (starts at a tenth of a second, up to 2 seconds)
		/// auto/null (slow backoff if 5 retries or less, else fast backoff)
		/// </summary>
		[TextIs(TextKind.Plain)]
		public string retry_type;

		/// <summary>
		/// A scriban template. The step runs again and again until this gives true, such as {{this_model.status == "ready"}}. False or blank is another go, and anything else is a fail.
		/// It's worked out after each go, so there is always at least one. In it, this_model is that go's result, and repeat_no is which go it was. The last go's result is the step's.
		/// Each go does all of the step, including its saves, and has its own retries. If one still fails after those then the step fails, without another go.
		/// Only for an http, run, python, browser, transform, recipe or ask, as the others would do the same thing each time, or have no result
		/// </summary>
		public string repeat_until { get; set; }
		/// <summary>
		/// A scriban template for the next go's model. The default is {{model}}, so every go has the same. Use {{this_model}} for each go to carry on from the last one's result.
		/// A single expression keeps its type, the same as in new_variables. Null is a fail
		/// </summary>
		public string repeat_model { get; set; }
		/// <summary>
		/// The most goes that repeat_until can have, including the first. 100 if left out. If it still isn't true after that then the step fails, without a retry
		/// </summary>
		public int? max_repeats { get; set; }
		/// <summary>
		/// How long to wait before each go after the first, such as to not flood an API. There is no wait if left out
		/// </summary>
		public int? repeat_wait_seconds { get; set; }

		/// <summary>
		/// True to fan out, which runs this step and those after it once for each item of a list, rather than once with the whole list.
		/// The list is the model, unless there is a <see cref="fan_out_model"/>
		/// </summary>
		public bool is_fan_out { get => isFanOut ?? false; set => isFanOut = value; }
		private bool? isFanOut;
		/// <summary>Only to tell a mistake from a choice. A method, because a property would be a setting</summary>
		public bool IsFanOutLeftOut() => isFanOut is null;
		/// <summary>
		/// A scriban template for the list that is_fan_out uses, such as {{model.results}} or {{csv}}. The default is {{model}}. The model is then each item of it.
		/// Text that is a json list works too, and anything else that isn't a list is one item.
		/// An empty list skips this step and those after it, and null is a fail
		/// </summary>
		public string fan_out_model { get; set; }
		/// <summary>
		/// How many items of this step's fan out can run at the same time. The default is 1, so one after another.
		/// Each item runs all of its later steps before the next item takes its place, and the results stay in the list's order.
		/// A fan out inside another has its own limit for each outer item, so 5 inside 5 can be 25 at once
		/// </summary>
		public int? fan_out_max_at_once { get; set; }
		/// <summary>
		/// If this step's result is a list, keep only this many from the start of it
		/// </summary>
		public int? take_only_n { get; set; }
		/// <summary>
		/// True to carry on with the next step if this one fails. The next step's model is then blank, and the run still counts as failed.
		/// After a recipe step it's whatever the other recipe gave, if that has is_output_after_failure. A fork always carries on
		/// </summary>
		public bool is_continue_on_failure { get; set; }


		/*
			A step has one of these, or none if it has is_fan_out or new_variables. It then only does those, and its result is the model it was given.
			RecipeChecker.cs makes sure of it, and StepType.cs has the list of them
		*/
		public Http http { get; set; }
		public Run run { get; set; }
		public Check check { get; set; }
		public Load load { get; set; }
		public Transform transform { get; set; }
		public Save save { get; set; }
		public Python python { get; set; }
		public Browser browser { get; set; }
		public RecipeStep recipe { get; set; }
		public Fork fork { get; set; }
		public Ask ask { get; set; }
		/* End of the kinds of step */

		/// <summary>The other recipe that this step runs, or null. A method, because a property would be a setting</summary>
		public SideRecipe GetSideRecipe() => (SideRecipe)recipe ?? fork;


		/// <summary>
		/// Scriban parsed name and value to add new variables after this step.
		/// Existing variables of the same name are overwritten, but a built-in name such as model or step is an error.
		/// Only set if the step succeeds. In these templates this_model is this step's result, and model is what the step was given.
		/// A value that is a single expression, like {{this_model.items}}, keeps its type, whatever spaces or new lines are around it.
		/// Anything else is text, even a number such as 5, which would need to be {{5}}.
		/// </summary>
		public NamedStringList new_variables { get; set;}
	}

	public class Transform : IStepSettingsWithSaves
    {
		/// <summary>
		/// Set to true for the result to be plain text, otherwise it will be deserialised into a data object
		/// </summary>
		public bool is_new_model_plain_text { get; set; }
		/// <summary>
		/// A scriban template to allow transformations of the model to a new format
		/// </summary>
		public string new_model_template { get; set; }
		public Save save { get; set; }
		public List<Save> saves { get; set; }
        [TextIs(TextKind.OnlyForShow)]
        public string breadcrumb { get; set; } = "{{settings.name}}";
    }

	/// <summary>Another recipe, which a recipe or fork step runs as a complete run of its own. Its first step gets this step's model</summary>
	public abstract class SideRecipe
	{
		/// <summary>
		/// The other recipe's yaml or json file, relative to the folder of the recipe that this is in. It isn't a template, so that it can be loaded and checked before anything runs
		/// </summary>
		[TextIs(TextKind.Plain)]
		public string file { get; set; }
		/// <summary>
		/// What the other recipe has as its args, such as {{args.city}}. The values are scriban templates, and are always text, the same as --args are.
		/// It doesn't have this recipe's own args or variables, unless they are given here
		/// </summary>
		[TextIs(TextKind.PlainKeys)]
		public NamedStringList args { get; set; }

		/// <summary>The file, once it has been loaded. Not public, so that it isn't a setting</summary>
		internal SequenceRecipe Loaded { get; set; }
	}

	/// <summary>
	/// Runs another recipe and comes back. Its result is this step's result, so a fan out in the other recipe comes back as one list.
	/// If the other recipe fails then so does this step
	/// </summary>
	public class RecipeStep : SideRecipe, IStepSettingsWithSaves
	{
		public Save save { get; set; }
		public List<Save> saves { get; set; }
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.recipe.file}}";
	}

	/// <summary>
	/// Runs another recipe to its end, then carries on with the model that this step was given. Nothing here gets the other recipe's result.
	/// If the other recipe fails then so does this step, but the next one still runs
	/// </summary>
	public class Fork : SideRecipe, IStepSettings
	{
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.fork.file}}";
	}

	/// <summary>
	/// Waits for a person to answer a question, such as a check that only they can do. Its result is the answer, as text.
	/// It's asked in the --live page and in the console, whichever there are, and the first answer is used.
	/// If there is neither, then the recipe doesn't start, unless there is a default_answer
	/// </summary>
	public class Ask : IStepSettingsWithSaves
	{
		public string question { get; set; }
		/// <summary>
		/// What the answer can be, as a list. A single expression can give a list too, such as {{model.names}}. They are text or numbers, and the same one twice is only there once.
		/// Leave it out for an answer that can be any text. A blank answer isn't one
		/// </summary>
		public OneOrMore choices { get; set; }
		/// <summary>
		/// The filename of an image to show beside the question, such as an earlier step's screenshot, or a list of them. Relative to the recipe's working_directory.
		/// In the console it's only the full path. One that can't be shown has a note instead, and never fails the step
		/// </summary>
		[TextIs(TextKind.OnlyForShow)]
		public OneOrMore picture { get; set; }
		/// <summary>
		/// Text to show with the question, such as a table or an API's reply. In the page it's in a box that scrolls, and every letter has the same width, so columns line up.
		/// A single expression that gives data, such as {{model}}, is laid out as json
		/// </summary>
		public string text { get; set; }
		/// <summary>
		/// The answer if nobody gives one within max_wait_seconds, or if there is nowhere to ask, such as in a build. It's also what an Enter by itself gives in the console.
		/// It has to be one of the choices, if there are any. If it's left out or blank, the step fails instead
		/// </summary>
		public string default_answer { get; set; }
		/// <summary>
		/// How long to wait for an answer, from when it's shown. If left out it waits for as long as it takes
		/// </summary>
		public int? max_wait_seconds { get; set; }
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}}";
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}

	public class Save : IStepSettings
	{
		/// <summary>
		/// Folder to save in, relative to the recipe's working_directory. Made if it doesn't exist
		/// </summary>
		public string working_directory { get; set; }
		/// <summary>
		/// Nothing is saved without this. Items of a fan out can't replace each other's files, so it needs fan_out_no in it, or <see cref="is_append"/>
		/// </summary>
		public string filename { get; set; }
		/// <summary>
		/// Leave it out to save the result of the step this save is part of. A step that is only a save has what it was given instead. Data is saved as json
		/// </summary>
		public string content_template { get; set; }
		/// <summary>
		/// True to save the exact bytes, such as a picture from an http reply. As part of another step, content_template is then ignored
		/// </summary>
		public bool is_content_binary { get; set; }
		/// <summary>
		/// True to add to what this run has already saved in the file, rather than replace it. The first save of a run starts the file again.
		/// The pieces are in the order of the fan outs' lists, whichever finished first, with nothing between them. A retry replaces its own piece
		/// </summary>
		public bool is_append { get; set; }
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.save.filename}}";
	}

	public class Check : IStepSettingsWithSaves
    {
		/// <summary>
		/// The step passes if this gives true, and fails if it gives false. Anything else is an error
		/// </summary>
		public string pass_template { get; set; }
		public bool IsPass(object model)
        {
			var answer = ScribanUtil.ScribanParse(pass_template, model);
			return bool.TryParse(answer, out var isPass)
				? isPass
				: throw new System.InvalidOperationException($"The pass_template has to give true or false, but gave '{answer.Trim()}'\npass_template: {pass_template}");
		}

		// combined with the step's start_breadcrumb, fail_breadcrumb and success_breadcrumb
		// TODO: add IsPass and FailMessage to the template model
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}}";
		/// <summary>
		/// Extra detail for the error when the check fails
		/// </summary>
		public string fail_info_template { get; set; }
		public string FailMessage(object model) => string.IsNullOrWhiteSpace(fail_info_template)
			? ""
			: ScribanUtil.ScribanParse(fail_info_template, model);
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}

	public class Run : IStepSettingsWithSaves
	{
		/// <summary>
		/// The program to run. It is looked for in the recipe's command_directory first, then as usual, such as on the path.
		/// It gets the model as json through stdin, and what it writes to stdout is the result. Both are utf-8,
		/// so on Windows its console is set to that, for programs such as cmd and PowerShell that write in whatever their console uses
		/// </summary>
		public string exec { get; set; }
		public string args { get; set; }
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.run.exec}}";
		/// <summary>
		/// True to not fail when the exit code isn't zero
		/// </summary>
		public bool is_ignore_exitcode { get; set; }
		/// <summary>
		/// True to fail if anything is written to stderr, whatever the exit code
		/// </summary>
		public bool is_fail_on_stderr { get; set; }
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}

	/// <summary>
	/// Python to run, in a process of its own. If there is both a file and code, the file runs first, and the code can use everything in it.
	/// They have:
	///   model, the same as in templates
	///   args, the command line's --args, with any from --args-file, by name, such as args["output"]. These are always text
	///   variables, from the new_variables and loads of earlier steps, by name, such as variables["csv"]
	///   working_directory, the full path of the folder for saves and loads. They run in the command_directory instead. It's the start_directory if the recipe doesn't have one
	/// They must set result, which is this step's result. It has to be something that json can hold, such as a list, a dictionary, text or a number.
	/// Anything printed goes in the step's notes, and an error fails the step
	/// </summary>
	public class Python : IStepSettingsWithSaves
	{
		/// <summary>
		/// Python to run. It isn't a template, because python uses braces itself
		/// </summary>
		[TextIs(TextKind.Plain)]
		public string code { get; set; }
		/// <summary>
		/// A python file to run, relative to the recipe's command_directory. A scriban template.
		/// Its __name__ is only __main__ if there is no code
		/// </summary>
		public string file { get; set; }
		/// <summary>
		/// The Python to use, such as one in a virtual environment. A scriban template. By default it is the recipe's python_exec
		/// </summary>
		public string exec { get; set; }
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.python.file}}";
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}

	/// <summary>
	/// Does things in a web browser that is already installed. Its result has everything that its actions read, by name.
	/// It needs an optional part of PlainSequencer, which is built by the PlainSequencer.JitBrowserStep project.
	/// Each attempt has a new page, which starts signed out unless there is a session.
	/// If it fails, how the page was is saved as a picture in the recipe's working_directory
	/// </summary>
	public class Browser : IStepSettingsWithSaves
	{
		/// <summary>
		/// The page to start at. A scriban template, as is everything else here that is text, except for names
		/// </summary>
		public string url { get; set; }
		/// <summary>
		/// What to do on the page, in order
		/// </summary>
		public List<BrowserAction> actions { get; set; }
		/// <summary>
		/// How long to wait for the page, and for each action. 30 seconds if left out
		/// </summary>
		public int? max_wait_seconds { get; set; }
		/// <summary>
		/// True to show the browser while it works
		/// </summary>
		public bool is_visible { get; set; }
		/// <summary>
		/// Start with the cookies and local storage of an earlier step's save_session, such as to still be signed in.
		/// It's the nearest one with this name in the steps that led to this one, so each item of a fan out has its own
		/// </summary>
		public string session { get; set; }
		/// <summary>
		/// A name to keep this step's cookies and local storage as, for later steps in this run. They are never saved to a file
		/// </summary>
		public string save_session { get; set; }
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.browser.url}}";
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}

	/// <summary>
	/// Each has one of these. They all wait for what they need to be on the page. Selectors are css, or any other that Playwright has, such as text=Sign in.
	/// Their templates also have read, which is what earlier actions in the same step read, by name, such as {{read.price}}
	/// </summary>
	public class BrowserAction
	{
		/// <summary>
		/// Replaces what is typed in something
		/// </summary>
		public BrowserFill fill { get; set; }
		/// <summary>
		/// Chooses from a dropdown
		/// </summary>
		public BrowserSelect select { get; set; }
		/// <summary>
		/// A selector for a check box or radio button to tick. If it is already ticked, it stays like that
		/// </summary>
		public string check { get; set; }
		/// <summary>
		/// A selector for a check box to untick. If it isn't ticked, it stays like that
		/// </summary>
		public string uncheck { get; set; }
		/// <summary>
		/// A selector
		/// </summary>
		public string click { get; set; }
		/// <summary>
		/// Presses a key
		/// </summary>
		public BrowserPress press { get; set; }
		/// <summary>
		/// A selector to move the mouse over, such as for a menu that then opens
		/// </summary>
		public string hover { get; set; }
		/// <summary>
		/// Drags one thing on to another
		/// </summary>
		public BrowserDrag drag { get; set; }
		/// <summary>
		/// A selector to wait for, until it can be seen
		/// </summary>
		public string wait_for { get; set; }
		/// <summary>
		/// Reads the text of one thing, or what is typed in it. It fails if there is more than one.
		/// A check box or radio button gives true or false. A dropdown gives the text of what is chosen, or a list of them if it allows more than one
		/// </summary>
		public BrowserRead read { get; set; }
		/// <summary>
		/// Reads a list, from everything that matches. It fails if there are none
		/// </summary>
		public BrowserRead read_all { get; set; }
		/// <summary>
		/// A filename to save what can be seen of the page, as a png, relative to the recipe's working_directory
		/// </summary>
		public string screenshot { get; set; }
	}

	public class BrowserFill
	{
		public string selector { get; set; }
		public string text { get; set; }
	}

	public class BrowserSelect
	{
		public string selector { get; set; }
		/// <summary>
		/// The text of each one to choose, or its value in the html. It fails if any are blank, or can't be chosen
		/// </summary>
		public List<string> options { get; set; }
	}

	public class BrowserPress
	{
		public string selector { get; set; }
		/// <summary>
		/// Such as Enter, Escape, ArrowDown or Control+A
		/// </summary>
		public string key { get; set; }
	}

	public class BrowserDrag
	{
		/// <summary>
		/// A selector for what to drag
		/// </summary>
		public string from { get; set; }
		/// <summary>
		/// A selector for where to drop it
		/// </summary>
		public string to { get; set; }
	}

	public class BrowserRead
	{
		public string selector { get; set; }
		/// <summary>
		/// What to call it in the step's result
		/// </summary>
		[TextIs(TextKind.Plain)]
		public string name { get; set; }
	}

	public class Load : IStepSettingsWithSaves
    {
		/// <summary>
		/// The variable that later steps can use for what was loaded. By default it is csv, json, text or binary, whichever was loaded.
		/// The model is passed on as it was. Existing variables with the same name are overwritten by newer ones, but a built-in name such as model or step is an error.
		/// </summary>
		[TextIs(TextKind.Plain)]
		public string variable_name;

        /* A load has one of these. More than one is an error, from RecipeChecker.cs */
        /// <summary>
        /// Csv filename to load
        /// </summary>
        public string csv { get; set; }
		/// <summary>
		/// JSON file to load
		/// </summary>
		public string json { get; set; }
		/// <summary>
		/// Text file to load. If it is json then it is loaded as data
		/// </summary>
		public string text { get; set; }
		/// <summary>
		/// File to load as bytes
		/// </summary>
		public string binary { get; set; }
		/* End of the kinds of file */

		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.load.csv}}{{settings.load.json}}{{settings.load.text}}{{settings.load.binary}}";
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}

	//public class HttpSave : Save
	//{
	//	public Save request { get; set; }
	//	public Save response { get; set; }


	//	//public string response_info_filename;

	// //      public string request_content_filename { get; set; }
	//	//public bool request_content_is_binary { get; set; }
	//	//public string response_content_filename { get; set; }
	//	//public bool response_content_is_binary { get; set; }
	//}

	/// <summary>Has a value or a file. More than one can have the same key, such as for several files</summary>
	public class FormEntry
	{
		/// <summary>
		/// The name of the field. One that is blank fails the step
		/// </summary>
		public string key { get; set; }
		/// <summary>
		/// Text. For a field with nothing in it, use ''
		/// </summary>
		public string value { get; set; }
		/// <summary>
		/// A file to upload, relative to the recipe's working_directory
		/// </summary>
		public string file { get; set; }
		/// <summary>
		/// What to say the file is called. If left out or blank it's the file's own name, without its folder
		/// </summary>
		public string filename { get; set; }
		/// <summary>
		/// What type to say it is. If left out or blank it goes by the file's own name, such as image/jpeg for a .jpg, and a value doesn't have one
		/// </summary>
		public string content_type { get; set; }
	}

	public class Http : IStepSettingsWithSaves
	{
		[TextIs(TextKind.OnlyForShow)]
		public string breadcrumb { get; set; } = "{{settings.name}} {{settings.http.url}}";
		private string methodAsWritten;
		/// <summary>
		/// Such as get, post, put, patch, delete, head or options, in capitals or not. Any other works too, apart from connect. get if left out or blank. A scriban template, as is everything else here that is text
		/// </summary>
		public string method { get => string.IsNullOrWhiteSpace(methodAsWritten) ? "get" : methodAsWritten.Trim(); set => methodAsWritten = value; }
		/// <summary>Only to tell a mistake from a choice. A method, because a property would be a setting</summary>
		public bool IsMethodLeftOut() => string.IsNullOrWhiteSpace(methodAsWritten);
		//public string base_url { get; set; }
		public string url { get; set; }
		/// <summary>
		/// The type of the body, such as application/json. Also what to accept, unless there is an accept header. text/plain if left out or blank.
		/// With a body_file it's the type of the file, and if left out or blank it goes by the file's name, such as image/jpeg for a .jpg. A form has a type of its own, so can't have this.
		/// With either of those, anything is accepted, unless there is an accept header
		/// </summary>
		public string content_type { get; set; }
		/// <summary>
		/// Added to the url. The keys are templates too, and one that is blank fails the step
		/// </summary>
		public NamedStringList query { get; set; }
		/// <summary>
		/// The keys are templates too, and one that is blank fails the step
		/// </summary>
		public NamedStringList header { get; set; }
		/// <summary>
		/// Sent with any method, even get
		/// </summary>
		public string body { get; set; }
		/// <summary>
		/// A file to send as the body, just as it is, such as a picture. Relative to the recipe's working_directory. A step can only have one of body, body_file and form
		/// </summary>
		public string body_file { get; set; }
		/// <summary>
		/// A form to send as the body, as a web page sends one that has files in it, which is multipart/form-data
		/// </summary>
		public List<FormEntry> form { get; set; }
		/// <summary>
		/// The statuses that the reply can have, such as 404 to check that something isn't there. Any other fails the step, even a 200.
		/// A status, all of a kind such as 4xx, a list of those, or any. If left out or blank, it's any success, which is 200 to 299.
		/// A single expression can give a list too, and text can have several with commas between them
		/// </summary>
		public OneOrMore expect_status { get; set; }
		// save is processed then also so are saves if any or all are populated.
		// Their templates also have this_model and response, as do new_variables, repeat_until, repeat_model and display_image in the same step:
		//   response.status, such as 200 or 404
		//   response.status_code, such as OK or NotFound
		//   response.reason_phrase
		//   response.is_success_status_code
		//   response.headers, by name in lower case, such as response.headers.location or response.headers["retry-after"]
		//   response.content_length
		//   response.content, the same as this_model
		//   response.request_message, a dotnet HttpRequestMessage, such as response.request_message.request_uri
		public Save save { get; set; }
		public List<Save> saves { get; set; }
	}
}
