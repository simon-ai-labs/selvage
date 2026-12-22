#!/usr/bin/env python3
"""Generates whole programs for the self-test of the CIL model.

    python eng/conformance/programs.py

Writes proofs/Selvage/Cil/ConformancePrograms.lean. The programs are random but the same in every run
(fixed seed). Three implementations have to agree on them: the interpreter in this script, which
records the result and is written after ECMA-335 and not after the Lean source, the model
(proofs/Selvage/Cil/ConformanceRuns.lean), and for the valid programs the .NET runtime
(ConformanceTests).

`valid` holds programs a compiler could emit: nested arithmetic, comparisons, branches in both
directions, early returns, mixed parameter types, boundary values. `damaged` holds such programs
with a stack limit that is too small or with changed, removed or added bytes; the model has to end
exactly where the interpreter ends, and to call a program valid exactly when `well_formed` does. Some
stay valid; those have to run on the runtime as well. `rejected` holds the damaged bodies that are no method of the profile.
"""
import pathlib
import random

TARGET = pathlib.Path(__file__).resolve().parents[2] / "proofs/Selvage/Cil/ConformancePrograms.lean"
SEED, VALID, DAMAGED, REJECTED, FUEL = 335, 160, 240, 80, 200

BINARY = {0x58: "add", 0x59: "sub", 0x5A: "mul", 0x5F: "and", 0x60: "or", 0x61: "xor", 0xD6: "add.ovf", 0xD8: "mul.ovf", 0xDA: "sub.ovf"}
COMPARE = {0x01: "eq", 0x02: "gt", 0x04: "lt"}
BRANCH = ["br", "false", "true", "eq", "ge", "gt", "le", "lt", "ne"]  # 0x2B.. short, 0x38.. long


def signed(value, width):
    return value - (1 << width) if value >> (width - 1) else value


def holds(relation, a, b):
    return {"eq": a == b, "ne": a != b, "lt": a < b, "le": a <= b, "gt": a > b, "ge": a >= b}[relation]


# --- Interpreter -------------------------------------------------------------------------------

def parse(body):
    """(maxStack, {offset: (operation, operand, next)}) or None for a body outside the profile."""
    if not body:
        return None
    if body[0] & 3 == 2:
        limit, il = 8, body[1:]
        if len(il) != body[0] >> 2:
            return None
    elif body[0] & 3 == 3 and len(body) >= 12:
        il = body[12:]
        limit = int.from_bytes(body[2:4], "little")
        if body[1] >> 4 != 3 or body[0] & 0x0C or any(body[8:12]) or int.from_bytes(body[4:8], "little") != len(il):
            return None
    else:
        return None
    code, at = {}, 0
    while at < len(il):
        op, start = il[at], at
        at += 1

        def operand(size, sign):
            nonlocal at
            raw = il[at:at + size]
            at += size
            return int.from_bytes(raw, "little", signed=sign) if len(raw) == size else None

        if op == 0x00:
            entry = ("nop", 0)
        elif 0x02 <= op <= 0x05:
            entry = ("ldarg", op - 0x02)
        elif op == 0x0E:
            entry = ("ldarg", operand(1, False))
        elif 0x15 <= op <= 0x1E:
            entry = ("i4", op - 0x16)
        elif op == 0x1F:
            entry = ("i4", operand(1, True))
        elif op == 0x20:
            entry = ("i4", operand(4, True))
        elif op == 0x21:
            entry = ("i8", operand(8, True))
        elif op in (0x25, 0x26, 0x2A, 0x6A):
            entry = ({0x25: "dup", 0x26: "pop", 0x2A: "ret", 0x6A: "conv"}[op], 0)
        elif 0x2B <= op <= 0x33 or 0x38 <= op <= 0x40:
            short = op < 0x38
            delta = operand(1 if short else 4, True)
            if delta is None or at + delta < 0:
                return None
            entry = ("br." + BRANCH[op - (0x2B if short else 0x38)], at + delta)
        elif op in BINARY:
            entry = ("binary", BINARY[op])
        elif op == 0xFE:
            second = operand(1, False)
            if second not in COMPARE:
                return None
            entry = ("compare", COMPARE[second])
        else:
            return None
        if entry[1] is None:
            return None
        code[start] = (*entry, at)
    return limit, code


