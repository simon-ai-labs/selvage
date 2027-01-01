#!/usr/bin/env python3
"""Tests of what the workflows in .github/workflows promise each other: python3 eng/ci/test_workflows.py

They read the text, because the runner has no parser for YAML in the standard library of Python.
"""
import pathlib
import re
import subprocess
import tempfile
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

    def test_no_digest_stands_in_for_the_proof_of_a_rule_of_selvage(self):
        """With a committed selvage.proofs.json the job self-verification would compare the rules and prove none."""
        for project in sorted(path.parent for path in REPOSITORY.glob("src/*/selvage.required.json")):
            digests = f"{project.relative_to(REPOSITORY)}/selvage.proofs.json"
            with self.subTest(digests):
                self.assertEqual("", subprocess.run(["git", "ls-files", digests], cwd=REPOSITORY, capture_output=True, text=True, check=True).stdout)
                self.assertEqual(0, subprocess.run(["git", "check-ignore", "-q", "--no-index", digests], cwd=REPOSITORY, check=False).returncode, "a build writes it, and git add would take it")

    def test_the_packages_of_the_commit_prove_the_rules_of_selvage_as_well(self):
        below = jobs(text("verify"))
        job = below["self-application"]
        self.assertIn("    needs: packages\n", job)
        packed = re.search(r"name: (\S+)\n +path: artifacts/release/\n", below["packages"])[1]
        self.assertRegex(job, rf"name: {packed}\n +path: packages-to-try\n")
        self.assertIn("python3 eng/ci/self_application.py packages-to-try", job)
        # The published version decides. What this job does stands beside that and replaces nothing (ADR-16).
        self.assertNotIn("self_application", below["self-verification"])

    # issue 444
    def test_the_packages_hold_what_was_proven(self):
        below = jobs(text("verify"))
        self.assertIn("eng/ci/proven.py evidence artifacts/self-verification > proven.sha256", below["self-verification"])
        self.assertIn("eng/ci/proven.py compare", below["proofs"])

    def test_the_run_shows_which_share_of_selvage_is_proven(self):
        job = jobs(text("verify"))["self-verification"]
        # After the proof, about the DLLs that it is about, in the log and on the page of the run. The shell stops at a failure before the pipe.
        self.assertLess(job.index("dotnet build Selvage.slnx -c Release"), job.index("dotnet run eng/ci/methods.cs"))
        self.assertRegex(job, r"shell: bash\n +run: \|\n +dotnet run eng/ci/methods\.cs -- \S+ > methods\.txt\n +python3 eng/ci/proven\.py share artifacts/self-verification methods\.txt \| tee -a \"\$GITHUB_STEP_SUMMARY\"\n")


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


class PackagesTests(unittest.TestCase):
    # issue 456: another compiler writes other bytes, and the job proofs compares the DLLs of these two jobs
    def test_what_is_compared_comes_from_the_same_sdk(self):
        for workflow, name in (("verify", "self-verification"), ("verify", "packages"), ("editors", "packages")):
            with self.subTest(workflow=workflow, job=name):
                job = jobs(text(workflow))[name]
                self.assertIn("      - uses: ./.github/actions/verifier\n", job)
                self.assertNotIn("setup-dotnet", job)

    # issue 458: a tag that does not name the version ends in pack.sh, before anything is built
    def test_the_job_packages_hands_the_tag_on(self):
        job = jobs(text("verify"))["packages"]
        script = re.search(r"- name: Build the packages\n +run: \|\n((?: {10}.*\n)+)", job)[1]
        for kind, name, expected in (("tag", "v9.9.9", ["v9.9.9"]), ("branch", "dev/9.9.9", []), ("", "12/merge", [])):
            with self.subTest(kind=kind, name=name), tempfile.TemporaryDirectory() as directory:
                script_of_the_packages = pathlib.Path(directory, "eng/release/pack.sh")
                script_of_the_packages.parent.mkdir(parents=True)
                script_of_the_packages.write_text('printf "%s\\n" "$@" > arguments\n[ $# -gt 0 ] || : > arguments\n', encoding="utf-8")
                subprocess.run(["bash", "-e", "-c", script], cwd=directory, env={"PATH": "/usr/bin:/bin", "GITHUB_REF_TYPE": kind, "GITHUB_REF_NAME": name}, check=True)
                self.assertEqual(expected, pathlib.Path(directory, "arguments").read_text(encoding="utf-8").split())


