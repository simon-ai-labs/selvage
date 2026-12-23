#!/usr/bin/env python3
"""Imports the value tables of the IL tests of dotnet/runtime for the self-test of the CIL model.

    python eng/conformance/import.py <checkout of dotnet/runtime at COMMIT>

Writes proofs/Selvage/Cil/ConformanceData.lean and, for the instructions that only the model of programs knows
(unsigned numbers, division, shifts and conversions), proofs/Selvage/Program/ConformanceData.lean. The IL tests are text; this script reads the operands
and the expected result of every operation out of them. It does not decide whether they are right:
the unit test ConformanceTests runs the same bytes with the same operands on the .NET runtime, and
Conformance.lean next to each table runs them in the model.
"""
import pathlib
import re
import subprocess
import sys

COMMIT = "deae2e32bf0e018e09d64597b7c59b62b73bb3ce"  # tag v11.0.0
TESTS = "src/tests/JIT/IL_Conformance/Old/Conformance_Base"
PROOFS = pathlib.Path(__file__).resolve().parents[2] / "proofs/Selvage"
TARGET = PROOFS / "Cil/ConformanceData.lean"
NUMBERS = PROOFS / "Program/ConformanceData.lean"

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

# The instructions only the model of programs knows. File -> width of the operands and of the result, instruction.
OPCODE_NUMBERS = {"add.ovf.un": [0xD7], "sub.ovf.un": [0xDB], "mul.ovf.un": [0xD9], "div": [0x5B], "div.un": [0x5C], "rem": [0x5D], "rem.un": [0x5E],
                  "shl": [0x62], "shr": [0x63], "shr.un": [0x64], "neg": [0x65], "not": [0x66], "cgt.un": [0xFE, 0x03], "clt.un": [0xFE, 0x05],
                  "conv.ovf.i1": [0xB3], "conv.ovf.u1": [0xB4], "conv.ovf.i2": [0xB5], "conv.ovf.u2": [0xB6], "conv.ovf.i4": [0xB7], "conv.ovf.u4": [0xB8],
                  "conv.ovf.i8": [0xB9], "conv.ovf.u8": [0xBA], "conv.ovf.i1.un": [0x82], "conv.ovf.i2.un": [0x83], "conv.ovf.i4.un": [0x84],
                  "conv.ovf.i8.un": [0x85], "conv.ovf.u1.un": [0x86], "conv.ovf.u2.un": [0x87], "conv.ovf.u4.un": [0x88], "conv.ovf.u8.un": [0x89]}
OPCODE_BRANCH = {"bge.un": 0x34, "bgt.un": 0x35, "ble.un": 0x36, "blt.un": 0x37}
UNARY = ("neg", "not", "conv.")
NUMBER_FILES = {f"{name}{size}": instruction for name, instruction in {
    "add_ovf_u": "add.ovf.un", "sub_ovf_u": "sub.ovf.un", "mul_ovf_u": "mul.ovf.un", "div_i": "div", "div_u": "div.un", "rem_i": "rem", "rem_u": "rem.un",
    "shl_u": "shl", "shr_i": "shr", "shr_u": "shr.un", "neg_i": "neg", "not_u": "not", "cgt_u": "cgt.un", "clt_u": "clt.un",
    "bge_un_i": "bge.un", "bgt_u": "bgt.un", "ble_u": "ble.un", "blt_u": "blt.un"}.items() for size in "48"}
CONVERSION_FILES = ["i4_i1", "i4_i2", "i4_u4", "u4_u1", "u4_u2", "u4_i4", "i8_i4", "i8_u8", "u8_u4", "u8_i8"]
# What the helpers of div and rem return for the exception they caught.
CAUGHT = {0xAE: ".overflow", 0xDB0E: ".divideByZero"}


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
            return int(constant[1], 0) % (1 << 32 if self.at(i).startswith("ldc.i4") else self.modulus)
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