def execute(limit, code, arguments, fuel=FUEL):
    """The result of a run: ('i32', bits), ('i64', bits), 'threw', 'stuck' or 'running'."""
    stack, at = [], 0
    for _ in range(fuel):
        if at not in code:
            return "stuck"
        op, operand, following = code[at]
        need = {"dup": 1, "pop": 1, "conv": 1, "br.false": 1, "br.true": 1, "binary": 2, "compare": 2}.get(op, 2 if op.startswith("br.") and op != "br.br" else 0)
        if op == "ret":
            return ("i32" if stack[0][0] == 32 else "i64", stack[0][1]) if len(stack) == 1 else "stuck"
        if len(stack) < need or op == "ldarg" and operand >= len(arguments):
            return "stuck"
        taken = stack[len(stack) - need:]
        del stack[len(stack) - need:]
        if need == 2 and taken[0][0] != taken[1][0]:
            return "stuck"
        if op == "ldarg":
            stack.append(arguments[operand])
        elif op in ("i4", "i8"):
            width = 32 if op == "i4" else 64
            stack.append((width, operand % (1 << width)))
        elif op == "dup":
            stack += [taken[0], taken[0]]
        elif op == "conv":
            stack.append((64, signed(taken[0][1], taken[0][0]) % (1 << 64)))
        elif op == "binary":
            width, (x, y) = taken[0][0], (signed(v, w) for w, v in taken)
            exact = {"add": x + y, "sub": x - y, "mul": x * y, "and": x & y, "or": x | y, "xor": x ^ y}[operand.removesuffix(".ovf")]
            if operand.endswith(".ovf") and exact != signed(exact % (1 << width), width):
                return "threw"
            stack.append((width, exact % (1 << width)))
        elif op == "compare":
            stack.append((32, int(holds(operand, *(signed(v, w) for w, v in taken)))))
        elif op.startswith("br."):
            kind = op[3:]
            jumps = (True if kind == "br" else (taken[0][1] == 0) == (kind == "false") if need == 1
                     else holds(kind, *(signed(v, w) for w, v in taken)))
            following = operand if jumps else following
        if len(stack) > limit:
            return "stuck"
        at = following
    return "running"


def well_formed(limit, code, parameters, result):
    """Whether every path is valid code. Follows each pair of offset and stack instead of one shape per offset."""
    seen, work = {}, [(0, ())]
    while work:
        at, stack = work.pop()
        if stack in seen.setdefault(at, set()):
            continue
        seen[at].add(stack)
        if len(seen[at]) > 1 or at not in code or len(stack) > limit:
            return False
        op, operand, following = code[at]
        if op == "ret":
            if stack != (result,):
                return False
        elif op == "ldarg":
            if operand >= len(parameters):
                return False
            work.append((following, (*stack, parameters[operand])))
        elif op in ("i4", "i8"):
            work.append((following, (*stack, 32 if op == "i4" else 64)))
        elif op in ("nop", "br.br"):
            work.append((following if op == "nop" else operand, stack))
        elif not stack:
            return False
        elif op in ("dup", "pop", "conv"):
            work.append((following, {"dup": (*stack, stack[-1]), "pop": stack[:-1], "conv": (*stack[:-1], 64)}[op]))
        elif op in ("br.false", "br.true"):
            work += [(operand, stack[:-1]), (following, stack[:-1])]
        elif len(stack) < 2 or stack[-1] != stack[-2]:
            return False
        elif op.startswith("br."):
            work += [(operand, stack[:-2]), (following, stack[:-2])]
        else:
            work.append((following, (*stack[:-2], 32 if op == "compare" else stack[-1])))
    return True


# --- Generator ---------------------------------------------------------------------------------

