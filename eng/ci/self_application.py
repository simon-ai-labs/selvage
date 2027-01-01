#!/usr/bin/env python3
"""Lets Selvage of this checkout prove its own rules (docs/adr/ADR-16-self-verification.md).

  self_application.py <directory>     with Selvage.Build.<version of Directory.Build.props>.nupkg, for example from
                                      dotnet pack pack/Selvage.Build -c Release -o artifacts/packages

The published version decides about the rules of Selvage, in every Release build of this repository. This run comes on top of it and replaces nothing: a defect of
this checkout could approve itself here. What it shows is that the state of today still proves everything it demands of itself, and that it refuses an error.

It works in a copy of the checkout, artifacts/self-application/checkout. There the reference to Selvage.Build names the package of the checkout, packages.lock.json
names its digest, and every other package stays pinned. Every rule is proven anew. Then an error is put into one method, and its rule has to be refuted with an input.
Needs the .NET SDK of eng/toolchain.lock.json and Lean. Exit code 0 only if everything holds.
"""
import argparse
import base64
import collections
import contextlib
import hashlib
import io
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import xml.sax.saxutils

import proven

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]
TOOL = "src/Selvage.Cli"
REFERENCE = re.compile(r'(<PackageVersion Include="Selvage\.Build" Version=")([^"]*)(")')

Control = collections.namedtuple("Control", "project file rule code broken")
# A refuted rule would be reported as proven.
CONTROL = Control("src/Selvage.Reporting", "src/Selvage.Reporting/Reports.cs", "StatusLabel", 'ResultStatus.Refuted => "Refuted"', 'ResultStatus.Refuted => "Proven"')


class Refused(Exception):
    """What ends the run: one line per problem."""


def copy(repository, checkout):
    """The files of the checkout as they are now: also changed and new ones, but none that git ignores."""
    listed = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"], cwd=repository, capture_output=True, check=True).stdout.decode("utf-8")
    shutil.rmtree(checkout.parent, ignore_errors=True)
    for name in sorted(set(listed.split("\0")) - {""}):
        # A file that is deleted but not committed is still listed.
        if (repository / name).is_file():
            (checkout / name).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(repository / name, checkout / name)


def refer(checkout, package, version):
    """Makes the package the verifier of the copy, by its digest."""
    packages = checkout / "Directory.Packages.props"
    text = packages.read_text(encoding="utf-8")
    named = REFERENCE.findall(text)
    if len(named) != 1:
        raise Refused(f"Directory.Packages.props names Selvage.Build {len(named)} times, expected once")
    if named[0][1] == version:
        raise Refused(f"the checkout has the version {version} of the published verifier, so a proof does not show which of them it comes from")
    packages.write_text(REFERENCE.sub(rf"\g<1>{version}\g<3>", text), encoding="utf-8")

    digest = base64.b64encode(hashlib.sha512(package.read_bytes()).digest()).decode("ascii")
    for path in sorted(checkout.glob("src/*/packages.lock.json")):
        lock = json.loads(path.read_text(encoding="utf-8"))
        for dependencies in lock["dependencies"].values():
            if "Selvage.Build" in dependencies:
                dependencies["Selvage.Build"].update(requested=f"[{version}, )", resolved=version, contentHash=digest)
        path.write_text(json.dumps(lock, indent=2) + "\n", encoding="utf-8")

    # The version stays the same between two changes, and NuGet does not look again at a package it already holds: so a folder of its own, which every run begins anew.
    quoted = xml.sax.saxutils.quoteattr
    (checkout / "nuget.config").write_text(f"""<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value={quoted(str(checkout.parent.resolve() / "packages"))} />
  </config>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="checkout" value={quoted(str(package.parent.resolve()))} />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
    <packageSource key="checkout">
      <package pattern="Selvage.Build" />
    </packageSource>
  </packageSourceMapping>
</configuration>
""", encoding="utf-8")


def build(checkout, project):
    """A Release build as in the job self-verification, with every proof run anew."""
    # A workflow may have turned the proof off for another build.
    environment = {**os.environ, "SelvageSelfVerification": "true"}
    return subprocess.run(["dotnet", "build", project, "-c", "Release", "-nologo", "-p:RestoreLockedMode=true", "-p:SelvageReuseProofs=false"], cwd=checkout, env=environment, check=False).returncode


def evidence(checkout, version):
    """The number of proven rules, if each one that is approved has a proof by this version."""
    output = checkout / "artifacts/self-verification"
    with contextlib.redirect_stdout(io.StringIO()):
        listed = proven.evidence(checkout / "src", output)
    found = [json.loads(path.read_text(encoding="utf-8")) for path in sorted(output.glob("*/evidence/*/*/evidence.json"))]
    listed += [f"{one['subject']['signature']} is checked by Selvage {one['tool']['selvageVersion']}, not by {version}" for one in found if one["tool"]["selvageVersion"] != version]
    if listed or not found:
        raise Refused("\n".join(listed or ["no rule has a proof"]))
    return len(found)


def refuted(checkout, control, run):
    """The input for which the rule of the control is refuted after its error was put in."""
    source = checkout / control.file
    source.write_text(source.read_text(encoding="utf-8").replace(control.code, control.broken), encoding="utf-8")
    # Otherwise the result of the build before would stand for one that verified nothing.
    output = checkout / "artifacts/self-verification" / pathlib.Path(control.project).name / "evidence"
    shutil.rmtree(output)
    if run(checkout, control.project) == 0:
        raise Refused(f"{control.project} builds although {control.rule} has an error")
    rows = [row for path in output.glob("*/result.json") for row in json.loads(path.read_text(encoding="utf-8"))["results"]]
    other = [row["title"] for row in rows if row["title"] != control.rule and row["status"] != "Proven"]
    inputs = [(row.get("counterexample") or {}).get("args") for row in rows if row["title"] == control.rule and row["status"] == "Refuted"]
    if other or len(inputs) != 1 or not inputs[0]:
        raise Refused(f"{control.rule} has to be refuted with an input, and no other rule: {[(row['title'], row['status']) for row in rows]}")
    return ", ".join(inputs[0])


def main(arguments=None, repository=REPOSITORY, run=build):
    parser = argparse.ArgumentParser()
    parser.add_argument("packages", help="the directory with the package Selvage.Build of this checkout")
    args = parser.parse_args(arguments)
    checkout = repository / "artifacts/self-application/checkout"
    try:
        version = re.search(r"<Version>(.*)</Version>", (repository / "Directory.Build.props").read_text(encoding="utf-8"))[1]
        package = pathlib.Path(args.packages, f"Selvage.Build.{version}.nupkg")
        if not package.is_file():
            raise Refused(f"{package} is missing")
        fits = (repository / CONTROL.file).read_text(encoding="utf-8").count(CONTROL.code)
        if fits != 1:
            raise Refused(f"{CONTROL.file} holds '{CONTROL.code}' {fits} times, expected once")
        copy(repository, checkout)
        refer(checkout, package, version)
        code = run(checkout, TOOL)
        if code != 0:
            raise Refused(f"the build of {TOOL} ended with exit code {code}")
        rules = evidence(checkout, version)
        shown = refuted(checkout, CONTROL, run)
    except Refused as problem:
        for line in str(problem).split("\n"):
            print(f"Error: {line}", file=sys.stderr)
        return 1
    print(f"Selvage {version} of this checkout proves its {rules} rules, and {CONTROL.rule} with an error put in is refuted for the input {shown}.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
