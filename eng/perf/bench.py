#!/usr/bin/env python3
"""Builds generated projects in the scenarios of rustc-perf and counts what the build did.

Run by hand from the repository root, never by a gate: times of two machines say nothing about each other. The counters do, because they do not depend on the
machine: how many processes ran in which phase, how many rules were searched for counterexamples, and how many proofs were kept.

    bash eng/release/pack.sh
    python3 eng/perf/bench.py [--subject examples-40 --subject branches-7] [--scenario full ...] [--runs 3]
    python3 eng/perf/bench.py --compare artifacts/perf/<old commit>.json [artifacts/perf/<new commit>.json]

Subjects:
  examples-<n>  the ten methods of samples/Examples n/10 times, each copy in a namespace of its own, and one rule about a method that calls another one
  branches-7    one method with seven independent ifs

Scenarios, each a 'dotnet build -c Release':
  full               no obj, no kept proofs, every proof is asked for; the proof library is compiled already
  incr-full          the same, and the proofs are kept for the next build
  incr-unchanged     nothing changed, but the record of the last verification is gone, so the verifier runs
  incr-comment, incr-body, incr-callee, incr-contract, incr-new-method   one change to the sources
  default-unchanged  nothing changed at all

The result is artifacts/perf/<commit>.json and the same as a table (.md). The smallest time of the runs counts, and the counters of all runs have to be the same.
"""
import argparse
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import time

ROOT = pathlib.Path(__file__).resolve().parents[2]
SCHEMA = "selvage.perf/1"
SCENARIOS = ["full", "incr-full", "incr-unchanged", "incr-comment", "incr-body", "incr-callee", "incr-contract", "incr-new-method", "default-unchanged"]
SUBJECTS = ["examples-40", "branches-7"]
PROFILE = pathlib.Path("obj/selvage/net11-release")

CALLED = """using Selvage;

namespace Callers;

public static class Calls
{
    private static long Fee(long value) => value > 100L ? 5L : 7L;

    [Verify]
    public static long Called(long value)
    {
        Spec.Requires(value >= 0L && value <= 1000L);
        Spec.Ensures((long r) => r >= value);
        return checked(value + Fee(value));
    }
}
"""

# The file, the text and what replaces it, for each subject. A new method goes into the first class of the metadata, so that everything after it moves.
CHANGES = {
    "examples": {
        "incr-comment": ("Copy001.Fees.cs", "using Selvage;\n", "// A remark.\nusing Selvage;\n"),
        "incr-body": ("Copy001.Fees.cs", "return checked(amount + Flat);", "return checked(Flat + amount);"),
        "incr-callee": ("Calls.cs", "100L ? 5L : 7L", "100L ? 6L : 7L"),
        "incr-contract": ("Calls.cs", "r >= value)", "r >= value && r <= 1007L)"),
        "incr-new-method": (None, "{\n", "{\n    public static long Added() => 1L;\n\n"),
    },
    "branches": {
        "incr-comment": ("Branches.cs", "using Selvage;\n", "// A remark.\nusing Selvage;\n"),
        "incr-body": ("Branches.cs", "sum += 1;", "sum = 1 + sum;"),
        "incr-contract": ("Branches.cs", "r <= 127)", "r <= 128)"),
        "incr-new-method": ("Branches.cs", "{\n", "{\n    public static int Added() => 1;\n\n"),
    },
}


def branches(count):
    """A method with that many independent ifs: every combination is a path. There can be more of them than parameters of a rule, so the numbers are fields."""
    fields = "".join(f"    public int P{i};\n" for i in range(count))
    body = "".join(f"        if (at.P{i} > {i})\n        {{\n            sum += {1 << i};\n        }}\n\n" for i in range(count))
    return f"""using Selvage;

namespace Branches;

public static class Many
{{
    [Verify]
    public static int Sum(Numbers at)
    {{
        Spec.Requires(at is not null);
        Spec.Ensures((int r) => r >= 0 && r <= {(1 << count) - 1});
        var sum = 0;
{body}        return sum;
    }}
}}

public sealed class Numbers
{{
{fields}}}
"""


