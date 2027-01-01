#!/usr/bin/env python3
"""Runs a command without a network: offline.py <command> [<argument>...]

The unit tests run without the prover and without a network (AGENTS.md, section 7), and CI starts them this way, so that a test that needs one fails and does not
fetch something in silence. The command gets a network of its own with nothing but the loopback device, over which dotnet test talks to its test host. It runs as the
same user, in the same directory and with the same environment. Only root can make such a network: for everybody else the script calls sudo. Linux only.
"""
import fcntl
import os
import socket
import struct
import sys

SIOCSIFFLAGS = 0x8914
IFF_UP = 0x1


def main():
    if len(sys.argv) < 2:
        print(__doc__, file=sys.stderr)
        return 2
    if sys.argv[1] != "--as":
        user = f"{os.getuid()}:{os.getgid()}"
        again = [sys.executable, os.path.abspath(__file__), "--as", user, *sys.argv[1:]]
        if os.geteuid() != 0:
            # sudo replaces the search path and the home directory also when it is told to keep the environment.
            again = ["sudo", "--preserve-env", "env", *(f"{name}={os.environ[name]}" for name in ("PATH", "HOME") if name in os.environ), *again]
        os.execvp(again[0], again)

    user, group = (int(number) for number in sys.argv[2].split(":"))
    os.unshare(os.CLONE_NEWNET)
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as device:
        fcntl.ioctl(device, SIOCSIFFLAGS, struct.pack("16sh14x", b"lo", IFF_UP))
    if user != 0:
        os.setgroups([group])
        os.setgid(group)
        os.setuid(user)
    # nosemgrep: python.lang.security.audit.dangerous-os-exec-tainted-env-args.dangerous-os-exec-tainted-env-args - running the command of the caller, as the caller, is its purpose
    os.execvp(sys.argv[3], sys.argv[3:])


if __name__ == "__main__":
    sys.exit(main())
