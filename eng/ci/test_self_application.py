#!/usr/bin/env python3
"""Tests of self_application.py: that the package of the checkout becomes the verifier of a copy, and what does not count as proven by it.

No test here starts a build or the prover. That the rules are proven shows only the script itself, in the job self-application.
"""
import base64
import contextlib
import hashlib
import io
import json
import pathlib
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree

import self_application

VERSION = "9.9.9-dev"
CONTROL = self_application.CONTROL
LOCK = "src/Selvage.Reporting/packages.lock.json"


class SelfApplicationTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name, "repository")
        self.files = {
            "Directory.Build.props": f"<Project><PropertyGroup><Version>{VERSION}</Version></PropertyGroup></Project>",
            "Directory.Packages.props": '<Project><ItemGroup><PackageVersion Include="Selvage.Build" Version="1.1.2" /><PackageVersion Include="Other" Version="1.1.2" /></ItemGroup></Project>',
            ".gitignore": "artifacts/\n*.nupkg\n",
            CONTROL.file: f"a\n{CONTROL.code}\nb\n",
            "src/Selvage.Reporting/Selvage.Reporting.csproj": '<Project><Import Project="../../eng/build/SelfVerification.props" /></Project>',
            "src/Selvage.Reporting/selvage.required.json": json.dumps({"rules": [{"signature": "System.String R::StatusLabel(S)"}, {"signature": "System.String R::LevelLabel(L)"}]}),
            LOCK: json.dumps({"version": 2, "dependencies": {"net11.0": {
                "Selvage.Build": {"type": "Direct", "requested": "[1.1.2, )", "resolved": "1.1.2", "contentHash": "published"},
                "Other": {"type": "Direct", "requested": "[1.1.2, )", "resolved": "1.1.2", "contentHash": "other"}}}}),
        }
        for name, content in self.files.items():
            self.write(self.root / name, content)
        subprocess.run(["git", "init", "-q", str(self.root)], check=True)
        subprocess.run(["git", "-C", str(self.root), "add", "."], check=True)
        self.package = self.root / "artifacts/packages" / f"Selvage.Build.{VERSION}.nupkg"
        self.write(self.package, "the package of this checkout")
        self.checkout = self.root / "artifacts/self-application/checkout"
        self.builds = []

    @staticmethod
    def write(path, content):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")

    def results(self, version=VERSION, left_out=(), **changed):
        """What a build of the copy leaves behind: the evidence and the result of each rule, and its exit code."""
        directory = self.checkout / "artifacts/self-verification/Selvage.Reporting/evidence/net11-release"
        rows = []
        for name in ("StatusLabel", "LevelLabel"):
            row = {"title": name, "status": "Proven", "code": None, "tool": {"selvageVersion": version}, "subject": {"signature": f"System.String R::{name}({name[0]})"}, **changed.get(name, {})}
            rows.append(row)
            path = directory / name / "evidence.json"
            path.unlink(missing_ok=True)
            if name not in left_out and row["status"] == "Proven":
                self.write(path, json.dumps({"subject": {**row["subject"], "assemblyName": "Selvage.Reporting", "assemblySha256": "1" * 64}, "tool": row["tool"], "verifier": {"verified": True}}))
        self.write(directory / "result.json", json.dumps({"released": all(row["status"] == "Proven" for row in rows), "results": rows}))

    def call(self, first=None, second=None, codes=(0, 1)):
        """Runs the script with these builds in place of the real ones."""
        refuted = {"StatusLabel": {"status": "Refuted", "code": "SEL2001", "counterexample": {"args": ["Refuted (1)"], "actual": '"Proven"'}}}

        def build(checkout, project):
            self.assertEqual(self.checkout, checkout)
            self.builds.append((project, (checkout / CONTROL.file).read_text(encoding="utf-8")))
            self.results(**[first or {}, refuted if second is None else second][len(self.builds) - 1])
            return codes[len(self.builds) - 1]

        output, errors = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
            code = self_application.main([str(self.package.parent)], self.root, build)
        return code, output.getvalue(), errors.getvalue()

    def test_every_rule_proven_and_the_control_refuted_is_accepted(self):
        code, output, errors = self.call()
        self.assertEqual((0, ""), (code, errors))
        self.assertIn(f"Selvage {VERSION} of this checkout proves its 2 rules", output)
        self.assertIn('StatusLabel with an error put in is refuted for the input Refuted (1)', output)
        self.assertEqual([("src/Selvage.Cli", self.files[CONTROL.file]), (CONTROL.project, self.files[CONTROL.file].replace(CONTROL.code, CONTROL.broken))], self.builds)

    def test_the_package_of_the_checkout_is_the_verifier_and_every_other_package_stays_pinned(self):
        self.call()
        packages = (self.checkout / "Directory.Packages.props").read_text(encoding="utf-8")
        self.assertEqual(self.files["Directory.Packages.props"].replace('Include="Selvage.Build" Version="1.1.2"', f'Include="Selvage.Build" Version="{VERSION}"'), packages)
        locked = json.loads((self.checkout / LOCK).read_text(encoding="utf-8"))["dependencies"]["net11.0"]
        digest = base64.b64encode(hashlib.sha512(self.package.read_bytes()).digest()).decode()
        self.assertEqual({"type": "Direct", "requested": f"[{VERSION}, )", "resolved": VERSION, "contentHash": digest}, locked["Selvage.Build"])
        self.assertEqual({"type": "Direct", "requested": "[1.1.2, )", "resolved": "1.1.2", "contentHash": "other"}, locked["Other"])
        # From no other source, and not from the packages that an earlier run has left on this machine.
        config = xml.etree.ElementTree.parse(self.checkout / "nuget.config").getroot()  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - a file that the script under test has just written
        sources = {source.get("key"): source.get("value") for source in config.findall("packageSources/add")}
        mapped = {source.get("key"): [package.get("pattern") for package in source.findall("package")] for source in config.findall("packageSourceMapping/packageSource")}
        self.assertEqual(["Selvage.Build"], mapped["checkout"])
        self.assertEqual(self.package.parent.resolve(), pathlib.Path(sources["checkout"]))
        self.assertEqual(sorted(sources), sorted(mapped))
        folder = pathlib.Path(config.find("config/add[@key='globalPackagesFolder']").get("value"))
        self.assertTrue(folder.is_relative_to(self.checkout.parent), folder)

    def test_the_repository_itself_is_not_touched(self):
        self.call()
        for name, content in self.files.items():
            self.assertEqual(content, (self.root / name).read_text(encoding="utf-8"), name)
        self.assertEqual("", subprocess.run(["git", "-C", str(self.root), "diff", "--name-only"], capture_output=True, text=True, check=True).stdout)

    def test_the_copy_holds_what_is_not_committed_yet_and_nothing_of_an_earlier_run(self):
        self.write(self.checkout / "src/Old.cs", "left from an earlier run")
        self.write(self.root / "src/New.cs", "not added yet")
        self.write(self.root / "src/Selvage.Reporting/Selvage.Reporting.csproj", self.files["src/Selvage.Reporting/Selvage.Reporting.csproj"] + "<!-- changed -->")
        (self.root / ".gitignore").write_text("artifacts/\n*.nupkg\nsrc/Ignored.cs\n", encoding="utf-8")
        self.write(self.root / "src/Ignored.cs", "ignored")
        self.assertEqual(0, self.call()[0])
        self.assertFalse((self.checkout / "src/Old.cs").exists())
        self.assertFalse((self.checkout / "src/Ignored.cs").exists())
        self.assertTrue((self.checkout / "src/New.cs").is_file())
        self.assertIn("changed", (self.checkout / "src/Selvage.Reporting/Selvage.Reporting.csproj").read_text(encoding="utf-8"))

    def refused(self, message, **arguments):
        code, output, errors = self.call(**arguments)
        self.assertEqual(1, code)
        self.assertIn(message, errors)
        self.assertNotIn("proves its", output)

    def test_a_failed_build_is_refused(self):
        self.refused("the build of src/Selvage.Cli ended with exit code 1", codes=(1, 1))
        self.assertEqual(1, len(self.builds))

    def test_a_rule_without_evidence_is_refused(self):
        self.refused("no proof of System.String R::LevelLabel(L)", first={"left_out": ("LevelLabel",)})

    def test_a_proof_of_another_version_is_refused(self):
        self.refused("is checked by Selvage 1.1.2", first={"version": "1.1.2"})

    def test_a_control_that_builds_is_refused(self):
        self.refused("builds although StatusLabel has an error", codes=(0, 0))

    def test_a_control_that_fails_for_another_reason_is_refused(self):
        for name, second in (("another rule", {"LevelLabel": {"status": "Refuted", "code": "SEL2001", "counterexample": {"args": ["1"]}}}),
                             ("open", {"StatusLabel": {"status": "Unknown", "code": "SEL3001"}}),
                             ("no inputs", {"StatusLabel": {"status": "Refuted", "code": "SEL2001", "counterexample": None}}),
                             ("nothing refuted", {})):
            with self.subTest(name):
                self.builds.clear()
                self.refused("StatusLabel has to be refuted with an input, and no other rule", second=second)

    def test_a_control_without_a_result_is_refused(self):
        def build(checkout, project):
            self.builds.append(project)
            if len(self.builds) == 1:
                self.results()
                return 0
            return 1  # Nothing was verified: the result that lies there is the one of the first build.

        errors = io.StringIO()
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(errors):
            self.assertEqual(1, self_application.main([str(self.package.parent)], self.root, build))
        self.assertIn("StatusLabel has to be refuted with an input, and no other rule", errors.getvalue())

    def test_a_control_that_no_longer_fits_the_source_is_refused(self):
        self.write(self.root / CONTROL.file, "another text")
        self.refused(f"{CONTROL.file} holds '{CONTROL.code}' 0 times")
        self.assertEqual([], self.builds)

    def test_a_directory_without_the_package_of_this_version_is_refused(self):
        self.package.rename(self.package.with_name("Selvage.Build.1.1.2.nupkg"))
        self.refused(f"Selvage.Build.{VERSION}.nupkg")
        self.assertEqual([], self.builds)

    def test_a_reference_that_is_not_there_is_refused(self):
        self.write(self.root / "Directory.Packages.props", "<Project />")
        self.refused("Directory.Packages.props names Selvage.Build 0 times")
        self.assertEqual([], self.builds)

    def test_a_checkout_with_the_published_version_is_refused(self):
        """Then nothing could tell the two verifiers apart."""
        self.write(self.root / "Directory.Packages.props", self.files["Directory.Packages.props"].replace("1.1.2", VERSION))
        self.refused(f"the checkout has the version {VERSION} of the published verifier")
        self.assertEqual([], self.builds)

    def test_the_control_fits_the_source_of_today(self):
        source = (self_application.REPOSITORY / CONTROL.file).read_text(encoding="utf-8")
        self.assertEqual(1, source.count(CONTROL.code))
        self.assertIn(f" {CONTROL.rule}(", source)


if __name__ == "__main__":
    unittest.main()
