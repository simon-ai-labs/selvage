#!/usr/bin/env python3
"""Shows that the packages hold the DLLs whose rules were proven (docs/adr/ADR-16-self-verification.md).

  proven.py evidence <directory>          SHA-256 and name of each DLL of the product, as its own evidence names it
  proven.py packed <package>...           the same for these DLLs inside the packages, calculated from the archive
  proven.py compare <proven> <packed>     exit code 0 only if every packed DLL is a proven one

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


def evidence(sources, directory):
    digests, listed = {}, []
    for project in projects(sources):
        required = {rule["signature"] for rule in json.loads((pathlib.Path(sources) / project / "selvage.required.json").read_text(encoding="utf-8"))["rules"]}
        found = [json.loads(path.read_text(encoding="utf-8")) for path in sorted(pathlib.Path(directory, project, "evidence").glob("*/*/evidence.json"))]
        signatures = {one["subject"]["signature"] for one in found}
        listed += [f"{project}: no proof of {signature}" for signature in sorted(required - signatures)]
        listed += [f"{project}: {signature} is not in selvage.required.json" for signature in sorted(signatures - required)]
        listed += [f"{project}: {one['subject']['signature']} is not proven" for one in found if one["verifier"]["verified"] is not True]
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


def main(arguments=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("--sources", default=str(SOURCES))
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("evidence").add_argument("directory")
    commands.add_parser("packed").add_argument("packages", nargs="+")
    both = commands.add_parser("compare")
    both.add_argument("proven")
    both.add_argument("packed")
    args = parser.parse_args(arguments)

    if args.command == "evidence":
        listed = evidence(args.sources, args.directory)
    elif args.command == "packed":
        listed = packed(args.sources, args.packages)
    else:
        listed = compare(args.proven, args.packed)
    for problem in listed:
        print(f"Error: {problem}", file=sys.stderr)
    return 1 if listed else 0


if __name__ == "__main__":
    sys.exit(main())