class Writer:
    """Random well-typed code. Items are bytes, (branch, label, long) or a label."""

    def __init__(self, rng, parameters, result):
        self.rng, self.parameters, self.result = rng, parameters, result
        self.items, self.labels = [], 0
        self.depth = self.highest = 0

    def emit(self, code, change):
        self.items.append(bytes(code))
        self.depth += change
        self.highest = max(self.highest, self.depth)

    def label(self):
        self.labels += 1
        return self.labels

    def branch(self, kind, label, taken):
        self.items.append((kind, label, self.rng.random() < 0.3))
        self.depth -= taken

    def constant(self, width):
        value = self.rng.choice(boundary(width) + [self.rng.randrange(1 << width)])
        number = signed(value, width)
        if width == 64:
            self.emit([0x21, *value.to_bytes(8, "little")], 1)
        elif -1 <= number <= 8 and self.rng.random() < 0.7:
            self.emit([0x16 + number], 1)
        elif -128 <= number <= 127 and self.rng.random() < 0.7:
            self.emit([0x1F, value & 0xFF], 1)
        else:
            self.emit([0x20, *value.to_bytes(4, "little")], 1)

    def leaf(self, width):
        fitting = [i for i, w in enumerate(self.parameters) if w == width]
        if fitting and self.rng.random() < 0.75:
            index = self.rng.choice(fitting)
            self.emit([0x02 + index] if index < 4 and self.rng.random() < 0.8 else [0x0E, index], 1)
        else:
            self.constant(width)

    def condition(self, size):
        """Leaves nothing on the stack but the operands of the branch it returns."""
        width = self.rng.choice([32, 64])
        self.value(width, size)
        if self.rng.random() < 0.3:
            return self.rng.choice(["true", "false"]), 1
        self.value(width, size)
        return self.rng.choice(BRANCH[3:]), 2

    def value(self, width, size):
        """Code that leaves one value of the width on the stack."""
        rng, before = self.rng, self.depth
        kind = rng.choice(["leaf", "binary", "binary", "binary", "choice", "choice", "convert", "compare", "dup", "drop"]) if size else "leaf"
        size -= 1
        if kind == "binary":
            self.value(width, size)
            self.value(width, size)
            self.emit([rng.choice(list(BINARY))], -1)
        elif kind == "compare" and width == 32:
            other = rng.choice([32, 64])
            self.value(other, size)
            self.value(other, size)
            self.emit([0xFE, rng.choice(list(COMPARE))], -1)
        elif kind == "convert" and width == 64:
            self.value(rng.choice([32, 32, 64]), size)
            self.emit([0x6A], 0)
        elif kind == "dup":
            self.value(width, size)
            self.emit([0x25], 1)
            self.emit([rng.choice(list(BINARY))], -1)
        elif kind == "drop":
            self.value(width, size)
            self.value(rng.choice([32, 64]), size)
            self.emit([0x26], -1)
            self.emit([0x00], 0)
        elif kind == "choice":
            self.choice(width, size, before)
        else:
            self.leaf(width)
        assert self.depth == before + 1

    def choice(self, width, size, before):
        whenever, end = self.label(), self.label()
        # A block behind an unconditional branch that only a later branch reaches has to start with an empty
        # stack (ECMA-335 III.1.7.5), so the backward form is used only there.
        if before == 0 and self.rng.random() < 0.4:
            test = self.label()
            self.branch("br", test, 0)
            self.items.append(whenever)
            self.value(width, size)
            self.branch("br", end, 0)
            self.depth = before
            self.items.append(test)
            kind, _ = self.condition(size)
            self.branch(kind, whenever, 0)
            self.depth = before
            self.value(width, size)
        else:
            kind, taken = self.condition(size)
            self.branch(kind, whenever, taken)
            if before == 0 and self.rng.random() < 0.4:
                self.value(self.result, size)
                self.emit([0x2A], -1)
            else:
                self.value(width, size)
                self.branch("br", end, 0)
            self.depth = before
            self.items.append(whenever)
            self.value(width, size)
        self.items.append(end)

    def assemble(self):
        def length(item):
            return len(item) if isinstance(item, bytes) else 0 if isinstance(item, int) else 5 if item[2] else 2
        while True:
            at, places = 0, {}
            for item in self.items:
                if isinstance(item, int):
                    places[item] = at
                at += length(item)
            at, il, again = 0, b"", False
            for i, item in enumerate(self.items):
                at += length(item)
                if isinstance(item, bytes):
                    il += item
                elif not isinstance(item, int):
                    kind, label, far = item
                    delta = places[label] - at
                    if not far and not -128 <= delta <= 127:
                        self.items[i], again = (kind, label, True), True
                    elif far:
                        il += bytes([0x38 + BRANCH.index(kind)]) + delta.to_bytes(4, "little", signed=True)
                    else:
                        il += bytes([0x2B + BRANCH.index(kind)]) + delta.to_bytes(1, "little", signed=True)
            if not again:
                return il


def boundary(width):
    top = 1 << (width - 1)
    return [0, 1, 2, top - 1, top, top + 1, 2 * top - 1, 2 * top - 2] + ([1 << 31, (1 << 32) - 1, 1 << 32] if width == 64 else [])


def header(il, limit, rng):
    if len(il) < 64 and limit <= 8 and rng.random() < 0.5:
        return bytes([len(il) << 2 | 2]) + il
    return bytes([rng.choice([0x03, 0x13]), 0x30]) + limit.to_bytes(2, "little") + len(il).to_bytes(4, "little") + bytes(4) + il


def program(rng):
    while True:
        parameters = [rng.choice([32, 64]) for _ in range(rng.randint(1, 6))]
        result = rng.choice([32, 64])
        writer = Writer(rng, parameters, result)
        writer.value(result, rng.randint(1, 4))
        writer.emit([0x2A], -1)
        il = writer.assemble()
        if len(il) <= 160:
            return parameters, result, header(il, writer.highest, rng), writer.highest


def arguments(rng, parameters, count):
    return [[(w, rng.choice(boundary(w) + [rng.randrange(1 << w)] * 3)) for w in parameters] for _ in range(count)]


