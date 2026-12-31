#!/usr/bin/env python3
"""Tests of what the workflows in .github/workflows promise each other: python3 eng/ci/test_workflows.py

They read the text, because the runner has no parser for YAML in the standard library of Python.
"""
import pathlib
import re
import subprocess
import unittest

REPOSITORY = pathlib.Path(__file__).resolve().parents[2]
WORKFLOWS = REPOSITORY / ".github/workflows"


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


class SelfVerificationTests(unittest.TestCase):
    SWITCH = "SelvageSelfVerification"

    # issue 444: the rules of Selvage itself are proven once per run, by a build that says nothing about it
    def test_one_job_proves_the_rules_of_selvage(self):
        job = jobs(text("verify"))["self-verification"]
        self.assertIn("dotnet build Selvage.slnx -c Release", job)
        self.assertNotIn(self.SWITCH, job)

    # issue 444
    def test_the_proof_is_left_out_only_where_another_job_does_it(self):
        off = {(path.stem, name) for path in WORKFLOWS.glob("*.yml") for name, job in jobs(path.read_text(encoding="utf-8")).items() if self.SWITCH in job}
        self.assertEqual({("verify", "tests"), ("verify", "acceptance"), ("verify", "e2e"), ("verify", "packages"), ("editors", "packages")}, off)
        for workflow, name in off:
            self.assertIn(f"      {self.SWITCH}: 'false'\n", block(jobs(text(workflow))[name], "env", 4), f"{workflow}: {name}")

    # issue 444: a script or a project that turns it off would do so in a release and on the machine of a developer, too
    def test_nothing_but_a_workflow_leaves_the_proof_out(self):
        listed = subprocess.run(["git", "ls-files", "*.sh", "*.ps1", "*.csproj", "*.props", "*.targets", "*Dockerfile*", "*.slnx"], cwd=REPOSITORY, capture_output=True, text=True, check=True).stdout.split("\n")
        naming = [name for name in listed if name and self.SWITCH in (REPOSITORY / name).read_text(encoding="utf-8")]
        self.assertEqual(["eng/build/SelfVerification.props"], naming)

    # issue 444
    def test_the_packages_hold_what_was_proven(self):
        below = jobs(text("verify"))
        self.assertIn("eng/ci/proven.py evidence artifacts/self-verification > proven.sha256", below["self-verification"])
        self.assertIn("eng/ci/proven.py compare", below["proofs"])


class ProofsTests(unittest.TestCase):
    # issue 444: the ruleset of main asks for the job proofs, so it has to wait for every other job and to look at each result
    def test_proofs_needs_every_other_job(self):
        below = jobs(text("verify"))
        needs = re.search(r"^    needs: \[(.*)\]$", below["proofs"], re.MULTILINE)[1].split(", ")
        self.assertEqual(sorted(set(below) - {"proofs"}), sorted(needs))
        self.assertIn("    if: always()\n", below["proofs"])

    # issue 444
    def test_proofs_fails_unless_every_job_succeeded(self):
        script = re.search(r"RESULTS: \$\{\{ join\(needs\.\*\.result, ' '\) \}\}\n +run: \|\n((?: {10}.*\n)+)", jobs(text("verify"))["proofs"])[1]
        for results, passes in (("success success", True), ("success failure", False), ("skipped success", False), ("success cancelled", False), ("", False)):
            with self.subTest(results=results):
                run = subprocess.run(["bash", "-e", "-c", script], env={"PATH": "/usr/bin:/bin", "RESULTS": results}, capture_output=True)
                self.assertEqual(passes, run.returncode == 0)


class PermissionTests(unittest.TestCase):
    # issue 443: GitHub refuses a called workflow that asks for more than its caller grants, and then no release starts
    def test_a_release_grants_verify_what_it_asks_for(self):
        asked = set(re.findall(r"^ +(\w[\w-]*: (?:read|write))$", "".join(jobs(text("verify")).values()), re.MULTILINE))
        granted = set(re.findall(r"^ +(\w[\w-]*: (?:read|write))$", jobs(text("release"))["verify"], re.MULTILINE))
        self.assertIn("actions: read", asked)
        self.assertLessEqual(asked, granted)


if __name__ == "__main__":
    unittest.main()
