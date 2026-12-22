#!/usr/bin/env python3
"""Imports the value tables of the IL tests of dotnet/runtime for the self-test of the CIL model.

    python eng/conformance/import.py <checkout of dotnet/runtime at COMMIT>

Writes proofs/Selvage/Cil/ConformanceData.lean. The IL tests are text; this script reads the operands
and the expected result of every operation out of them. It does not decide whether they are right:
the unit test ConformanceTests runs the same bytes with the same operands on the .NET runtime, and
proofs/Selvage/Cil/Conformance.lean runs them in the model.
"""
import pathlib
import re
import subprocess
import sys

COMMIT = "deae2e32bf0e018e09d64597b7c59b62b73bb3ce"  # tag v11.0.0
TESTS = "src/tests/JIT/IL_Conformance/Old/Conformance_Base"
TARGET = pathlib.Path(__file__).resolve().parents[2] / "proofs/Selvage/Cil/ConformanceData.lean"

# File of the runtime tests -> instruction. The last digit of the name is the operand size in bytes.
ARITHMETIC = {"add": "add", "sub": "sub", "mul": "mul", "and": "and", "or": "or", "xor": "xor"}
CHECKED = {"add_ovf": "add.ovf", "sub_ovf": "sub.ovf", "mul_ovf": "mul.ovf"}
COMPARISON = {"ceq": "ceq", "cgt": "cgt", "clt": "clt"}
BRANCH = {"beq": "beq", "bne": "bne.un", "bge": "bge", "bgt": "bgt", "ble": "ble", "blt": "blt"}
OPCODE = {"add": 0x58, "sub": 0x59, "mul": 0x5A, "and": 0x5F, "or": 0x60, "xor": 0x61, "add.ovf": 0xD6, "mul.ovf": 0xD8, "sub.ovf": 0xDA}
OPCODE_FE = {"ceq": 0x01, "cgt": 0x02, "clt": 0x04}
OPCODE_SHORT = {"beq": 0x2E, "bge": 0x2F, "bgt": 0x30, "ble": 0x31, "blt": 0x32, "bne.un": 0x33}
FILES = ["add_I4", "add_i8", "sub_i4", "sub_i8", "mul_i4", "mul_i8", "and_u4", "and_u8", "or_u4", "or_u8", "xor_u4", "xor_u8",
         "add_ovf_i4", "add_ovf_i8", "sub_ovf_i4", "sub_ovf_i8", "mul_ovf_i4", "mul_ovf_i8", "ceq_i4", "ceq_i8", "cgt_i4", "cgt_i8", "clt_i4", "clt_i8",
         "beq_i4", "beq_i8", "bne_u4", "bne_u8", "bge_i4", "bge_i8", "bgt_i4", "bgt_i8", "ble_i4", "ble_i8", "blt_i4", "blt_i8"]
# These branches lead to the next line whether they are taken or not, so they test nothing.
WITHOUT_RESULT = {("bne_u4", "bne.un L"), ("bne_u8", "bne.un L")}


class Reader:
    """One test file as a list of instructions, with the constants its static fields hold."""

    def __init__(self, path, bits):
        self.name, self.modulus = path.stem, 1 << bits
        text = [re.sub(r"//.*", "", line).strip() for line in path.read_text(encoding="utf-8-sig").splitlines()]
        self.lines = [line for line in (re.sub(r"^\w+:\s*", "", line) for line in text) if line]
        self.fields = {}
        for i, line in enumerate(self.lines):
            if stored := re.match(r"stsfld\s+\S+\s+(\S+)$", line):
                self.fields[stored[1]] = self.value(i - 1)

    def at(self, i):
        return self.lines[i] if 0 <= i < len(self.lines) else ""

    def value(self, i):
        if constant := re.match(r"ldc\.i[48]\s+(0x[0-9A-Fa-f]+|-?\d+)$", self.at(i)):
            return int(constant[1], 0) % self.modulus
        if field := re.match(r"ldsfld\s+\S+\s+(\S+)$", self.at(i)):
            return self.fields.get(field[1])
        return None

    def fail(self, i, why):
        sys.exit(f"{self.name}, instruction {i} '{self.at(i)}': {why}")

    def compared(self, i):
        """The value the test compares the result of instruction i with."""
        if self.at(i + 2) != "ceq" or not re.match(r"brfalse\s+FAIL", self.at(i + 3)):
            self.fail(i, "the result is not compared as expected")
        return self.value(i + 1)