class ReleaseTests(unittest.TestCase):
    # issue 458
    def test_there_is_no_draft_without_every_check(self):
        needs = re.search(r"^    needs: \[(.*)\]$", jobs(text("release"))["release"], re.MULTILINE)[1].split(", ")
        self.assertEqual(["editors", "semgrep", "trivy", "verify"], sorted(needs))
        self.assertNotIn("if:", jobs(text("release"))["release"])

    # issue 458: what is published is what windows and macos have tried and proofs has compared, not another build of the same commit
    def test_a_release_builds_no_package(self):
        for name, job in jobs(text("release")).items():
            self.assertNotRegex(job, r"pack\.sh|(?m:^ +(- )?(run: )?dotnet (build|pack|publish))", name)
        tried = re.search(r"name: (\S+)\n +path: packages-to-try\n", jobs(text("verify"))["windows"])[1]
        self.assertRegex(jobs(text("release"))["release"], rf"name: {tried}\n +path: release-files\n")
        self.assertNotIn("SelvageSelfVerification", text("release"))

    # issue 458
    def test_a_changed_file_ends_the_release_before_there_is_a_draft(self):
        job = jobs(text("release"))["release"]
        script = re.search(r"- name: The packages are the ones that were tried\n +working-directory: release-files\n +run: (.*)\n", job)
        self.assertLess(script.start(), job.index("gh release create"))
        for change, passes in ((None, True), ("a.nupkg", False), ("b.nupkg", False)):
            with self.subTest(change=change), tempfile.TemporaryDirectory() as directory:
                for name in ("a.nupkg", "b.nupkg"):
                    pathlib.Path(directory, name).write_text(name, encoding="utf-8")
                subprocess.run("sha256sum -- *.nupkg > SHA256SUMS", shell=True, cwd=directory, check=True)
                if change:
                    pathlib.Path(directory, change).write_text("another", encoding="utf-8")
                run = subprocess.run(["bash", "-e", "-c", script[1]], cwd=directory, capture_output=True)
                self.assertEqual(passes, run.returncode == 0)
        # A file that no line of the list names would be published without a comparison.
        with tempfile.TemporaryDirectory() as directory:
            for name in ("a.nupkg", "b.nupkg"):
                pathlib.Path(directory, name).write_text(name, encoding="utf-8")
            subprocess.run("sha256sum -- a.nupkg > SHA256SUMS", shell=True, cwd=directory, check=True)
            self.assertNotEqual(0, subprocess.run(["bash", "-e", "-c", script[1]], cwd=directory, capture_output=True).returncode)


class RarelyUsedTests(unittest.TestCase):
    """issue 520: what nobody starts for weeks can be broken without anybody seeing it."""

    def test_the_container_runs_the_commands_of_the_documentation(self):
        readme = (REPOSITORY / "README.md").read_text(encoding="utf-8")
        commands = re.search(r"```bash\n(docker build -f eng/docker/Dockerfile\.build .*\n(?:docker run .*\n)+)```", readme)[1]
        for place in ("docs/quickstart.md", "docs/datasheet/Selvage-EN.tex"):
            self.assertIn(commands, (REPOSITORY / place).read_text(encoding="utf-8"), place)
        job = jobs(text("container"))["container"]
        for command in commands.splitlines():
            self.assertIn(f"run: {command}\n", job)
        triggers = block(text("container"), "on")
        for trigger in ("schedule", "workflow_dispatch"):
            self.assertIn(f"  {trigger}:", triggers)
        # Not for every push, only for one that changes the container.
        self.assertEqual(["eng/docker/**", ".github/workflows/container.yml"], re.findall(r"'([^']*)'", re.search(r"paths: \[(.*)\]", block(triggers, "push", 2))[1]))

    def test_every_test_of_the_extension_for_vs_code_runs(self):
        job = jobs(text("editors"))["journey"]
        for name in ("deactivate.test.js", "journey.js", "run.js", "trust.js"):
            self.assertRegex(job, rf"node (?:--test )?editors/vscode/test/{re.escape(name)}", name)

    def test_the_generated_conformance_cases_are_compared_with_their_script(self):
        job = jobs(text("verify"))["tests"]
        script = re.search(r"- name: The conformance cases are what their script writes\n +run: \|\n((?: {10}.*\n)+)", job)[1]
        self.assertEqual(["python3 eng/conformance/programs.py", "git diff --exit-code -- proofs/Selvage/Cil/ConformancePrograms.lean"], [line.strip() for line in script.splitlines()])


class PermissionTests(unittest.TestCase):
    # issue 443: GitHub refuses a called workflow that asks for more than its caller grants, and then no release starts
    def test_a_release_grants_verify_what_it_asks_for(self):
        asked = set(re.findall(r"^ +(\w[\w-]*: (?:read|write))$", "".join(jobs(text("verify")).values()), re.MULTILINE))
        granted = set(re.findall(r"^ +(\w[\w-]*: (?:read|write))$", jobs(text("release"))["verify"], re.MULTILINE))
        self.assertIn("actions: read", asked)
        self.assertLessEqual(asked, granted)


if __name__ == "__main__":
    unittest.main()
