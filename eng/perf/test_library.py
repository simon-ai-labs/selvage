#!/usr/bin/env python3
"""Tests of library.py without a build, a prover or a clock: what a row says, and that the table in the documentation still has the columns of the script."""
import pathlib
import tempfile
import unittest

import library


# issue 575
class RowTests(unittest.TestCase):
    SIZES = {"lines": 30299, "compiled": 274_900_000, "jobs": 101, "samples": {"Programs": (83, 1_234_567), "Examples": (10, 45_678)}}

    def test_a_row_has_every_time_and_every_size(self):
        times = {"library": [(78.0, 189.2), (71.7, 174.0)], "samples": {"Programs": 137.04, "Examples": 4.7}}
        self.assertEqual("| #566 | `abc1234` | 78.0, 71.7 s | 189, 174 s | 30,299 | 274.9 MB | 101 | 137.0 s | 83 rules, 1,234,567 bytes | 4.7 s | 10 rules, 45,678 bytes |",
                         library.row("#566", "abc1234", self.SIZES, times))

    def test_without_times_the_row_says_that_there_are_none(self):
        self.assertEqual("| #566 | `abc1234` | – | – | 30,299 | 274.9 MB | 101 | – | 83 rules, 1,234,567 bytes | – | 10 rules, 45,678 bytes |",
                         library.row("#566", "abc1234", self.SIZES, None))

    def test_jobs_are_read_from_the_last_line_of_lake(self):
        self.assertEqual(101, library.jobs("✔ [99/101] Built Selvage (230ms)\nBuild completed successfully (101 jobs).\n"))
        with self.assertRaises(SystemExit):
            library.jobs("error: build failed\n")

    def test_sizes_are_counted_from_the_files(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            for name, text in {"Selvage.lean": "a\nb\n", "Selvage/Cil.lean": "c\n", ".lake/build/x.olean": "12345", "Selvage/note.txt": "no\n"}.items():
                (root / name).parent.mkdir(parents=True, exist_ok=True)
                (root / name).write_text(text, encoding="utf-8")
            self.assertEqual(3, library.lines(root))
            self.assertEqual(5, library.size(root / ".lake/build"))

    def test_proofs_of_a_sample_are_counted(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            for rule, text in {"A": "123", "B": "12345"}.items():
                (root / "net11-release" / rule).mkdir(parents=True)
                (root / "net11-release" / rule / "hull.lean").write_text(text, encoding="utf-8")
            self.assertEqual((2, 8), library.proofs(root))

    def test_a_sample_without_proofs_is_no_measurement(self):
        with tempfile.TemporaryDirectory() as directory, self.assertRaises(SystemExit):
            library.proofs(pathlib.Path(directory))


# issue 575
class DocumentationTests(unittest.TestCase):
    def test_the_table_has_the_columns_of_the_script_and_one_row_for_each_issue(self):
        text = (library.ROOT / "docs/library-size.md").read_text(encoding="utf-8").splitlines()
        start = text.index(library.HEADER[0])
        self.assertEqual(library.HEADER[1], text[start + 1])
        rows = []
        for line in text[start + 2:]:
            if not line.startswith("|"):
                break
            rows.append([cell.strip() for cell in line.strip("|").split("|")])
        self.assertTrue(rows)
        self.assertEqual("before", rows[0][0])
        self.assertEqual({len(library.COLUMNS)}, {len(cells) for cells in rows})
        names = [cells[0] for cells in rows]
        self.assertEqual(len(set(names)), len(names), "An issue has two rows.")


if __name__ == "__main__":
    unittest.main()
