#!/usr/bin/env python3
"""Assembles the IL tests of ILVerify (dotnet/runtime) for the test of extractor and path check.

    python eng/conformance/ilverify.py <checkout of dotnet/runtime at COMMIT> <ilasm 11.0.0>

Writes tests/fixtures/ILVerification/ILVerification.zip. The checkout needs only the directory TESTS. ilasm is in the NuGet package
runtime.<rid>.microsoft.netcore.ilasm. The tests say in the name of a method whether it is valid; this script does not
look at them. IlVerificationTests runs the extractor over every method, ProgramModelTests the path check of the proof library.
"""
import pathlib
import subprocess
import sys
import tempfile
import zipfile

COMMIT = "9ab2f025191d4acbd4be4b390ee2054933a535a0"
TESTS = "src/coreclr/tools/ILVerification.Tests/ILTests"
TARGET = pathlib.Path(__file__).resolve().parents[2] / "tests/fixtures/ILVerification/ILVerification.zip"
# These contain what ilasm reports as an error; -ERR writes the file nevertheless, as in the build of dotnet/runtime.
WITH_ERRORS = {"ExceptionRegionTests"}


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    source, ilasm = pathlib.Path(sys.argv[1]), str(pathlib.Path(sys.argv[2]).resolve())
    head = subprocess.run(["git", "-C", str(source), "rev-parse", "HEAD"], capture_output=True, text=True, check=True).stdout.strip()
    if head != COMMIT:
        sys.exit(f"The checkout is at {head}, expected {COMMIT}.")
    files = sorted((source / TESTS).glob("*.il"))
    TARGET.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as directory, zipfile.ZipFile(TARGET, "w", zipfile.ZIP_DEFLATED) as archive:
        for file in files:
            output = pathlib.Path(directory) / (file.stem + ".dll")
            flags = ["-ERR"] if file.stem in WITH_ERRORS else []
            run = subprocess.run([ilasm, "-dll", "-quiet", "-deterministic", *flags, f"-output={output}", str(file)], capture_output=True, text=True)
            if not output.exists() or (run.returncode != 0 and not flags):
                sys.exit(f"{file.name}: exit code {run.returncode}\n{run.stdout}{run.stderr}")
            # A fixed time, so that the same input gives the same archive.
            archive.writestr(zipfile.ZipInfo(output.name, (1980, 1, 1, 0, 0, 0)), output.read_bytes(), zipfile.ZIP_DEFLATED)
    print(f"{len(files)} files assembled into {TARGET}")


main()
