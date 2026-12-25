#!/usr/bin/env python3
"""Assembles the IL tests of ILVerify (dotnet/runtime) for the test of extractor and path check.

    python eng/conformance/ilverify.py <checkout of dotnet/runtime at COMMIT>

Writes tests/fixtures/ILVerification/ILVerification.zip. The checkout needs only the directory TESTS. ilasm 11.0.0 has to be on PATH;
it is in the NuGet package runtime.<rid>.microsoft.netcore.ilasm. The tests say in the name of a method whether it is valid; this script does not
look at them. One thing it changes: the tests refer to .NET without a version and a key, which the extractor does not take for .NET, so it writes those
of .NET 11 into the lines .assembly extern (NET). The methods stay as they are.
IlVerificationTests runs the extractor over every method, ProgramModelTests the path check of the proof library.
"""
import pathlib
import re
import subprocess
import sys
import tempfile
import zipfile

COMMIT = "9ab2f025191d4acbd4be4b390ee2054933a535a0"
TESTS = "src/coreclr/tools/ILVerification.Tests/ILTests"
TARGET = pathlib.Path(__file__).resolve().parents[2] / "tests/fixtures/ILVerification/ILVerification.zip"
# These contain what ilasm reports as an error; -ERR writes the file nevertheless, as in the build of dotnet/runtime.
WITH_ERRORS = {"ExceptionRegionTests"}

# The assemblies of .NET the tests name, with the key in a reference to each.
NET = {"System.Runtime": "B0 3F 5F 7F 11 D5 0A 3A", "System.Private.CoreLib": "7C EC 85 D7 BE A7 79 8E"}


def referring(text, name):
    """The source text with version and key in its references to .NET, which have an empty body upstream."""
    text = re.sub(r"(\.assembly\s+extern\s+)([\w.]+)(\s*\{)(\s*\})",
                  lambda m: f"{m[1]}{m[2]}{m[3]} .publickeytoken = ({NET[m[2]]}) .ver 11:0:0:0{m[4]}" if m[2] in NET else m[0], text)
    for reference, body in re.findall(r"\.assembly\s+extern\s+([\w.]+)[^{]*\{([^}]*)\}", text):
        if reference in ("mscorlib", "netstandard") or (reference.startswith("System") and ".ver 11:0:0:0" not in body):
            sys.exit(f"{name}: the reference to {reference} has no version and key of .NET 11.")
    return text


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    source = pathlib.Path(sys.argv[1])
    head = subprocess.run(["git", "-C", str(source), "rev-parse", "HEAD"], capture_output=True, text=True, check=True).stdout.strip()
    if head != COMMIT:
        sys.exit(f"The checkout is at {head}, expected {COMMIT}.")
    files = sorted((source / TESTS).glob("*.il"))
    TARGET.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as directory, zipfile.ZipFile(TARGET, "w", zipfile.ZIP_DEFLATED) as archive:
        for file in files:
            output = pathlib.Path(directory) / (file.stem + ".dll")
            changed = pathlib.Path(directory) / file.name
            changed.write_bytes(referring(file.read_bytes().decode("latin-1"), file.name).encode("latin-1"))
            flags = ["-ERR"] if file.stem in WITH_ERRORS else []
            run = subprocess.run(["ilasm", "-dll", "-quiet", "-deterministic", *flags, f"-output={output}", str(changed)], capture_output=True, text=True)
            if not output.exists() or (run.returncode != 0 and not flags):
                sys.exit(f"{file.name}: exit code {run.returncode}\n{run.stdout}{run.stderr}")
            # A fixed time, so that the same input gives the same archive.
            archive.writestr(zipfile.ZipInfo(output.name, (1980, 1, 1, 0, 0, 0)), output.read_bytes(), zipfile.ZIP_DEFLATED)
    print(f"{len(files)} files assembled into {TARGET}")


main()