def sources(subject):
    """The files of a subject by name."""
    kind, _, size = subject.partition("-")
    if not size.isdigit() or kind not in CHANGES:
        raise SystemExit(f"bench.py: unknown subject {subject}")
    if kind == "branches":
        return {"Branches.cs": branches(int(size))}
    if int(size) < 10 or int(size) % 10:
        raise SystemExit("bench.py: examples-<n> needs a multiple of 10")
    files = {"Calls.cs": CALLED}
    for copy in range(1, int(size) // 10 + 1):
        for file in sorted((ROOT / "samples/Examples").glob("*.cs")):
            files[f"Copy{copy:03}.{file.name}"] = file.read_text(encoding="utf-8").replace("namespace Examples;", f"namespace Examples{copy:03};")
    return files


def project(version):
    return f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <SelvageSkill>false</SelvageSkill>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Selvage.Build" Version="{version}" PrivateAssets="all" />
  </ItemGroup>
</Project>
"""


def change(directory, subject, scenario):
    file, old, new = CHANGES[subject.partition("-")[0]][scenario]
    # The compiler writes the types in the order of the files it is given, and those are in the order of their names.
    path = directory / file if file else sorted(directory.glob("*.cs"))[0]
    text = path.read_text(encoding="utf-8")
    if old not in text:
        raise SystemExit(f"bench.py: {path.name} no longer contains {old!r}")
    path.write_text(text.replace(old, new, 1), encoding="utf-8")
    return path.name


def counters(directory):
    """What the last build did. Without timings.json the verifier did not start."""
    file = directory / PROFILE / "timings.json"
    if not file.exists():
        return {"verifier": 0}
    timings = json.loads(file.read_text(encoding="utf-8"))
    result = {"verifier": 1}
    for rule in timings["rules"]:
        result["proofs " + rule["proof"]] = result.get("proofs " + rule["proof"], 0) + 1
        if rule.get("why"):
            result["why " + rule["why"]] = result.get("why " + rule["why"], 0) + 1
    # These phases of the run contain what the rules started.
    outside = [p for p in timings["phases"] if p["name"] not in ("rules", "second-kernel", "search")]
    for phase in [p for rule in timings["rules"] for p in rule["phases"]] + outside:
        if phase["processes"]:
            name = "processes " + phase["name"]
            result[name] = result.get(name, 0) + phase["processes"]
    # Rules share the processes of both searches, and how many there are depends on the cores and on which rule is done first (ADR-15, ADR-53).
    for counter, phases in {"rules searched": ("probe", "probe-optimised"), "rules searched for hints": ("hints",)}.items():
        for name in phases:
            result.pop("processes " + name, None)
        searched = sum(any(phase["name"] == phases[0] for phase in rule["phases"]) for rule in timings["rules"])
        if searched:
            result[counter] = searched
    result["bytes of proof files"] = sum(f.stat().st_size for f in (directory / PROFILE).glob("*/hull.lean"))
    return dict(sorted(result.items()))


def build(directory, environment, *options):
    (directory / PROFILE / "timings.json").unlink(missing_ok=True)
    start = time.monotonic()
    run = subprocess.run(["dotnet", "build", "-c", "Release", "-nologo", "-v:m", *options], cwd=directory, env=environment, capture_output=True, text=True)
    seconds = time.monotonic() - start
    if run.returncode != 0:
        sys.stderr.write(run.stdout + run.stderr)
        raise SystemExit(f"bench.py: the build of {directory} failed")
    return seconds, counters(directory)


def prepare(directory, subject, scenario, version, environment):
    """Brings the project into the state before the build that is measured, and returns the options of that build."""
    if directory.exists():
        shutil.rmtree(directory)
    directory.mkdir(parents=True)
    (directory / "Bench.csproj").write_text(project(version), encoding="utf-8")
    (directory / "Directory.Build.props").write_text("<Project />\n", encoding="utf-8")
    (directory / "Directory.Build.targets").write_text("<Project />\n", encoding="utf-8")
    (directory / "Directory.Packages.props").write_text("<Project />\n", encoding="utf-8")
    (directory / ".editorconfig").write_text("root = true\n", encoding="utf-8")
    for name, text in sources(subject).items():
        (directory / name).write_text(text, encoding="utf-8")
    if scenario in ("full", "incr-full"):
        restore = subprocess.run(["dotnet", "restore"], cwd=directory, env=environment, capture_output=True, text=True)
        if restore.returncode != 0:
            raise SystemExit("bench.py: " + restore.stdout)
        return ["-p:SelvageReuseProofs=false"] if scenario == "full" else []
    build(directory, environment)
    if scenario == "incr-unchanged":
        (directory / PROFILE / "verified.inputs").unlink()
    elif scenario != "default-unchanged":
        change(directory, subject, scenario)
    return []


def measure(subjects, scenarios, runs, packages):
    version = re.search(r"<Version>(.*)</Version>", (ROOT / "Directory.Build.props").read_text(encoding="utf-8")).group(1)
    if not (packages / f"Selvage.Build.{version}.nupkg").exists():
        raise SystemExit(f"bench.py: {packages} has no Selvage.Build.{version}.nupkg. Make it with: bash eng/release/pack.sh")
    place = ROOT / "artifacts/perf"
    # A cache of its own, because NuGet does not look again at a version that it already has.
    cache = place / "nuget"
    shutil.rmtree(cache / "selvage.build", ignore_errors=True)
    place.mkdir(parents=True, exist_ok=True)
    (place / "nuget.config").write_text(f'<configuration><packageSources><add key="perf" value="{packages}" /></packageSources></configuration>\n', encoding="utf-8")
    environment = {**os.environ, "NUGET_PACKAGES": str(cache), "MSBUILDDISABLENODEREUSE": "1"}
    # The library of the machine is compiled before anything is measured.
    warm = place / "work" / "warm"
    prepare(warm, "branches-1", "full", version, environment)
    build(warm, environment, "-p:SelvageReuseProofs=false")
    timings = json.loads((warm / PROFILE / "timings.json").read_text(encoding="utf-8"))
    results = []
    for subject in subjects:
        for scenario in scenarios:
            if scenario.startswith("incr-") and scenario not in ("incr-full", "incr-unchanged") and scenario not in CHANGES[subject.partition("-")[0]]:
                continue
            times, seen = [], None
            for _ in range(runs):
                directory = place / "work" / subject
                options = prepare(directory, subject, scenario, version, environment)
                seconds, counted = build(directory, environment, *options)
                if seen not in (None, counted):
                    raise SystemExit(f"bench.py: two runs of {subject} {scenario} did not do the same: {seen} and {counted}")
                seen = counted
                times.append(round(seconds, 1))
            print(f"{subject} {scenario}: {min(times)} s {seen}", flush=True)
            results.append({"subject": subject, "scenario": scenario, "seconds": min(times), "runs": times, "counters": seen})
    lock = json.loads((ROOT / "eng/toolchain.lock.json").read_text(encoding="utf-8"))
    return {
        "schema": SCHEMA,
        "commit": git("rev-parse", "--short", "HEAD") + ("-changed" if git("status", "--porcelain") else ""),
        "machine": {"cores": os.cpu_count(), "system": sys.platform, "workers": timings["workers"]},
        "versions": {"selvage": timings["selvageVersion"], "lean": lock["leanToolchain"], "sdk": subprocess.run(["dotnet", "--version"], cwd=warm, capture_output=True, text=True, check=True).stdout.strip()},
        "results": results,
    }


def git(*arguments):
    return subprocess.run(["git", *arguments], cwd=ROOT, capture_output=True, text=True, check=True).stdout.strip()


def table(document):
    machine, versions = document["machine"], document["versions"]
    lines = [
        f"Commit {document['commit']}, {machine['cores']} cores, {machine['workers']} Lean processes at a time, {machine['system']}; Selvage {versions['selvage']}, {versions['lean']}, .NET SDK {versions['sdk']}. "
        "The smallest time of the runs.", "", "| Subject | Scenario | Time | Counters |", "|---|---|---:|---|"]
    lines += [f"| {r['subject']} | {r['scenario']} | {r['seconds']} s | {', '.join(f'{name} {value}' for name, value in r['counters'].items())} |" for r in document["results"]]
    return "\n".join(lines) + "\n"


def compare(old, new):
    """Both results next to each other. Returns the lines and whether a counter differs; a time alone is never a difference."""
    for document in (old, new):
        if document.get("schema") != SCHEMA:
            raise SystemExit(f"bench.py: not a result of this script ({SCHEMA})")
    before = {(r["subject"], r["scenario"]): r for r in old["results"]}
    after = {(r["subject"], r["scenario"]): r for r in new["results"]}
    lines, differs = [f"{old['commit']} -> {new['commit']}"], False
    for key in [*after, *(k for k in before if k not in after)]:
        name = " ".join(key)
        if key not in before or key not in after:
            lines.append(f"{name}: only in {(new if key in after else old)['commit']}")
            continue
        lines.append(f"{name}: {before[key]['seconds']} s -> {after[key]['seconds']} s")
        ours, theirs = before[key]["counters"], after[key]["counters"]
        for counter in sorted({*ours, *theirs}):
            if ours.get(counter, 0) != theirs.get(counter, 0):
                differs = True
                lines.append(f"  * {counter}: {ours.get(counter, 0)} -> {theirs.get(counter, 0)}")
    lines.append("counters differ" if differs else "all counters are the same")
    return lines, differs


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--subject", action="append", help=f"examples-<n> or branches-<n>; without it {' and '.join(SUBJECTS)}")
    parser.add_argument("--scenario", action="append", choices=SCENARIOS)
    parser.add_argument("--runs", type=int, default=3)
    parser.add_argument("--packages", type=pathlib.Path, default=ROOT / "artifacts/release")
    parser.add_argument("--compare", nargs="+", type=pathlib.Path, metavar="FILE", help="an old result, and a new one instead of a measurement")
    arguments = parser.parse_args()
    if arguments.compare and len(arguments.compare) > 2:
        parser.error("--compare takes one or two files")
    if arguments.compare and len(arguments.compare) == 2:
        document = json.loads(arguments.compare[1].read_text(encoding="utf-8"))
    else:
        document = measure(arguments.subject or SUBJECTS, arguments.scenario or SCENARIOS, arguments.runs, arguments.packages.resolve())
        file = ROOT / "artifacts/perf" / f"{document['commit']}.json"
        file.write_text(json.dumps(document, indent=2) + "\n", encoding="utf-8")
        file.with_suffix(".md").write_text(table(document), encoding="utf-8")
        print(table(document))
    if arguments.compare:
        print("\n".join(compare(json.loads(arguments.compare[0].read_text(encoding="utf-8")), document)[0]))


if __name__ == "__main__":
    main()
