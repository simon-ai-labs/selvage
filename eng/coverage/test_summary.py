#!/usr/bin/env python3
"""Tests of summary.py and of the settings the coverage is collected with: python3 eng/coverage/test_summary.py"""
import contextlib
import io
import pathlib
import re
import tempfile
import unittest
import xml.etree.ElementTree as ET
from unittest import mock

import summary

HERE = pathlib.Path(__file__).resolve().parent


# issue 448
class SummaryTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = pathlib.Path(directory.name)
        (self.root / "src").mkdir()
        (self.root / "reports").mkdir()
        self.source("A.cs")
        for name, value in (("REPOSITORY", str(self.root)), ("ROOTS", ("src/",)), ("WITHOUT_CODE", {})):
            patch = mock.patch.object(summary, name, value)
            patch.start()
            self.addCleanup(patch.stop)

    def source(self, name):
        (self.root / "src" / name).write_text("class A { }\n", encoding="utf-8")

    def report(self, name, *lines):
        """Lines as (number, hits) or (number, hits, taken branches, all branches)."""
        text = "".join(f'<line number="{line[0]}" hits="{line[1]}"' + (f' condition-coverage="50% ({line[2]}/{line[3]})"' if len(line) > 2 else "") + " />" for line in lines)
        (self.root / "reports" / f"{name}.cobertura.xml").write_text(
            f'<coverage><packages><package><classes><class filename="{self.root}/src/A.cs"><lines>{text}</lines></class></classes></package></packages></coverage>', encoding="utf-8")

    def call(self, line=0, branch=0):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output), \
                mock.patch("sys.argv", ["summary.py", str(self.root / "reports"), "--min-line", str(line), "--min-branch", str(branch)]):
            try:
                code = summary.main()
            except SystemExit as stop:
                code = stop.code
        return code, output.getvalue()

    def test_lines_of_two_processes_are_put_together(self):
        self.report("1", (1, 1), (2, 0), (3, 0))
        self.report("2", (1, 0), (2, 1), (3, 0))
        self.assertIn("2/3", self.call()[1].replace(" of ", "/"))

    def test_of_the_branches_of_a_line_the_better_report_counts_and_not_the_sum(self):
        """A report says how many branches were taken and not which ones: two times one of two can be the same one."""
        self.report("1", (1, 1, 1, 2))
        self.report("2", (1, 1, 1, 2))
        self.assertEqual(0, self.call(branch=50)[0])
        self.assertEqual(1, self.call(branch=51)[0])

    def test_floor_that_is_missed(self):
        self.report("1", (1, 1), (2, 0))
        self.assertEqual(0, self.call(line=50)[0])
        self.assertEqual(1, self.call(line=51)[0])

    def test_file_that_no_report_names_fails(self):
        self.report("1", (1, 1))
        self.source("B.cs")
        code, output = self.call(line=1)
        self.assertEqual(1, code)
        self.assertIn("Not measured: src/B.cs", output)


# issue 448
class SettingsTests(unittest.TestCase):
    def test_no_dll_is_rewritten_on_disk(self):
        [collector] = ET.parse(HERE / "coverage.runsettings").getroot().iter("DataCollector")  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - a file of this repository
        self.assertEqual("Code Coverage", collector.get("friendlyName"))
        self.assertEqual("cobertura", collector.findtext("Configuration/Format"))
        values = {element.tag: element.text for element in collector.find("Configuration/CodeCoverage") if element.tag.startswith("Enable")}
        self.assertEqual({"EnableStaticManagedInstrumentation": "False", "EnableDynamicManagedInstrumentation": "True",
                          "EnableStaticNativeInstrumentation": "False", "EnableDynamicNativeInstrumentation": "False"}, values)

    # issue 564
    def test_only_dlls_of_the_product_are_measured(self):
        root = ET.parse(HERE / "coverage.runsettings").getroot()  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - a file of this repository
        include, exclude = ([path.text for path in root.iterfind(f".//ModulePaths/{kind}/ModulePath")] for kind in ("Include", "Exclude"))

        def measured(name):
            path = f"/work/artifacts/bin/Some/release/{name}.dll"
            return any(re.fullmatch(p, path, re.I) for p in include) and not any(re.fullmatch(p, path, re.I) for p in exclude)

        repository = HERE.parents[1]
        projects = [project for root in summary.ROOTS for project in (repository / root).rglob("*.csproj")]
        self.assertTrue(projects)
        for project in projects:
            own = re.search(r"<AssemblyName>(.+?)</AssemblyName>", project.read_text(encoding="utf-8"))
            with self.subTest(project=project.name):
                self.assertTrue(measured(own.group(1) if own else project.stem))
        for name in ("Microsoft.CodeAnalysis.CSharp", "MSBuild", "NuGet.Commands", "Selvage.Tests", "Selvage.E2E.Tests"):
            with self.subTest(name=name):
                self.assertFalse(measured(name))

    def test_every_test_process_gets_the_settings(self):
        script = re.sub(r"\\\n\s*", "", (HERE / "run.sh").read_text(encoding="utf-8"))
        started = [line for line in script.split("\n") if re.search(r"\bdotnet test\b", line) and not line.lstrip().startswith("#")]
        self.assertTrue(started)
        for line in started:
            self.assertIn("--settings eng/coverage/coverage.runsettings", line)


if __name__ == "__main__":
    unittest.main()
