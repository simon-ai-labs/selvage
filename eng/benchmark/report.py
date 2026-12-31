#!/usr/bin/env python3
"""What the benchmark records and what it refuses: samples, percentiles, counters, and whether a run may be published at all.

Nothing here starts a process. The tests are in test_report.py.
"""
import json
import math

SCHEMA = "selvage.benchmark/1"
UNAVAILABLE = None  # A phase that a tool does not report is written as null and never as zero.
REQUIRED_ENVIRONMENT = ("revision", "selvage", "sdk", "lean", "os", "cpu", "cores", "memoryBytes")
MODES = ("plain", "standalone", "live")


class Invalid(Exception):
    """The run is not what it claims to be. No report is written."""


def percentile(values, share):
    """Nearest rank: the smallest sample that at least this share of all samples does not exceed. No value is invented between two samples."""
    if not values:
        raise Invalid("a percentile of no samples")
    ordered = sorted(values)
    return ordered[max(0, math.ceil(share * len(ordered)) - 1)]


def spans(phases, end):
    """Durations from the times at which each phase began. They follow one another, so their sum is the time from the first to the end."""
    times = [at for _, at in phases] + [end]
    if any(b < a for a, b in zip(times, times[1:])):
        raise Invalid(f"phases that run backwards: {phases}, end {end}")
    return {name: times[i + 1] - times[i] for i, (name, _) in enumerate(phases)}


def busy(intervals):
    """The time in which at least one of several overlapping intervals ran. Their sum would count parallel work more than once."""
    total, until = 0, None
    for start, end in sorted(intervals):
        if end < start:
            raise Invalid(f"an interval that ends before it starts: {start}, {end}")
        if until is None or start > until:
            total, until = total + end - start, end
        elif end > until:
            total, until = total + end - until, end
    return total


def difference(before, after):
    """What the counters of the service grew by. One that shrank belongs to another process, and then the numbers mean nothing."""
    if before["process"] != after["process"]:
        raise Invalid("the service was started anew during a sample")
    counters = [k for k in after if k not in ("process", "clients", "waiting", "running", "projects", "memoryBytes")]
    if any(after[k] < before[k] for k in counters):
        raise Invalid("a counter of the service went back")
    return {k: after[k] - before[k] for k in counters}


def check_verdict(rules, expected, refuted):
    """Every method has a verdict, and exactly the broken ones are refuted, each with an input."""
    names = [r["method"] for r in rules]
    if len(names) != expected or len(set(names)) != expected:
        raise Invalid(f"{len(set(names))} rules instead of {expected}")
    wrong = {r["method"]: r["status"] for r in rules if (r["status"] != "Refuted" if any(r["method"].endswith(m) for m in refuted) else r["status"] != "Proven")}
    if wrong:
        raise Invalid(f"unexpected verdicts: {wrong}")
    if sum(r["status"] == "Refuted" for r in rules) != len(refuted):
        raise Invalid("a broken method was not refuted")
    if any(r["status"] == "Refuted" and not any("Input (" in m for m in r["messages"]) for r in rules):
        raise Invalid("a refutation without an input")


def check_reuse(fresh, kept, expected_fresh, expected_kept):
    if (fresh, kept) != (expected_fresh, expected_kept):
        raise Invalid(f"{fresh} fresh and {kept} kept proofs instead of {expected_fresh} and {expected_kept}")


def scenario(name, mode, methods, samples, note=None):
    """One line of the report. A sample is a dictionary with at least the wall time in milliseconds under 'ms'."""
    if mode not in MODES:
        raise Invalid(f"unknown mode {mode}")
    if not samples or any(not isinstance(s.get("ms"), (int, float)) or s["ms"] < 0 for s in samples):
        raise Invalid(f"{name}/{mode}/{methods}: a sample without a time")
    times = [s["ms"] for s in samples]
    entry = {"scenario": name, "mode": mode, "methods": methods, "count": len(times), "medianMs": percentile(times, 0.5), "p95Ms": percentile(times, 0.95), "samples": samples}
    return entry | ({"note": note} if note else {})


def check_versions(environment, expected):
    """The tool that ran has to be the one of this checkout, with the pinned Lean and SDK."""
    for key, value in expected.items():
        if environment.get(key) != value:
            raise Invalid(f"{key} is {environment.get(key)!r} instead of {value!r}")


def report(environment, scenarios):
    missing = [k for k in REQUIRED_ENVIRONMENT if not environment.get(k)]
    if missing:
        raise Invalid(f"the environment does not say: {', '.join(missing)}")
    if not scenarios:
        raise Invalid("no scenario was measured")
    keys = [(s["scenario"], s["mode"], s["methods"]) for s in scenarios]
    if len(set(keys)) != len(keys):
        raise Invalid("a scenario was measured twice")
    return {"schema": SCHEMA, "percentile": "nearest rank", "environment": environment, "scenarios": scenarios}


def read(text):
    """A report that somebody else wrote, or an error that names what is wrong with it."""
    try:
        document = json.loads(text)
        if document["schema"] != SCHEMA:
            raise Invalid(f"unknown schema {document['schema']!r}")
        for s in document["scenarios"]:
            again = scenario(s["scenario"], s["mode"], s["methods"], s["samples"], s.get("note"))
            if again != s:
                raise Invalid(f"{s['scenario']}: the summary does not follow from the samples")
        return report(document["environment"], document["scenarios"])
    except (ValueError, KeyError, TypeError, AttributeError) as e:
        raise Invalid(f"not a report: {e!r}") from e


def table(document):
    """The table of the documentation."""
    rows = ["| Scenario | Mode | Methods | Samples | Median | p95 |", "|---|---|---:|---:|---:|---:|"]
    for s in document["scenarios"]:
        rows.append(f"| {s['scenario']} | {s['mode']} | {s['methods']} | {s['count']} | {s['medianMs']:.0f} ms | {s['p95Ms']:.0f} ms |")
    return "\n".join(rows) + "\n"
