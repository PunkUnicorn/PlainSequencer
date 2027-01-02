# Runs a python step. PlainSequencer passes this to python's -c, and what to run through stdin.
# It replies on stdout with "ok" then the result as json, or "error" then what went wrong. Works with Python 3.7 or later
import sys

# Python looks in the current folder first, which could have a file with the same name as one of these
folders, sys.path = sys.path, [folder for folder in sys.path if folder]
import json, linecache, os, tokenize, traceback, types
sys.path = folders


class StepError(Exception):
    pass


def run(given):
    file, code = given["file"], given["code"]

    # A real module, because some libraries look up the one that a class or function came from
    module = types.ModuleType("__main__")
    scope = module.__dict__
    scope.update(model=given["model"], args=given["args"], variables=given["variables"], working_directory=given["working_directory"])
    sys.modules["__main__"] = module
    sys.argv = [file or given["name"]]

    if file:
        # As it is for a script that is run in the usual way
        sys.path.insert(0, os.path.dirname(file))
        scope["__file__"] = file

        # With code as well, the file is there to be used by it, as if it was imported
        if code:
            scope["__name__"] = os.path.splitext(os.path.basename(file))[0]
            sys.modules.setdefault(scope["__name__"], module)

        with tokenize.open(file) as source:
            execute(source.read(), file, scope)

    if code:
        scope["__name__"] = "__main__"

        # So that errors can show the line
        linecache.cache[given["name"]] = (len(code), None, code.splitlines(True), given["name"])
        execute(code, given["name"], scope)

    if "result" not in scope:
        raise StepError("The python didn't set result. To pass on what it was given, use: result = model")

    try:
        return json.dumps(scope["result"], ensure_ascii=False, allow_nan=False).encode("utf-8")
    except Exception as e:
        raise StepError(f"The result can't be turned into json: {e}")


def execute(source, name, scope):
    try:
        exec(compile(source, name, "exec", dont_inherit=True), scope)
    except SystemExit as e:
        # Scripts often finish with sys.exit(0)
        if e.code not in (None, 0):
            raise StepError(f"The python stopped with sys.exit({e.code!r})")


def describe(e, names):
    if isinstance(e, StepError):
        return str(e)

    # Leave out the parts of this wrapper that led to it
    trace = e.__traceback__
    while trace and trace.tb_frame.f_code.co_filename not in names:
        trace = trace.tb_next

    summary = traceback.format_exception_only(type(e), e)[-1].strip()
    return summary + "\n" + "".join(traceback.format_exception(type(e), e, trace)).strip()


given = json.loads(sys.stdin.buffer.read().decode("utf-8"))

# Only the reply goes to stdout. Anything printed goes to stderr instead, even by other programs that this starts
reply = os.fdopen(os.dup(1), "wb")
os.dup2(2, 1)
for stream in (sys.stdout, sys.stderr):
    stream.reconfigure(encoding="utf-8", errors="backslashreplace", line_buffering=True)

wrapper = sys.modules["__main__"]
try:
    answer = b"ok\n" + run(given)
except Exception as e:
    answer = b"error\n" + describe(e, (given["file"], given["name"])).encode("utf-8", "backslashreplace")

reply.write(answer)
reply.close()
