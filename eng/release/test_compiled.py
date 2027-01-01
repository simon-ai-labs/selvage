#!/usr/bin/env python3
# issue 456
"""Tests of compiled.sh and of what pack.sh does with it: python3 eng/release/test_compiled.py. A program that only writes files stands in for lake and dotnet."""
import hashlib
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
TARGET = "artifacts/compiled.sha256"
# Writes one module, and notes which of the two compilations it is.
LAKE = """
case "$PWD" in */first) me=first ;; */second) me=second ;; *) exit 9 ;; esac
touch "$SEEN/$me"
mkdir -p .lake/build/lib/lean/Selvage
echo "${CONTENT:-same}" > .lake/build/lib/lean/Selvage/Expr.olean
"""


class Stand(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        for file in ("eng/release/compiled.sh", "eng/release/pack.sh", "Directory.Build.props", "pack/Selvage.Templates/content/selvage-lib/SelvageLib.csproj",
                     "proofs/Selvage.lean", "proofs/lakefile.toml", "proofs/lean-toolchain", "proofs/lake-manifest.json", "proofs/Selvage/Expr.lean"):
            (self.root / file).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(ROOT / file, self.root / file)
        (self.root / "seen").mkdir()

    def program(self, name, text):
        path = self.root / name
        path.parent.mkdir(exist_ok=True)
        path.write_text("#!/usr/bin/env bash\n" + text)
        path.chmod(0o755)

    def call(self, *command):
        run = subprocess.run(command, cwd=self.root, capture_output=True, text=True,
                             env={"PATH": f"{self.root}/bin:/usr/local/bin:/usr/bin:/bin", "SEEN": str(self.root / "seen"), "HOME": str(self.root)})
        return run.returncode, run.stdout + run.stderr

    def seen(self):
        return sorted(path.name for path in (self.root / "seen").iterdir())


class CompiledTests(Stand):
    def compiled(self, lake=LAKE):
        self.program("bin/lake", lake)
        return self.call("bash", "eng/release/compiled.sh", TARGET)

    def test_two_equal_results_give_the_list(self):
        code, output = self.compiled()
        self.assertEqual(0, code, output)
        self.assertEqual(f"{hashlib.sha256(b'same' + bytes([10])).hexdigest()} .lake/build/lib/lean/Selvage/Expr.olean\n", (self.root / TARGET).read_text())
        self.assertEqual(["first", "second"], self.seen())

    def test_two_results_that_differ_give_no_list(self):
        code, output = self.compiled('case "$PWD" in */second) CONTENT=other ;; esac\n' + LAKE)
        self.assertNotEqual(0, code)
        self.assertIn("two compilations of the library are not the same", output)
        self.assertFalse((self.root / TARGET).exists())

    def test_failure_of_either_compilation_gives_no_list(self):
        for one in ("first", "second"):
            with self.subTest(fails=one):
                code, output = self.compiled(LAKE + f'[ "$me" != {one} ] || exit 1\n')
                self.assertNotEqual(0, code)
                self.assertIn("a compilation of the library failed", output)
                self.assertFalse((self.root / TARGET).exists())
                # They do not follow each other: the second one is there although the first one fails, and nothing is taken away under the one that still runs.
                self.assertEqual(["first", "second"], self.seen())
                for name in self.seen():
                    (self.root / "seen" / name).unlink()

    def test_compilation_without_a_module_gives_no_list(self):
        code, output = self.compiled("mkdir -p .lake/build/lib/lean\n")
        self.assertNotEqual(0, code)
        self.assertIn("nothing was compiled", output)
        self.assertFalse((self.root / TARGET).exists())

    def test_list_of_an_earlier_run_does_not_outlive_a_failure(self):
        self.compiled()
        self.compiled("exit 1\n")
        self.assertFalse((self.root / TARGET).exists())


class PackTests(Stand):
    """The packages themselves are looked into by pack.sh in every run of the workflow."""

    def pack(self, compiled, dotnet="", *arguments):
        self.program("bin/lake", "exit 1\n")
        self.program("eng/release/compiled.sh", compiled)
        self.program("bin/dotnet", 'echo "$1 $2" >> "$SEEN/dotnet"\n' + dotnet)
        code, output = self.call("bash", "eng/release/pack.sh", *arguments)
        log = self.root / "seen/dotnet"
        return code, log.read_text().splitlines() if log.exists() else [], output

    def test_nothing_is_packed_without_the_list(self):
        code, calls, _ = self.pack("exit 1\n")
        self.assertNotEqual(0, code)
        self.assertEqual(["publish src/Selvage.Cli"], calls)
        self.assertEqual([], list((self.root / "artifacts/release").iterdir()))

    def test_nothing_is_packed_if_the_build_beside_the_compilation_fails(self):
        code, calls, _ = self.pack('mkdir -p artifacts; echo list > "$1"\n', "exit 1\n")
        self.assertNotEqual(0, code)
        self.assertEqual(["publish src/Selvage.Cli"], calls)
        self.assertTrue((self.root / TARGET).exists(), "The compilation was waited for.")

    def test_packing_follows_both(self):
        # The stand-in writes no package, which is the next thing that pack.sh looks at.
        code, calls, output = self.pack('mkdir -p artifacts; echo list > "$1"\n')
        self.assertNotEqual(0, code)
        self.assertEqual(["publish src/Selvage.Cli", "pack pack/Selvage.Build"], calls)
        self.assertIn("was not produced", output)

    def test_without_lean_the_tool_is_not_built_twice_at_the_same_time(self):
        self.program("eng/release/compiled.sh", 'test ! -e "$SEEN/dotnet" && touch "$SEEN/alone"; mkdir -p artifacts; echo list > "$1"\n')
        self.program("bin/dotnet", 'echo "$1 $2" >> "$SEEN/dotnet"\n')
        self.call("bash", "eng/release/pack.sh")
        self.assertIn("alone", self.seen())

    # issue 563
    def test_package_without_the_descriptions_of_the_contracts_is_refused(self):
        (self.root / "pack/Selvage.Build/build").mkdir(parents=True)
        (self.root / "pack/Selvage.Build/build/Selvage.Build.targets").write_text("")
        version = re.search("<Version>(.*)</Version>", (self.root / "Directory.Build.props").read_text())[1]
        # dotnet pack <project> -c Release -o <directory>
        write = f"""[ "$1" != pack ] || python3 -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1], "w").writestr("contracts/Selvage.Contracts.dll", "")' "$6/$(basename "$2" | sed s/Selvage.Cli/Selvage/).{version}.nupkg"\n"""
        code, _, output = self.pack('mkdir -p artifacts; echo list > "$1"\n', write)
        self.assertNotEqual(0, code)
        for package in ("Selvage.Build", "Selvage.Sdk"):
            self.assertIn(f"the package {package} does not contain contracts/Selvage.Contracts.xml", output)
            self.assertNotIn(f"the package {package} does not contain contracts/Selvage.Contracts.dll", output)

    def test_tag_that_does_not_name_the_version_is_refused(self):
        code, calls, output = self.pack("exit 0\n", "", "v0.0.1")
        self.assertEqual((1, []), (code, calls))
        self.assertIn("tag v0.0.1 does not match version", output)


if __name__ == "__main__":
    unittest.main()
