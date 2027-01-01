#!/usr/bin/env python3
"""Tests of offline.py: python3 eng/ci/test_offline.py. They need Linux and the right to become root, as offline.py itself does."""
import os
import pathlib
import subprocess
import sys
import unittest

SCRIPT = pathlib.Path(__file__).with_name("offline.py")


# issue 452
class OfflineTests(unittest.TestCase):
    def run_offline(self, *command, **environment):
        return subprocess.run([sys.executable, str(SCRIPT), *command], env={**os.environ, **environment}, capture_output=True, text=True, check=False)

    def python(self, text, **environment):
        return self.run_offline(sys.executable, "-c", text, **environment)

    def test_only_the_loopback_device_is_there(self):
        run = self.python("import socket; print([name for _, name in socket.if_nameindex()])")
        self.assertEqual((0, "['lo']\n", ""), (run.returncode, run.stdout, run.stderr))

    def test_a_connection_to_the_outside_fails_at_once(self):
        # An address for documentation (RFC 5737): with a network this would wait for an answer that never comes.
        run = self.python("import socket\ntry:\n    socket.create_connection(('192.0.2.1', 443), 1)\nexcept OSError as error:\n    print(error.strerror)")
        self.assertEqual("Network is unreachable\n", run.stdout, run.stderr)

    def test_two_processes_of_the_command_reach_each_other(self):
        """dotnet test talks to its test host this way."""
        run = self.python("import socket\nserver = socket.create_server(('127.0.0.1', 0))\nclient = socket.create_connection(server.getsockname())\nclient.sendall(b'x')\nprint(server.accept()[0].recv(1))")
        self.assertEqual("b'x'\n", run.stdout, run.stderr)

    def test_the_command_runs_as_the_same_user_in_the_same_environment(self):
        run = self.python("import os; print(os.getuid(), os.getgid(), os.getcwd(), os.environ['HOME'], os.environ['PATH'], os.environ['SOME_VALUE'])", SOME_VALUE="a b")
        self.assertEqual(f"{os.getuid()} {os.getgid()} {os.getcwd()} {os.environ['HOME']} {os.environ['PATH']} a b\n", run.stdout, run.stderr)

    def test_the_exit_code_is_the_one_of_the_command(self):
        self.assertEqual(7, self.python("raise SystemExit(7)").returncode)

    def test_without_a_command_nothing_runs(self):
        self.assertEqual(2, self.run_offline().returncode)


if __name__ == "__main__":
    unittest.main()
