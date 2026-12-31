#!/usr/bin/env python3
"""Tests of what the workflows in .github/workflows promise each other: python3 eng/ci/test_workflows.py

They read the text, because the runner has no parser for YAML in the standard library of Python.
"""
import pathlib
import re
import unittest

WORKFLOWS = pathlib.Path(__file__).resolve().parents[2] / ".github/workflows"


def text(name):
    return (WORKFLOWS / f"{name}.yml").read_text(encoding="utf-8")


def block(content, key, indent=0):
    """What stands below a key, without comments and empty lines."""
    found = re.search(rf"^{' ' * indent}{re.escape(key)}:[^\S\n]*\n((?:(?: {{{indent + 1},}}.*)?\n)*)", content, re.MULTILINE)
    return "" if found is None else "".join(line + "\n" for line in found[1].split("\n") if line.strip() and not line.lstrip().startswith("#"))


def jobs(content):
    below = block(content, "jobs")
    return {name: block(below, name, 2) for name in re.findall(r"^  ([\w-]+):$", below, re.MULTILINE)}


class ConcurrencyTests(unittest.TestCase):
    # issue 457: only the run of an older commit of a pull request ends early; every other run has a group of its own
    def test_a_newer_commit_of_a_pull_request_replaces_the_older_run(self):
        for name in ("verify", "semgrep", "trivy"):
            with self.subTest(workflow=name):
                self.assertEqual(
                    f"  group: {name}-${{{{ github.event_name == 'pull_request' && github.event.pull_request.number || github.run_id }}}}\n"
                    "  cancel-in-progress: ${{ github.event_name == 'pull_request' }}\n",
                    block(text(name), "concurrency"))

    # issue 457: editors.yml runs for pushes and knows no pull request
    def test_editors_never_replace_a_run_of_main_of_a_milestone_or_of_a_tag(self):
        kept = "github.ref_type != 'branch' || github.ref_name == 'main' || startsWith(github.ref_name, 'dev/')"
        self.assertEqual(
            f"  group: editors-${{{{ ({kept}) && github.run_id || github.ref_name }}}}\n"
            f"  cancel-in-progress: ${{{{ !({kept}) }}}}\n",
            block(text("editors"), "concurrency"))

    # issue 457
    def test_a_release_is_never_cancelled(self):
        for name in ("release", "publish"):
            self.assertNotIn("cancel-in-progress", text(name))


class PermissionTests(unittest.TestCase):
    # issue 443: GitHub refuses a called workflow that asks for more than its caller grants, and then no release starts
    def test_a_release_grants_verify_what_it_asks_for(self):
        asked = set(re.findall(r"^ +(\w[\w-]*: (?:read|write))$", "".join(jobs(text("verify")).values()), re.MULTILINE))
        granted = set(re.findall(r"^ +(\w[\w-]*: (?:read|write))$", jobs(text("release"))["verify"], re.MULTILINE))
        self.assertIn("actions: read", asked)
        self.assertLessEqual(asked, granted)


if __name__ == "__main__":
    unittest.main()
