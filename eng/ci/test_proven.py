#!/usr/bin/env python3
"""Tests of proven.py and methods.cs: which DLLs count as proven, that a package with another one is refused, and which share of the methods is proven."""
import contextlib
import hashlib
import io
import json
import pathlib
import subprocess
import tempfile
import textwrap
import unittest
import zipfile

import proven

FIRST, SECOND, OTHER = "1" * 64, "2" * 64, "3" * 64


# issue 444
class ProvenTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        # The project of the command-line tool has another name than its assembly.
        for project, assembly, digest, rules in (("A.Front", "A.Front", FIRST, ["M()", "N()"]), ("A.Cli", "a", SECOND, ["Main()"])):
            source = self.root / "src" / project
            source.mkdir(parents=True)
            (source / f"{project}.csproj").write_text(f'<Project><Import Project="../../eng/build/SelfVerification.props" /><AssemblyName>{assembly}</AssemblyName></Project>', encoding="utf-8")
            (source / "selvage.required.json").write_text(json.dumps({"rules": [{"signature": rule} for rule in rules]}), encoding="utf-8")
            for number, rule in enumerate(rules):
                self.evidence(project, rule, assembly, digest, token=f"0x0600000{number}")
        other = self.root / "src" / "A.Analyzers"
        other.mkdir()
        (other / "A.Analyzers.csproj").write_text("<Project />", encoding="utf-8")

    def path(self, project, rule):
        return self.root / "out" / project / "evidence" / "net11-release" / rule.strip("()") / "evidence.json"

    def evidence(self, project, rule, assembly, digest, verified=True, token="0x06000001"):
        path = self.path(project, rule)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps({"subject": {"assemblyName": assembly, "assemblySha256": digest, "signature": rule, "methodToken": token}, "verifier": {"verified": verified}}), encoding="utf-8")

    def package(self, name, files):
        path = self.root / name
        with zipfile.ZipFile(path, "w") as archive:
            for file, content in files.items():
                archive.writestr(file, content)
        return str(path)

    def call(self, *arguments):
        output, errors = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
            code = proven.main(["--sources", str(self.root / "src"), *arguments])
        return code, output.getvalue(), errors.getvalue()

    def read(self):
        return self.call("evidence", str(self.root / "out"))

    def compare(self, proven_lines, packed_lines):
        (self.root / "proven").write_text("".join(line + "\n" for line in proven_lines), encoding="utf-8")
        (self.root / "packed").write_text("".join(line + "\n" for line in packed_lines), encoding="utf-8")
        return self.call("compare", str(self.root / "proven"), str(self.root / "packed"))

    def share(self, *methods):
        (self.root / "methods").write_text("".join(f"{digest}  0x0600000{number}  {name}\n" for digest, number, name in methods), encoding="utf-8")
        return self.call("share", str(self.root / "out"), str(self.root / "methods"))

    def test_the_digest_comes_from_the_evidence_of_every_rule(self):
        self.assertEqual((0, f"{SECOND}  a.dll\n{FIRST}  A.Front.dll\n", ""), self.read())

    def test_rule_without_evidence(self):
        self.path("A.Front", "N()").unlink()
        self.assertEqual((1, "", "Error: A.Front: no proof of N()\n"), self.read())

    def test_project_without_evidence(self):
        self.path("A.Cli", "Main()").unlink()
        self.assertEqual((1, "", "Error: A.Cli: no proof of Main()\n"), self.read())

    def test_evidence_of_a_rule_that_nobody_approved(self):
        self.evidence("A.Cli", "Else()", "a", SECOND)
        self.assertEqual((1, "", "Error: A.Cli: Else() is not in selvage.required.json\n"), self.read())

    def test_evidence_that_says_no(self):
        self.evidence("A.Front", "N()", "A.Front", FIRST, verified=False)
        self.assertEqual((1, "", "Error: A.Front: N() is not proven\n"), self.read())

    def test_evidence_without_a_run_of_the_prover(self):
        # A second build of the same code writes it: it compares the proof with the one before and does not start Lean.
        path = self.path("A.Front", "N()")
        reused = json.loads(path.read_text(encoding="utf-8"))
        del reused["verifier"]
        path.write_text(json.dumps(reused), encoding="utf-8")
        self.assertEqual((1, "", "Error: A.Front: N() is not proven\n"), self.read())
        self.assertIn("| A.Front.dll | 1 | 2 | 50.0 % |\n", self.share((FIRST, 0, "A.Front.dll"), (FIRST, 1, "A.Front.dll"), (SECOND, 0, "a.dll"))[1])

    def test_rules_of_one_project_about_two_dlls(self):
        self.evidence("A.Front", "N()", "A.Front", OTHER)
        self.assertEqual((1, "", "Error: A.Front: its proofs are about 2 DLLs\n"), self.read())

    def test_digests_of_a_package_are_those_of_the_files_in_it(self):
        path = self.package("A.Build.1.0.0.nupkg", {"tools/a.dll": "abc", "tools/A.Front.dll": "", "analyzers/A.Analyzers.dll": "x", "tools/a.runtimeconfig.json": "{}"})
        code, output, errors = self.call("packed", path)
        self.assertEqual((0, ""), (code, errors))
        self.assertEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  A.Build.1.0.0.nupkg/tools/a.dll\n"
                         "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  A.Build.1.0.0.nupkg/tools/A.Front.dll\n", output)

    def test_package_that_carries_no_tool_is_not_listed(self):
        self.assertEqual((0, "", ""), self.call("packed", self.package("A.Templates.1.0.0.nupkg", {"content/x.cs": ""})))

    def test_packed_dlls_that_were_proven(self):
        packed = [f"{SECOND}  A.nupkg/tools/net/a.dll", f"{FIRST}  A.nupkg/tools/net/A.Front.dll", f"{SECOND}  B.nupkg/tools/a.dll", f"{FIRST}  B.nupkg/tools/A.Front.dll"]
        self.assertEqual((0, "4 DLLs in 2 packages are the ones that were proven.\n", ""), self.compare([f"{SECOND}  a.dll", f"{FIRST}  A.Front.dll"], packed))

    def test_one_other_dll_in_a_package(self):
        packed = [f"{SECOND}  A.nupkg/tools/a.dll", f"{OTHER}  A.nupkg/tools/A.Front.dll"]
        self.assertEqual((1, "", "Error: A.nupkg/tools/A.Front.dll is not the DLL that was proven\n"), self.compare([f"{SECOND}  a.dll", f"{FIRST}  A.Front.dll"], packed))

    def test_the_proven_bytes_under_another_name_do_not_count(self):
        packed = [f"{FIRST}  A.nupkg/tools/a.dll", f"{SECOND}  A.nupkg/tools/A.Front.dll"]
        self.assertEqual(1, self.compare([f"{SECOND}  a.dll", f"{FIRST}  A.Front.dll"], packed)[0])

    def test_package_that_lacks_one_of_the_dlls(self):
        self.assertEqual((1, "", "Error: A.nupkg: a.dll is missing\n"), self.compare([f"{SECOND}  a.dll", f"{FIRST}  A.Front.dll"], [f"{FIRST}  A.nupkg/tools/A.Front.dll"]))

    def test_nothing_proven_or_nothing_packed_is_no_agreement(self):
        self.assertEqual((1, "", "Error: no proven DLL is named\n"), self.compare([], [f"{FIRST}  A.nupkg/tools/A.Front.dll"]))
        self.assertEqual((1, "", "Error: no packed DLL is named\n"), self.compare([f"{FIRST}  A.Front.dll"], []))

    def test_share_of_the_methods_whose_rule_is_proven(self):
        front, tool = [(FIRST, number, "A.Front.dll") for number in range(8)], [(SECOND, 0, "a.dll"), (SECOND, 1, "a.dll")]
        # Another DLL beside them is not one of Selvage, and the same DLL in a second directory has no more methods.
        code, output, errors = self.share(*front, *tool, *front, (OTHER, 0, "Other.dll"))
        self.assertEqual((0, ""), (code, errors))
        self.assertEqual(["| a.dll | 1 | 2 | 50.0 % |", "| A.Front.dll | 2 | 8 | 25.0 % |", "| **Selvage** | **3** | **10** | **30.0 %** |"], [line for line in output.splitlines() if "%" in line])

    def test_share_counts_only_what_is_proven(self):
        self.evidence("A.Front", "N()", "A.Front", FIRST, verified=False, token="0x06000001")
        code, output, _ = self.share((FIRST, 0, "A.Front.dll"), (FIRST, 1, "A.Front.dll"), (SECOND, 0, "a.dll"))
        self.assertEqual(0, code)
        self.assertIn("| A.Front.dll | 1 | 2 | 50.0 % |\n", output)

    def test_share_of_another_dll_than_the_proven_one(self):
        self.assertEqual((1, "", "Error: A.Front: the DLL that its proofs are about was not read\n"), self.share((OTHER, 0, "A.Front.dll"), (OTHER, 1, "A.Front.dll"), (SECOND, 0, "a.dll")))

    def test_share_without_a_proven_method_among_those_that_were_counted(self):
        self.assertEqual((1, "", "Error: A.Front: N() is proven and was not counted\n"), self.share((FIRST, 0, "A.Front.dll"), (SECOND, 0, "a.dll")))

    def test_share_of_a_project_without_a_proof(self):
        self.path("A.Cli", "Main()").unlink()
        self.assertEqual((1, "", "Error: A.Cli: nothing is proven\n"), self.share((FIRST, 0, "A.Front.dll"), (FIRST, 1, "A.Front.dll"), (SECOND, 0, "a.dll")))

    def test_repository_names_the_five_assemblies(self):
        self.assertEqual({"Selvage.Frontend": "Selvage.Frontend", "Selvage.Evidence": "Selvage.Evidence", "Selvage.Backend.Lean": "Selvage.Backend.Lean",
                          "Selvage.Reporting": "Selvage.Reporting", "Selvage.Cli": "selvage"}, proven.projects(proven.SOURCES))


