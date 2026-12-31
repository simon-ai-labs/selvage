#!/usr/bin/env python3
"""The times of a run of the workflow verify, and of several, held against the budgets in budgets.json.

  times.py run <jobs.json> <directory-with-trx>...   one run as Markdown: every job, the slowest test methods, every test class
  times.py history <jobs.json>...                    median, 95th percentile, least and most of several runs

jobs.json is the answer of GET /repos/{owner}/{repo}/actions/runs/{id}/jobs?per_page=100. The script reads files and never the network.

A budget is a target. What is above it is marked and named in a notice, and the exit code does not depend on any time: the same job takes up to
1.7 times as long from one run to the next, so a limit would fail for reasons that no change caused. Exit code 1 only if a file is missing or no list of jobs.
"""
import argparse
import collections
import datetime
import json
import math
import pathlib
import statistics
import sys
import xml.etree.ElementTree as ET

BUDGETS = pathlib.Path(__file__).with_name("budgets.json")
SLOWEST = 20


def read_jobs(path):
    try:
        jobs = json.loads(pathlib.Path(path).read_text(encoding="utf-8")).get("jobs")
    except (OSError, ValueError, AttributeError) as error:
        sys.exit(f"Error: {path} cannot be read: {error}")
    if not jobs:
        sys.exit(f"Error: {path} names no jobs.")
    return jobs


def moment(text):
    return datetime.datetime.fromisoformat(text.replace("Z", "+00:00")) if text else None


def seconds_between(start, end):
    return None if start is None or end is None else (end - start).total_seconds()


def shown(seconds):
    """Minutes and seconds, as 1:05; a median can lie between two seconds."""
    if seconds is None:
        return ""
    minutes, rest = divmod(seconds, 60)
    return f"{int(minutes)}:{rest:04.1f}" if rest % 1 else f"{int(minutes)}:{int(rest):02}"


def base(name):
    """'verify / e2e (3)' is the part 3 of the job e2e, started by another workflow."""
    return name.rsplit(" / ", 1)[-1].split(" (", 1)[0]


def job_times(jobs):
    """Per job: name, wait for a machine and time, each None if the job has not come that far."""
    for job in jobs:
        created, started, completed = (moment(job.get(key)) for key in ("created_at", "started_at", "completed_at"))
        yield job, seconds_between(created, started), seconds_between(started, completed)


def run_time(jobs):
    """From the first job that was asked for to the last one that has ended."""
    ends = [moment(job["completed_at"]) for job in jobs if job.get("completed_at")]
    return seconds_between(min(moment(job["created_at"]) for job in jobs), max(ends)) if ends else None


def test_times(directories):
    """Seconds and number of results per class and method."""
    methods = collections.defaultdict(list)
    for directory in directories:
        if not pathlib.Path(directory).is_dir():
            sys.exit(f"Error: {directory} is no directory.")
        for path in sorted(pathlib.Path(directory).rglob("*.trx")):
            root = ET.parse(path).getroot()  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - reports written by the same run
            named = {}
            for test in root.iterfind(".//{*}UnitTest"):
                method = test.find("{*}TestMethod")
                if method is not None:
                    named[test.get("id")] = (method.get("className", "?").rsplit(".", 1)[-1], method.get("name", "?"))
            for result in root.iterfind(".//{*}UnitTestResult"):
                hours, minutes, seconds = (result.get("duration") or "0:0:0").split(":")
                methods[named.get(result.get("testId"), ("?", "?"))].append(int(hours) * 3600 + int(minutes) * 60 + float(seconds))
    return methods


def run(jobs, methods, budgets):
    notices = []

    def row(name, wait, time, budget, text=None):
        over = time is not None and budget is not None and time > budget
        if over:
            notices.append(f"::notice title=Over budget::{name} took {shown(time)}, the budget is {shown(budget)}.")
        label = "**whole run**" if name == "the whole run" else name
        return f"| {label} | {shown(wait)} | {text or shown(time)} | {'none' if budget is None else shown(budget)} | {'**over**' if over else ''} |"

    print("## Times of this run\n\n| Job | Waited | Took | Budget | |\n|---|---|---|---|---|")
    for job, wait, time in job_times(jobs):
        budget = budgets["jobs"].get(base(job["name"]))
        if budget is None:
            notices.append(f"::notice title=No budget::{job['name']} has no budget in budgets.json.")
        print(row(job["name"], wait, time, budget, None if time is not None else job.get("conclusion") or "not finished"))
    print(row("the whole run", None, run_time(jobs), budgets["run"]))

    if not methods:
        print("\nNo test results.")
    else:
        print(f"\n### The {SLOWEST} slowest test methods\n\n| Method | Results | Seconds |\n|---|---|---|")
        for (name, method), times in sorted(methods.items(), key=lambda entry: (-sum(entry[1]), entry[0]))[:SLOWEST]:
            print(f"| `{name}.{method}` | {len(times)} | {sum(times):.1f} |")
        classes = collections.defaultdict(list)
        for (name, _), times in methods.items():
            classes[name] += times
        print("\n### Test classes\n\n| Class | Results | Seconds |\n|---|---|---|")
        for name, times in sorted(classes.items(), key=lambda entry: (-sum(entry[1]), entry[0])):
            print(f"| `{name}` | {len(times)} | {sum(times):.1f} |")
    for notice in notices:
        print(notice, file=sys.stderr)


def history(runs, budgets):
    series = collections.defaultdict(list)
    for jobs in runs:
        slowest = {}
        for job, _, time in job_times(jobs):
            if time is not None:
                slowest[base(job["name"])] = max(time, slowest.get(base(job["name"]), 0))
        for name, time in slowest.items():
            series[name].append(time)
        if (time := run_time(jobs)) is not None:
            series[None].append(time)
    print("| Job, its slowest part | Runs | Median | 95 % | Least | Most | Budget |\n|---|---|---|---|---|---|---|")
    for name in sorted(filter(None, series)) + [None] * (None in series):
        times = sorted(series[name])
        budget = budgets["run"] if name is None else budgets["jobs"].get(name)
        values = (statistics.median(times), times[math.ceil(0.95 * len(times)) - 1], times[0], times[-1])
        print(f"| {name or '**whole run**'} | {len(times)} | {' | '.join(map(shown, values))} | {'none' if budget is None else shown(budget)} |")


def main(arguments=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("--budgets", default=str(BUDGETS))
    commands = parser.add_subparsers(dest="command", required=True)
    one = commands.add_parser("run")
    one.add_argument("jobs")
    one.add_argument("results", nargs="+")
    commands.add_parser("history").add_argument("jobs", nargs="+")
    args = parser.parse_args(arguments)

    budgets = json.loads(pathlib.Path(args.budgets).read_text(encoding="utf-8"))
    if args.command == "run":
        run(read_jobs(args.jobs), test_times(args.results), budgets)
    else:
        history([read_jobs(path) for path in args.jobs], budgets)
    return 0


if __name__ == "__main__":
    sys.exit(main())
