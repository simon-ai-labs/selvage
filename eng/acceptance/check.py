#!/usr/bin/env python3
"""Compares one acceptance build with what is expected of every single method.

  check.py <expected.tsv> <variant> <output directory> <exit code of the build> <project name> [--record] [--optimised]

<output directory> holds build.log and net11-release/result.json of the build. expected.tsv has one line per
method of the project, separated by tabs:

  variant  signature  verdict  source  input

  verdict  proven, or refuted; then the last two columns are "-" or name
  source   file and line where the build must report the refutation, for example Amounts.cs:28
  input    the inputs of the counterexample as the build prints them, for example total = 0, paid = 1

The build is accepted only if the structured result names exactly the expected methods, each once and with its
verdict, if every refutation has these inputs and stands in the build log at this source line with the same
inputs, if the log contains no other error, and if exit code and release decision fit. A number of messages
that happens to be right proves nothing.

--optimised is for a build without Optimize, such as Debug: its messages must speak of "the optimised form", those of
every other build of "the DLL" (ADR-41).

--record prints the lines of this build in the format of expected.tsv, for review; it accepts nothing.
Exit code 0 only if everything matches.
"""
import json
import os
import re
import sys

PROFILE = "net11-release"
ERROR = re.compile(r"^\s*(?:\d+>)?(?P<origin>.*?)\s*:\s*(?:[\w ]+ )?error (?P<code>[A-Z]+\d+)\s*:\s*(?P<text>.*?)\s*(?:\[[^\[\]]*proj(?:::[^\[\]]*)?\])?\s*$")
PLACE = re.compile(r"^(?P<file>.*)\((?P<line>\d+),\d+\)$")
REFUTED = re.compile(r"^Method (?P<title>\S+(?: \(constructor\))?) is refuted\. Input \((?P<input>.*?)\): (?P<form>the DLL|the optimised form) ")
PART = re.compile(r'(?:"(?:[^"\\]|\\.)*"|\{(?:"(?:[^"\\]|\\.)*"|[^"}])*\}|(?!, ).)+')
# The summary errors of the build target itself: SEL2000 follows from the refuted methods.
SUMMARY = "SEL2000"


def read_expected(path, variant):
    """The expected methods of a variant: signature -> (verdict, source, input)."""
    methods, problems = {}, []
    with open(path, encoding="utf-8") as file:
        for number, line in enumerate(file, 1):
            line = line.rstrip("\r\n")
            if not line or line.startswith("#"):
                continue
            columns = line.split("\t")
            if len(columns) != 5 or columns[2] not in ("proven", "refuted"):
                problems.append(f"{path}:{number}: not a valid line")
            elif columns[0] == variant:
                if columns[1] in methods:
                    problems.append(f"{path}:{number}: {columns[1]} is expected twice")
                methods[columns[1]] = (columns[2], columns[3], columns[4])
    if not methods:
        problems.append(f"{path}: no method is expected for {variant}")
    return methods, problems


def source_name(path):
    return re.split(r"[\\/]", path)[-1]


def errors_of(log):
    """The different errors of a build log. MSBuild repeats them in its summary."""
    found = {}
    for line in log.splitlines():
        match = ERROR.match(line)
        if match:
            found.setdefault((match["origin"].strip(), match["code"], match["text"]), None)
    return list(found)


def title_of(signature):
    owner, name = signature.split("(", 1)[0].split("::", 1)
    return re.split(r"[ ./+]", owner)[-1] + " (constructor)" if name == ".ctor" else name


def refutations_of(errors, form):
    """Splits the errors into refuted methods (title, file:line, input, code) and everything else, also a refutation of another form."""
    refuted, other = [], []
    for origin, code, text in errors:
        place, message = PLACE.match(origin), REFUTED.match(text)
        if code in ("SEL2001", "SEL2003") and place and message and message["form"] == form:
            refuted.append((message["title"], f"{source_name(place['file'])}:{place['line']}", message["input"], code))
        elif code != SUMMARY:
            other.append(f"{origin}: {code}: {text}")
    return refuted, other


def values(text):
    """The bare values of "a = 1, b = 2"; enum members carry their number as "Name (3)". A comma in a text or in a collection separates nothing."""
    return [] if text == "" else [part.split(" = ", 1)[-1] for part in PART.findall(text)]


def same_value(shown, raw):
    """A shown input against the raw argument of the result: 5 / 5, true / true, Red (0) / 0. For a rule about objects
    the raw argument names its place, as in this._balance = 5."""
    raw = raw.split(" = ", 1)[-1]
    return shown.lower() == raw.lower() or shown.endswith(f"({raw})") or shown.startswith(f"{raw} (no name in ")


