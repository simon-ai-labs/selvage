#!/usr/bin/env python3
"""Tests of the Dockerfiles that need no container: python3 eng/docker/test_dockerfiles.py

A layer that sets the mode or the owner of a file of an earlier layer holds the whole file a second time.
"""
import pathlib
import re
import unittest

HERE = pathlib.Path(__file__).resolve().parent
# The two large directories, and what puts them into the image.
CREATED_BY = {"/opt/dotnet": "dotnet-install.sh", "/opt/elan": "install-lean.sh"}


def runs(dockerfile):
    """The RUN instructions, each as one line, with the variables of the image replaced."""
    text = re.sub(r"^\s*#.*\n", "", dockerfile, flags=re.MULTILINE).replace("\\\n", " ")
    text = re.sub(r'"?\$\{?ELAN_HOME\}?"?', "/opt/elan", re.sub(r'"?\$\{?DOTNET_ROOT\}?"?', "/opt/dotnet", text))
    return [line for line in text.splitlines() if line.startswith("RUN ")]


def copied(dockerfile):
    """The instructions that change modes or owners of a large directory they did not create."""
    return [run for run in runs(dockerfile) for directory, creator in CREATED_BY.items() if creator not in run
            and any(re.search(rf"\s(?:/opt/?|{directory}(?:/\S*)?)(?=\s|$)", command) for command in re.findall(r"\bch(?:mod|own)\b[^&;|]*", run))]


class DockerfileTests(unittest.TestCase):
    # issue 217
    def test_no_layer_copies_net_or_lean(self):
        for name in ("Dockerfile.verifier", "Dockerfile.build"):
            with self.subTest(name=name):
                self.assertEqual([], copied((HERE / name).read_text(encoding="utf-8")))

    # issue 217: every user of the image can read them, whatever the archive says
    def test_the_layer_that_creates_them_makes_them_readable(self):
        for name in ("Dockerfile.verifier", "Dockerfile.build"):
            for directory, creator in CREATED_BY.items():
                with self.subTest(name=name, directory=directory):
                    [run] = [run for run in runs((HERE / name).read_text(encoding="utf-8")) if creator in run]
                    self.assertIn(f"chmod -R a+rX {directory}", run)

    def test_the_check_tells_the_cases_apart(self):
        for run, found in (
                ("RUN useradd x \\\n && chmod -R a+rX /opt/elan /opt/dotnet", 2),
                ("RUN chown -R x \"$ELAN_HOME\"", 1),
                ("RUN chmod 755 /opt/dotnet/dotnet", 1),
                ("RUN chmod -R a+rX /opt", 2),
                ("RUN chown -R x /opt/selvage && ls /opt/elan", 0),
                ("RUN sh install-lean.sh && chmod -R a+rX /opt/elan", 0)):
            with self.subTest(run=run):
                self.assertEqual(found, len(copied(run)))


if __name__ == "__main__":
    unittest.main()