class MethodsTests(unittest.TestCase):
    """What methods.cs counts in a DLL, with the real compiler: what somebody has written, and nothing that the compiler adds."""

    SAMPLE = """
        #:property PublishAot=false
        #:property OutputType=Library
        public abstract record Shape(int Sides)
        {
            static Shape() { }
            public int Kept { get; set; }
            public abstract int Area();
            public int Twice => Sides * 2;
            public async System.Threading.Tasks.Task<int> Later() { await System.Threading.Tasks.Task.Yield(); return Sides; }
            public static System.Func<int, int> Adds(int n) { return x => Local(x); int Local(int x) => x + n; }
            public static System.Collections.Generic.IEnumerable<int> Counts() { yield return 1; }
        }
        public sealed class Listed : System.Collections.Generic.IComparer<int>
        {
            int System.Collections.Generic.IComparer<int>.Compare(int x, int y) => x - y;
        }
        """

    def dotnet(self, directory, *arguments):
        done = subprocess.run(["dotnet", *arguments], cwd=directory, check=False, capture_output=True, text=True)
        self.assertEqual(0, done.returncode, done.stdout + done.stderr)
        return done.stdout

    def test_only_what_somebody_has_written_is_counted(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            (root / "Sample.cs").write_text(textwrap.dedent(self.SAMPLE), encoding="utf-8")
            self.dotnet(root, "build", "Sample.cs", "-o", "out", "--nologo", "-v:q")
            dll = root / "out" / "Sample.dll"
            output = self.dotnet(root, "run", str(pathlib.Path(__file__).resolve().with_name("methods.cs")), "--", str(dll))
            found = [line.split("  ") for line in output.splitlines()]
            self.assertEqual({(hashlib.sha256(dll.read_bytes()).hexdigest(), "Sample.dll")}, {(digest, name) for digest, _, name in found})
        # Twice, Later, Adds, Counts and the method of the interface. Not: constructors, the property Kept, the abstract Area, the members of a record, the lambda, the local function and the state machines.
        self.assertEqual(5, len({token for _, token, _ in found}), output)
        self.assertRegex(found[0][1], "^0x06[0-9A-F]{6}$")


if __name__ == "__main__":
    unittest.main()