def vectors(reader, instruction, bits):
    """(a, b, expected) of every use of the instruction in main; expected None is an overflow."""
    overflow = {int("ae" * (bits // 8), 16), int("ee" * (bits // 8), 16)}
    start = next(i for i, line in enumerate(reader.lines) if re.search(r"main\s*\(", line))
    for i in range(start, len(reader.lines)):
        line = reader.lines[i]
        if re.match(r"call\s+(int32|int64)\s", line):
            # The operation sits in a helper: (a, b) returning the result, or (a, b, expected) returning a verdict.
            helper_checks = line.count(",") == 2
            first = i - (3 if helper_checks else 2)
            a, b = reader.value(first), reader.value(first + 1)
            if not helper_checks:
                expected = reader.compared(i)
            elif re.match(r"brfalse\s+FAIL", reader.at(i + 1)):
                expected = reader.value(i - 1)
            else:
                verdict = reader.compared(i) & 0xFFFFFFFF
                if verdict not in (0x11111111, 0xEEEEEEEE):
                    reader.fail(i, f"unknown verdict {verdict:#x}")
                expected = None if verdict == 0xEEEEEEEE else reader.value(i - 1)
            if expected in overflow and instruction.endswith(".ovf"):
                expected = None
        elif re.match(re.escape(instruction) + r"(\s|$)", line):
            a, b = reader.value(i - 2), reader.value(i - 1)
            if a is None or b is None:
                if instruction == "ceq":
                    continue  # compares the result of another operation
                reader.fail(i, "the operands are no constants")
            following = reader.at(i + 1)
            if instruction in OPCODE_SHORT:
                if (reader.name, line) in WITHOUT_RESULT:
                    continue
                if line.split()[1] == "FAIL":
                    expected = 0
                elif re.match(r"br(\.s)?\s+FAIL", following):
                    expected = 1
                else:
                    reader.fail(i, "the branch has no expected direction")
            elif instruction in OPCODE_FE:
                if re.match(r"brtrue\s+FAIL", following):
                    expected = 0
                elif re.match(r"brfalse\s+FAIL", following):
                    expected = 1
                else:
                    reader.fail(i, "the comparison has no expected result")
            else:
                expected = reader.compared(i)
        else:
            continue
        if a is None or b is None:
            reader.fail(i, "the operands are no constants")
        yield a, b, expected


def body(instruction):
    """ldarg.0; ldarg.1; the instruction; ret - a branch returns 1 when it is taken, otherwise 0."""
    if instruction in OPCODE:
        code = [0x02, 0x03, OPCODE[instruction], 0x2A]
    elif instruction in OPCODE_FE:
        code = [0x02, 0x03, 0xFE, OPCODE_FE[instruction], 0x2A]
    else:
        code = [0x02, 0x03, OPCODE_SHORT[instruction], 0x02, 0x16, 0x2A, 0x17, 0x2A]
    return [len(code) << 2 | 2] + code


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    source = pathlib.Path(sys.argv[1])
    head = subprocess.run(["git", "-C", str(source), "rev-parse", "HEAD"], capture_output=True, text=True, check=True).stdout.strip()
    if head != COMMIT:
        sys.exit(f"The checkout is at {head}, expected {COMMIT}.")
    known = {**ARITHMETIC, **CHECKED, **COMPARISON, **BRANCH}
    groups, total = [], 0
    for file in FILES:
        bits = int(file[-1]) * 8
        instruction = known[file.rsplit("_", 1)[0]]
        rows = list(vectors(Reader(source / TESTS / (file + ".il"), bits), instruction, bits))
        total += len(rows)
        result = bits if instruction in OPCODE else 32
        cases = ",\n    ".join(f"({a:#x}, {b:#x}, {'none' if e is None else f'some {e:#x}'})" for a, b, e in rows)
        code = ", ".join(f"0x{b:02X}" for b in body(instruction))
        groups.append(f"def {file} : Vectors where\n  instruction := \"{instruction}\"\n  operands := {bits}\n  result := {result}\n"
                      f"  body := [{code}]\n  cases := [\n    {cases}]\n")
    text = f"""-- Generated by eng/conformance/import.py. Do not edit.
/-!
# Value tables of the IL conformance tests of the .NET runtime

Source: https://github.com/dotnet/runtime, commit {COMMIT}
(v11.0.0), {TESTS}. {total} cases.

The source is licensed to us under the MIT license:

The MIT License (MIT). Copyright (c) .NET Foundation and Contributors. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions: The above copyright notice and this
permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
-/

namespace Selvage.Cil.Conformance

/-- One instruction applied to its two arguments by `body`; `operands` and `result` are widths in
    bits. A case is (first, second, result), with `none` for an overflow exception. -/
structure Vectors where
  instruction : String
  operands : Nat
  result : Nat
  body : List Nat
  cases : List (Nat × Nat × Option Nat)

{chr(10).join(groups)}
def all : List Vectors := [{", ".join(FILES)}]

end Selvage.Cil.Conformance
"""
    TARGET.write_text(text, encoding="utf-8", newline="\n")
    print(f"{total} cases of {len(FILES)} files written to {TARGET}")


main()
