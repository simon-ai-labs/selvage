#!/usr/bin/env python3
"""Shows that the packages hold the DLLs whose rules were proven (docs/adr/ADR-16-self-verification.md).

  proven.py evidence <directory>          SHA-256 and name of each DLL of the product, as its own evidence names it
  proven.py packed <package>...           the same for these DLLs inside the packages, calculated from the archive
  proven.py compare <proven> <packed>     exit code 0 only if every packed DLL is a proven one
  proven.py share <directory> <methods>   table of the share of the methods whose rule is proven; eng/ci/methods.cs lists the methods from the DLLs

The rules of Selvage itself are proven once per run, in the job self-verification, and the packages are built in another job. The digest of a proven DLL is taken from
the evidence and never calculated from the file: what counts is what the proof was about. Every rule in selvage.required.json needs its evidence.
"""
import argparse
import hashlib
import json
import pathlib
import re
import sys
import zipfile

SOURCES = pathlib.Path(__file__).resolve().parents[2] / "src"


def projects(sources):
    """Name of the assembly per project that proves its own rules."""
    found = {}
    for path in sorted(pathlib.Path(sources).glob("*/*.csproj")):
        text = path.read_text(encoding="utf-8")
        if "SelfVerification.props" in text:
            named = re.search(r"<AssemblyName>(.*)</AssemblyName>", text)
            found[path.stem] = named[1] if named else path.stem
    return found


def proofs(directory, project):
    return [json.loads(path.read_text(encoding="utf-8")) for path in sorted(pathlib.Path(directory, project, "evidence").glob("*/*/evidence.json"))]


def is_proven(one):
    """Only by a run of Lean in this build. A repeated build that takes over an unchanged proof names no verifier."""
    return one.get("verifier", {}).get("verified") is True


def evidence(sources, directory):
    digests, listed = {}, []
    for project in projects(sources):
        required = {rule["signature"] for rule in json.loads((pathlib.Path(sources) / project / "selvage.required.json").read_text(encoding="utf-8"))["rules"]}
        found = proofs(directory, project)
        signatures = {one["subject"]["signature"] for one in found}
        listed += [f"{project}: no proof of {signature}" for signature in sorted(required - signatures)]
        listed += [f"{project}: {signature} is not in selvage.required.json" for signature in sorted(signatures - required)]
        listed += [f"{project}: {one['subject']['signature']} is not proven" for one in found if not is_proven(one)]
        subjects = {(one["subject"]["assemblyName"], one["subject"]["assemblySha256"]) for one in found}
        if len(subjects) > 1:
            listed.append(f"{project}: its proofs are about {len(subjects)} DLLs")
        digests.update((f"{name}.dll", digest) for name, digest in subjects)
    if not listed:
        for name in sorted(digests, key=str.lower):
            print(f"{digests[name]}  {name}")
    return listed


def packed(sources, packages):
    names = {f"{assembly}.dll" for assembly in projects(sources).values()}
    for package in packages:
        with zipfile.ZipFile(package) as archive:
            for file in archive.namelist():
                if file.rsplit("/", 1)[-1] in names:
                    print(f"{hashlib.sha256(archive.read(file)).hexdigest()}  {pathlib.Path(package).name}/{file}")
    return []


def lines(path):
    """The name behind each digest: a list, because two files can have the same digest."""
    return [tuple(line.split("  ", 1)) for line in pathlib.Path(path).read_text(encoding="utf-8").splitlines()]


def compare(proven_file, packed_file):
    proven = {name: digest for digest, name in lines(proven_file)}
    found = lines(packed_file)
    if not proven or not found:
        return [f"no {'packed' if proven else 'proven'} DLL is named"]
    packages = {}
    for digest, path in found:
        packages.setdefault(path.split("/", 1)[0], {})[path.rsplit("/", 1)[-1]] = (path, digest)
    listed = []
    for package, files in sorted(packages.items()):
        listed += [f"{package}: {name} is missing" for name in sorted(proven.keys() - files.keys())]
        listed += [f"{path} is not the DLL that was proven" for name, (path, digest) in sorted(files.items()) if digest != proven.get(name)]
    if not listed:
        print(f"{len(found)} DLLs in {len(packages)} packages are the ones that were proven.")
    return listed


def share(sources, directory, methods_file):
    """A method counts as proven only by its token in the very DLL that the proof is about. The share is only shown here; the unit test SeventyPercentOfTheMethodsWithoutRoslynCarryARule holds the goal."""
    methods, names = {}, {}
    for line in pathlib.Path(methods_file).read_text(encoding="utf-8").splitlines():
        digest, token, name = line.split("  ", 2)
        methods.setdefault(digest, set()).add(token)
        names[digest] = name
    rows, listed = {}, []
    for project in projects(sources):
        subjects = [one["subject"] for one in proofs(directory, project) if is_proven(one)]
        read = {one["assemblySha256"] for one in subjects}
        if not subjects:
            listed.append(f"{project}: nothing is proven")
        elif not read <= methods.keys():
            listed.append(f"{project}: the DLL that its proofs are about was not read")
        else:
            listed += [f"{project}: {one['signature']} is proven and was not counted" for one in subjects if one["methodToken"] not in methods[one["assemblySha256"]]]
            rows.update((names[digest], (len({one["methodToken"] for one in subjects if one["assemblySha256"] == digest}), len(methods[digest]))) for digest in read)
    if not listed:
        proven, every = (sum(row[at] for row in rows.values()) for at in (0, 1))
        print("### Methods of Selvage whose rule is proven\n\n| DLL | Proven | Methods | Share |\n|---|---:|---:|---:|")
        for name in sorted(rows, key=str.lower):
            print(f"| {name} | {rows[name][0]} | {rows[name][1]} | {100 * rows[name][0] / rows[name][1]:.1f} % |")
        print(f"| **Selvage** | **{proven}** | **{every}** | **{100 * proven / every:.1f} %** |")
    return listed


def main(arguments=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("--sources", default=str(SOURCES))
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("evidence").add_argument("directory")
    commands.add_parser("packed").add_argument("packages", nargs="+")
    both = commands.add_parser("compare")
    both.add_argument("proven")
    both.add_argument("packed")
    of = commands.add_parser("share")
    of.add_argument("directory")
    of.add_argument("methods")
    args = parser.parse_args(arguments)

    if args.command == "evidence":
        listed = evidence(args.sources, args.directory)
    elif args.command == "packed":
        listed = packed(args.sources, args.packages)
    elif args.command == "share":
        listed = share(args.sources, args.directory, args.methods)
    else:
        listed = compare(args.proven, args.packed)
    for problem in listed:
        print(f"Error: {problem}", file=sys.stderr)
    return 1 if listed else 0


if __name__ == "__main__":
    sys.exit(main())