def number_vectors(reader, instruction):
    """(instruction, a, b, expected) of every use in main; b is None for an instruction with one operand."""
    start = next(i for i, line in enumerate(reader.lines) if re.search(r"main\s*\(", line))
    for i in range(start, len(reader.lines)):
        line = reader.lines[i]
        used, one = instruction, instruction.startswith(UNARY)
        if helper := re.match(r"call\s+int(?:32|64)\s+\S+::(\w+)\(([^)]*)\)$", line):
            if reader.at(i + 1) == "pop":
                continue  # a shift by more than the width, which the specification leaves open
            used += ".un" if helper[1] == "conv_un" else ""
            given = helper[2].count(",") + 1
            told = given > (1 if one else 2)
            operands = [reader.value(i - given + k) for k in range(1 if one else 2)]
            if told and re.match(r"brfalse\s+FAIL", reader.at(i + 1)):
                expected = reader.value(i - 1)
                if used.endswith(".ovf.un") and expected in (0xEEEEEEEE, 0xEEEEEEEEEEEEEEEE):
                    expected = ".overflow"
            elif told:
                verdict = reader.compared(i)
                if verdict not in (0x11111111, 0xEEEEEEEE):
                    reader.fail(i, f"unknown verdict {verdict:#x}")
                expected = ".overflow" if verdict == 0xEEEEEEEE else reader.value(i - 1)
            else:
                expected = reader.compared(i)
                if used.startswith(("div", "rem")):
                    expected = CAUGHT.get(expected, expected)
                elif expected in (0xAEAEAEAE, 0xAEAEAEAEAEAEAEAE):
                    expected = ".overflow"
        elif re.match(re.escape(instruction) + r"(\s|$)", line):
            operands = [reader.value(i - 1)] if one else [reader.value(i - 2), reader.value(i - 1)]
            following = reader.at(i + 1)
            if instruction in OPCODE_BRANCH:
                expected = 0 if line.split()[1] == "FAIL" else 1 if re.match(r"br(\.s)?\s+FAIL", following) else None
            elif instruction in ("cgt.un", "clt.un"):
                expected = 0 if re.match(r"brtrue\s+FAIL", following) else 1 if re.match(r"brfalse\s+FAIL", following) else None
            else:
                expected = reader.compared(i)
        else:
            continue
        if None in operands or expected is None:
            reader.fail(i, "the operands or the result are no constants")
        yield used, operands[0], None if one else operands[1], expected


def numbers(source):
    """The tables of the model of programs."""
    groups, names, total = [], [], 0
    files = {**NUMBER_FILES, **{f"conv_ovf_{name}": f"conv.ovf.{name[3:]}" for name in CONVERSION_FILES}}
    for file, instruction in files.items():
        reader = Reader(source / TESTS / (file + ".il"), int(re.search(r"[iu]([48])", file)[1]) * 8)
        rows = {}
        for used, a, b, expected in number_vectors(reader, instruction):
            rows.setdefault(used, []).append((a, b, expected))
        for used, cases in rows.items():
            first = int(re.search(r"[iu]([48])", file)[1]) * 8
            second = 0 if used.startswith(UNARY) else 32 if used.startswith("sh") else first
            result = (64 if "8" in used else 32) if used.startswith("conv.") else first if used in OPCODE_NUMBERS and not used.startswith("c") else 32
            code = [0x02] + ([0x03] if second else [])
            code += [OPCODE_BRANCH[used], 0x02, 0x16, 0x2A, 0x17, 0x2A] if used in OPCODE_BRANCH else OPCODE_NUMBERS[used] + [0x2A]
            code = [len(code) << 2 | 2] + code
            name = file + ("_un" if used != instruction else "")
            listed = ",\n    ".join(f"({a:#x}, {b or 0:#x}, {e if isinstance(e, str) else f'.value {e:#x}'})" for a, b, e in cases)
            groups.append(f"def {name} : Numbers where\n  instruction := \"{used}\"\n  first := {first}\n  second := {second}\n  result := {result}\n"
                          f"  body := [{', '.join(f'0x{b:02X}' for b in code)}]\n  cases := [\n    {listed}]\n")
            names.append(name)
            total += len(cases)
    NUMBERS.write_text(f"""-- Generated by eng/conformance/import.py. Do not edit.
/-!
# Value tables of the IL conformance tests of the .NET runtime: unsigned numbers, division, shifts, conversions

{origin(total)}
-/

namespace Selvage.Program.Conformance

inductive Expected where
  | value (bits : Nat)
  | overflow
  | divideByZero

/-- One instruction applied to its arguments by `body`. `first`, `second` and `result` are widths in bits; `second` is 0
    for an instruction with one operand. A case is (first, second, how it ends). -/
structure Numbers where
  instruction : String
  first : Nat
  second : Nat
  result : Nat
  body : List Nat
  cases : List (Nat × Nat × Expected)

{chr(10).join(groups)}
def all : List Numbers := [{", ".join(names)}]

end Selvage.Program.Conformance
""", encoding="utf-8", newline="\n")
    print(f"{total} cases of {len(names)} tables written to {NUMBERS}")


def origin(total):
    return f"""Source: https://github.com/dotnet/runtime, commit {COMMIT}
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
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."""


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

{origin(total)}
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
    numbers(source)


main()