def damage(rng, body, highest):
    body, start = bytearray(body), 1 if body[0] & 3 == 2 else 12
    kind = rng.choice(["limit", "change", "change", "remove", "add", "any"])
    at = rng.randrange(start, len(body))
    known = [0x00, 0x02, 0x03, 0x05, 0x16, 0x17, 0x25, 0x26, 0x2A, 0x6A, *BINARY]
    if kind == "limit" and start == 12:
        body[2:4] = rng.randrange(highest).to_bytes(2, "little")
    elif kind == "change":
        body[at] = rng.choice(known)
    elif kind == "any":
        body[rng.randrange(len(body))] = rng.randrange(256)
    elif kind == "remove":
        del body[at]
    else:
        body.insert(at, rng.choice(known))
    if kind in ("remove", "add") and rng.random() < 0.8:  # otherwise the size in the header is wrong
        size = len(body) - start
        if start == 1 and size < 64:
            body[0] = size << 2 | 2
        elif start == 12:
            body[4:8] = size.to_bytes(4, "little")
    return bytes(body)


# --- Output ------------------------------------------------------------------------------------

def numbers(values):
    return "[" + ", ".join(values) + "]"


def lean(parameters, returns, body, valid, cases):
    def outcome(result):
        return "." + result if isinstance(result, str) else f".{result[0]} {result[1]:#x}"
    rows = ", ".join(f"({numbers(f'{v:#x}' for _, v in a)}, {outcome(r)})" for a, r in cases)
    return f"  ⟨{numbers(str(p) for p in parameters)}, {returns}, {numbers(f'0x{b:02X}' for b in body)}, {str(valid).lower()},\n    [{rows}]⟩"


def table(name, kind, rows):
    """One list in parts of 20 entries; Lean does not read a longer literal within its recursion depth."""
    parts = [rows[i:i + 20] for i in range(0, len(rows), 20)]
    text = "".join(f"def {name}{i} : List {kind} := [\n" + ",\n".join(part) + "]\n\n" for i, part in enumerate(parts))
    return text + f"def {name} : List {kind} := " + " ++ ".join(f"{name}{i}" for i in range(len(parts))) + "\n"


def main():
    rng = random.Random(SEED)
    valid, damaged, rejected = [], [], []
    while len(valid) < VALID:
        parameters, result, body, _ = program(rng)
        cases = [(a, execute(*parse(body), a)) for a in arguments(rng, parameters, 8)]
        assert all(r == "threw" or r[0] == f"i{result}" for _, r in cases), cases
        method = parse(body)
        assert well_formed(*method, parameters, result), body.hex()
        valid.append((parameters, result, body, True, cases))
    while len(damaged) < DAMAGED or len(rejected) < REJECTED:
        parameters, result, body, highest = program(rng)
        changed = damage(rng, body, highest)
        method = parse(changed)
        if method is None:
            rejected.append(changed)
            continue
        cases = [(a, execute(*method, a)) for a in arguments(rng, parameters, 4)]
        sound = well_formed(*method, parameters, result)
        assert not sound or all(r != "stuck" for _, r in cases), changed.hex()
        damaged.append((parameters, result, changed, sound, cases))
    damaged, rejected = damaged[:DAMAGED], rejected[:REJECTED]
    total = [sum(len(p[-1]) for p in group) for group in (valid, damaged)]
    counts = {k: sum((r if isinstance(r, str) else "returned") == k for g in (valid, damaged) for p in g for _, r in p[-1])
              for k in ("returned", "threw", "stuck", "running")}
    text = f"""-- Generated by eng/conformance/programs.py. Do not edit.
/-!
# Whole programs for the self-test of the CIL model

{VALID} valid programs with {total[0]} runs, {DAMAGED} damaged ones with {total[1]} runs
(of them {sum(p[3] for p in damaged)} are still valid code), {REJECTED} bodies that are no method of the
profile. Of the runs {counts['returned']} return, {counts['threw']} throw, {counts['stuck']} get stuck and {counts['running']} do not end within {FUEL} steps.
-/

namespace Selvage.Cil.Conformance

inductive Outcome where
  | i32 (bits : Nat)
  | i64 (bits : Nat)
  | threw
  | stuck
  | running

/-- A body with the widths of its parameters and its result, and whether every path of it is valid code; a case
    is the arguments and how the run ends. -/
structure Program where
  parameters : List Nat
  returns : Nat
  body : List Nat
  valid : Bool
  cases : List (List Nat × Outcome)

def fuel : Nat := {FUEL}

{table('valid', 'Program', [lean(*p) for p in valid])}
{table('damaged', 'Program', [lean(*p) for p in damaged])}
{table('rejected', '(List Nat)', ['  ' + numbers(f'0x{b:02X}' for b in body) for body in rejected])}
end Selvage.Cil.Conformance
"""
    TARGET.write_text(text, encoding="utf-8", newline="\n")
    print(f"{total} runs, {counts}, written to {TARGET}")


main()
