#!/usr/bin/env python3
# issue 447
"""What the modules of the Lean library wait for: python3 eng/ci/test_library.py. Lake compiles a module when all its imports are ready, so an import of a late module makes a long
chain of what could be compiled at the same time (docs/adr/ADR-15-build-time.md). Reads only the import lines and needs no Lean."""
import pathlib
import re
import unittest

PROOFS = pathlib.Path(__file__).resolve().parents[2] / "proofs"


def imports(module):
    text = (PROOFS / (module.replace(".", "/") + ".lean")).read_text(encoding="utf-8")
    return {name for name in re.findall(r"(?m)^import (\S+)$", text) if name.startswith("Selvage")}


def reached(module):
    found, waiting = set(), [module]
    while waiting:
        new = imports(waiting.pop()) - found
        found |= new
        waiting += new
    return found


class LibraryTests(unittest.TestCase):
    def test_modules_that_take_long_do_not_wait_for_the_last_ones(self):
        for name in ("Common", "Free", "Renaming", "Spans", "Statements", "Threads"):
            with self.subTest(module=name):
                late = {f"Selvage.Program.{late}" for late in ("Correct", "Tactic", "Refines", "Cases")}
                self.assertEqual(set(), reached(f"Selvage.Program.{name}") & late)

    def test_reader_sees_an_import_over_another_module(self):
        self.assertIn("Selvage.Program.Correct", reached("Selvage.Program.Refines"))

    def test_every_module_is_part_of_the_library(self):
        """A file that nothing imports would be neither compiled nor checked."""
        files = {".".join(path.relative_to(PROOFS).with_suffix("").parts) for path in (PROOFS / "Selvage").rglob("*.lean") if "Conformance" not in path.name}
        self.assertEqual(files, reached("Selvage"))


if __name__ == "__main__":
    unittest.main()