def compare(expected, result, log, exit_code, project, form="the DLL"):
    """All deviations of a build from what is expected; an empty list accepts it."""
    problems = []
    refuted, other = refutations_of(errors_of(log), form)
    results = {}
    for entry in result.get("results", []):
        signature = (entry.get("subject") or {}).get("signature") or f"(no subject: {entry.get('title') or entry.get('rule')})"
        if signature in results:
            problems.append(f"{signature}: more than one result")
        results[signature] = entry
    problems += [f"{s}: no result" for s in expected if s not in results]
    problems += [f"{s}: result for a method that is not expected" for s in results if s not in expected]
    problems += [f"problem of the run: {p}" for p in result.get("problems", [])]
    problems += [f"further error: {o}" for o in other]

    open_messages = list(refuted)
    for signature, (verdict, source, shown) in expected.items():
        entry = results.get(signature)
        if entry is None:
            continue
        status = entry.get("status")
        if status != verdict.capitalize():
            problems.append(f"{signature}: {status} ({entry.get('code')}), expected {verdict}")
            continue
        if verdict == "proven":
            continue
        raw = (entry.get("counterexample") or {}).get("args")
        inputs = values(shown)
        if raw is None or len(raw) != len(inputs) or not all(same_value(a, b) for a, b in zip(inputs, raw)):
            problems.append(f"{signature}: counterexample {raw}, expected ({shown})")
        message = (title_of(signature), source, shown, entry.get("code"))
        if message in open_messages:
            open_messages.remove(message)
        else:
            near = [m for m in refuted if m[0] == message[0]]
            problems.append(f"{signature}: the build does not report {source} with input ({shown})" + (f"; it reports {near}" if near else ""))
    problems += [f"refutation that is not expected: {m}" for m in open_messages]

    broken = any(verdict == "refuted" for verdict, _, _ in expected.values())
    if broken and (exit_code == 0 or result.get("released") is not False or result.get("exitCode") != 2):
        problems.append(f"the build must fail as refuted (exit code {exit_code}, released {result.get('released')}, result code {result.get('exitCode')})")
    if not broken and (exit_code != 0 or result.get("released") is not True or f"Selvage: all rules of {project} are proven" not in log):
        problems.append(f"the build must be released (exit code {exit_code}, released {result.get('released')})")
    return problems


def record(variant, result, log, form):
    """The lines of expected.tsv that this build would satisfy."""
    refuted, _ = refutations_of(errors_of(log), form)
    lines = []
    for entry in result["results"]:
        signature = entry["subject"]["signature"]
        if entry["status"] == "Proven":
            lines.append("\t".join([variant, signature, "proven", "-", "-"]))
            continue
        raw = (entry.get("counterexample") or {}).get("args", [])
        for message in refuted:
            inputs = values(message[2])
            if message[0] == title_of(signature) and message[3] == entry.get("code") and len(inputs) == len(raw) and all(map(same_value, inputs, raw)):
                lines.append("\t".join([variant, signature, "refuted", message[1], message[2]]))
    return lines


def main(arguments):
    recording = "--record" in arguments
    form = "the optimised form" if "--optimised" in arguments else "the DLL"
    arguments = [a for a in arguments if a not in ("--record", "--optimised")]
    if len(arguments) != 5:
        print(__doc__, file=sys.stderr)
        return 1
    path, variant, directory, exit_code, project = arguments
    try:
        with open(os.path.join(directory, "build.log"), encoding="utf-8", errors="replace") as file:
            log = file.read()
        with open(os.path.join(directory, PROFILE, "result.json"), encoding="utf-8") as file:
            result = json.load(file)
    except (OSError, json.JSONDecodeError) as error:
        print(f"FAIL {project} {variant}: no result ({error})")
        return 1
    if recording:
        print("\n".join(record(variant, result, log, form)))
        return 0
    expected, problems = read_expected(path, variant)
    problems += compare(expected, result, log, int(exit_code), project, form)
    if problems:
        print(f"FAIL {project} {variant}:")
        print("\n".join("  " + p for p in problems))
        return 1
    broken = {s: e for s, e in expected.items() if e[0] == "refuted"}
    print(f"ok   {project} {variant}: {len(expected) - len(broken)} proven, {len(broken)} refuted, as expected")
    for signature, (_, source, shown) in broken.items():
        print(f"       {title_of(signature)} {source} Input ({shown})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
