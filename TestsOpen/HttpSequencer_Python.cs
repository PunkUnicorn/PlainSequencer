using FluentAssertions;
using PlainSequencer.Options;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// The python step. These need Python installed, as python on Windows or python3 on Linux.
    /// </summary>
    public class HttpSequencer_Python : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"PlainSequencer-{Guid.NewGuid():N}");

        public HttpSequencer_Python() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        private string InFolder(string name) => Path.Combine(folder, name).Replace('\\', '/');

        private string WriteFile(string name, string text)
        {
            File.WriteAllText(InFolder(name), text, new UTF8Encoding(false));
            return InFolder(name);
        }

        private RecipeRunner.Result Run(string yaml, params string[] args) =>
            RecipeRunner.Run(new CommandLineOptions { YamlFile = WriteFile("recipe.yaml", yaml), IsVerbose = true, Args = args.Any() ? args : null });

        /// <summary>A recipe with one python step, which has this code</summary>
        private static string Code(string code, string settings = "") =>
            $"sequence:\n  - name: calculate\n{settings}    python:\n      code: |\n        {code.Replace("\r", "").Replace("\n", "\n        ")}\n";

        [Fact]
        public void Code_GetsModelArgsAndVariables_AndSetsTheResult()
        {
            var result = Run(@"
sequence:
  - name: people
    transform:
      new_model_template: '[ { ""name"": ""Ann"", ""age"": 31 }, { ""name"": ""Bob"", ""age"": 40 } ]'
    new_variables:
      - key: city
        value: Rome
  - name: average
    python:
      code: |
        old = [p for p in model if p['age'] >= int(args['min_age'])]
        result = {'city': variables['city'], 'average': sum(p['age'] for p in model) / len(model), 'names': [p['name'] for p in old]}
  - name: use it
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model.city}} {{model.average}} {{model.names[0]}}'
", "min_age=35");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("Rome 35.5 Bob");
        }

        /// <summary>
        /// In the real program, as it is set up separately from the tests. Each python waits for the others to start, so they have to be running at the same time
        /// </summary>
        [Fact]
        public void ItemsAtOnce_InTheRealProgram_EachGetTheirOwnData_InOrder()
        {
            var recipe = WriteFile("recipe.yaml", @"
sequence:
  - name: meet
    is_fan_out: true
    fan_out_model: '{{1..3}}'
    fan_out_max_at_once: 3
    python:
      code: |
        import os, time
        open(f'{args[""folder""]}/here {model}', 'w').close()
        give_up = time.time() + 30
        while len([name for name in os.listdir(args['folder']) if name.startswith('here ')]) < 3:
            if time.time() > give_up:
                raise Exception('The others never came')
            time.sleep(0.05)
        result = {'id': model}
    new_variables:
      - key: who
        value: '{{model}}'
  - name: after
    transform:
      is_new_model_plain_text: true
      new_model_template: '{{model.id}} {{who}} {{prev_step.peer_index}}'
");
            using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(PlainSequencer.Program).Assembly.Location}\" -y \"{recipe}\" --quiet --graph-file \"{InFolder("run.dot")}\" --args \"folder={InFolder("")}\"")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();

            process.ExitCode.Should().Be(0, error);
            Newtonsoft.Json.Linq.JArray.Parse(output.Result).Select(item => (string)item).Should().Equal("1 1 1", "2 2 2", "3 3 3");

            var steps = File.ReadAllLines(InFolder("run.dot")).Where(line => line.Contains("python")).ToArray();
            steps.Should().HaveCount(3);
            for (var i = 0; i < 3; i++)
                steps[i].Should().Contain($"{i + 1} of 3");
        }

        [Fact]
        public void Text_KeepsOtherAlphabets()
        {
            var result = Run("sequence:\n  - name: a\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: 'περὶ'\n  - name: b\n    python:\n      code: |\n        print('printed ' + model)\n        result = model + ' Zoë 日本 😀'\n");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("περὶ Zoë 日本 😀");
            result.Progress.Should().Contain("printed περὶ");
        }

        [Fact]
        public void Printing_IsANote_AndNotTheResult()
        {
            var result = Run(Code("import os, sys\nprint('from print')\nos.system('echo from another program')\nsys.stdout.write('no newline')\nresult = 'just this'"));

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Trim().Should().Be("\"just this\"");
            result.Progress.Should().ContainAll("from print", "from another program", "no newline");
        }

        [Fact]
        public void File_SetsTheResult()
        {
            WriteFile("double.py", "if __name__ == '__main__':\n    result = [__file__[-9:], 21 * 2]\n");

            var result = Run($"command_directory: '{folder}'\nsequence:\n  - name: a\n    python:\n      file: 'double.py'\n");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().ContainAll("double.py", "42");
        }

        [Fact]
        public void FileAndCode_CodeUsesTheFile_AndItsResultWins()
        {
            WriteFile("other.py", "bonus = 5\n");
            var file = WriteFile("scoring.py", "import other\nresult = 'from the file'\ndef score(n):\n    return n * 10 + other.bonus\nif __name__ == '__main__':\n    raise Exception('not when there is code')\n");

            var result = Run($"sequence:\n  - name: a\n    is_fan_out: true\n    fan_out_model: '{{{{1..2}}}}'\n    python:\n      file: '{file}'\n      code: |\n        result = {{'score': score(model), 'name': __name__}}\n");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().ContainAll("15", "25", "__main__").And.NotContain("from the file");
        }

        [Fact]
        public void FileAndCode_FilesResultIsUsed_IfTheCodeDoesntSetOne()
        {
            var file = WriteFile("first.py", "result = [1]\n");

            var result = Run($"sequence:\n  - name: a\n    python:\n      file: '{file}'\n      code: result.append(2)\n    new_variables:\n      - key: size\n        value: '{{{{this_model.size}}}}'\n  - name: b\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: 'size {{{{size}}}}'\n");

            result.Output.Should().Contain("size 2", result.Error);
        }

        [Fact]
        public void Mistake_FailsTheStep_AndSaysWhere()
        {
            var result = Run(Code("ages = []\nresult = sum(ages) / len(ages)"));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll("ZeroDivisionError: division by zero", "File \"calculate\", line 2", "result = sum(ages) / len(ages)").And.NotContain("execute(");
        }

        [Fact]
        public void MistakeInTheFile_NamesTheFile()
        {
            var file = WriteFile("broken.py", "def go():\n    raise ValueError('oh no')\n");

            var result = Run($"sequence:\n  - name: calculate\n    python:\n      file: '{file}'\n      code: go()\n");

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().ContainAll("ValueError: oh no", "File \"calculate\", line 1", "broken.py\", line 2");
        }

        [Theory]
        [InlineData("x = 1", "didn't set result")]
        [InlineData("result = (1 +", "SyntaxError")]
        [InlineData("from datetime import date\nresult = date(2026, 12, 31)", "can't be turned into json")]
        [InlineData("result = float('nan')", "can't be turned into json")]
        [InlineData("result = 1\nimport sys\nsys.exit(3)", "sys.exit(3)")]
        [InlineData("import os\nos._exit(4)", "exitcode: 4")]
        public void CodeWithoutAUsableResult_Fails(string code, string error)
        {
            var result = Run(Code(code));

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain(error);
        }

        [Fact]
        public void ExitingWithoutAnError_KeepsTheResult()
        {
            Run(Code("import sys\nresult = 'done'\nsys.exit(0)")).Output.Trim().Should().Be("\"done\"");
        }

        [Theory]
        [InlineData("None", "null")]
        [InlineData("[]", "[]")]
        [InlineData("'line 1\\nline 2'", "line 2")]
        [InlineData("model", "null")]
        public void Result_CanBeAnythingInJson(string value, string expected)
        {
            var result = Run(Code($"result = {value}") + "  - name: show\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: 'got {{model | object.to_json}}'\n");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("got").And.Contain(expected);
        }

        [Fact]
        public void BigModels_GoBothWays()
        {
            var result = Run(Code("result = ['x' * 100] * 50000") + "  - name: back\n    python:\n      code: 'result = [len(model), len(model[-1])]'\n  - name: show\n    transform:\n      is_new_model_plain_text: true\n      new_model_template: '{{model[0]}} by {{model[1]}}'\n");

            result.Output.Should().Contain("50000 by 100", result.Error);
        }

        [Fact]
        public void Braces_ArePythonsOwn()
        {
            Run(Code("n = 3\nresult = f'{n}' + '{{n}}'")).Output.Trim().Should().Be("\"3{{n}}\"");
        }

        [Fact]
        public void FileInTheCommandDirectory_DoesntReplacePythonsOwn()
        {
            WriteFile("json.py", "raise Exception('the wrong json')\n");

            var result = Run($"command_directory: '{folder}'\n" + Code("result = 'fine'"));

            result.Output.Should().Contain("fine", result.Error);
        }

        [Fact]
        public void Classes_CanBeUsedByLibrariesThatLookUpTheirModule()
        {
            var result = Run(Code("from __future__ import annotations\nimport dataclasses, pickle\n@dataclasses.dataclass\nclass Dog:\n    name: str\nresult = dataclasses.asdict(pickle.loads(pickle.dumps(Dog('Biscuit'))))['name']"));

            result.Output.Trim().Should().Be("\"Biscuit\"", result.Error);
        }

        [Fact]
        public void FailHole_HasTheSameNamesAsTemplates()
        {
            Run(@"
fail_hole:
  is_fail_to_sequence: true
  sequence:
    - name: explain
      python:
        code: |
          result = model['step']['name'] + ': ' + model['step']['fail_message'] + ' ' + str(model['command_args']['is_quiet'])
        save:
          filename: '{{args.folder}}/why.txt'
sequence:
  - name: first
    check: { pass_template: 'false', fail_info_template: 'told you so' }
", $"folder={InFolder("")}");

            File.ReadAllText(InFolder("why.txt")).Should().StartWith("first: ").And.Contain("told you so").And.EndWith("False");
        }

        [Fact]
        public void Retry_RunsItAgain()
        {
            var tries = InFolder("tries.txt");
            var result = Run(Code($"with open('{tries}', 'a+') as f:\n    f.write('x')\n    f.seek(0)\n    tries = len(f.read())\nassert tries == 3, f'try {{tries}}'\nresult = tries", "    max_retries: 3\n    retry_type: fast-backoff\n"));

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Trim().Should().Be("3");
        }

        [Fact]
        public void Save_HasTheResult()
        {
            Run($"working_directory: '{folder}'\nsequence:\n  - name: a\n    python:\n      code: \"result = {{'name': 'Ann'}}\"\n      save:\n        filename: '{{{{this_model.name}}}}.json'\n")
                .IsSuccess.Should().BeTrue();

            File.ReadAllText(InFolder("Ann.json")).Should().Contain("\"name\"");
        }

        [Theory]
        [InlineData("out")]
        [InlineData("")]
        public void WorkingDirectory_IsWhereSavesGo_NotWhereItRuns(string name)
        {
            // The folder isn't there yet, and if it's left out then it's where PlainSequencer was started
            var expected = name.Length > 0 ? InFolder(name) : Directory.GetCurrentDirectory();
            var setting = name.Length > 0 ? $"working_directory: '{expected}'\n" : "";

            var result = Run($"{setting}command_directory: '{folder}'\n" + Code("import os\nresult = [os.path.samefile(working_directory, args['expected']), os.path.samefile(os.getcwd(), args['folder'])]"),
                $"expected={expected}", $"folder={folder}");

            result.IsSuccess.Should().BeTrue(result.Error);
            result.Output.Should().Contain("true").And.NotContain("false");
        }

        [Fact]
        public void NothingToRun_Fails()
        {
            Run("sequence:\n  - name: a\n    python:\n      exec: python\n").Error.Should().Contain("There is no python to run");
        }

        [Theory]
        [InlineData("python_exec: no-such-python\n", "")]
        [InlineData("python_exec: '{{args.unused}}'\n", "      exec: no-such-python\n")]
        public void PythonThatIsntThere_SaysHowToChooseAnother(string recipeSetting, string stepSetting)
        {
            Run(recipeSetting + Code("result = 1") + stepSetting).Error.Should().ContainAll("Couldn't start python as 'no-such-python'", "python_exec");
        }
    }
}
