#!/usr/bin/env python3
"""Reference model for approval and sending (LS-31, LS-34, sections 20 to 22 of the implementation plan).

The model is explored exhaustively from the initial state. A breadth-first search stores a
shortest event sequence for every violated rule. Six built-in broken variants must be
detected. In addition, the separately formulated integer function `decide_int` is compared
with the model on all edges and checked on selected invalid inputs.

    python3 reference/check_workflow.py --check    compare with expected.json and the corpus
    python3 reference/check_workflow.py --write    rewrite expected.json and the corpus

Scope: the finite search checks this small Python model. It yields no
Lean proofs and no C# runtime results; those are produced in proofs/ and tests/.
"""
from __future__ import annotations

import argparse
import json
import sys
from collections import deque
from pathlib import Path
from typing import NamedTuple, Optional

ACTIONS = ["approve_A", "approve_B", "edit", "cancel", "send", "send_other"]
OPEN, SENT, CANCELLED = 0, 1, 2
RULES = ["F01", "F02", "F03", "F04", "F05", "F06", "F07"]
VARIANTS = {
    "M1": "Old approval stays in effect",
    "M2": "Self-approval suffices",
    "M3": "Foreign tenant is accepted",
    "M4": "Double send",
    "M5": "Every send is blocked",
    "M6": "Send after cancellation",
}
# Rules that the implementation plan assigns to the respective variant.
PLANNED = {"M1": ["F01"], "M2": ["F02"], "M3": ["F03"], "M4": ["F04"], "M5": ["F05"], "M6": ["F04", "F07"]}


class State(NamedTuple):
    """State of the implementation: version 1 or 2, approval flag, phase."""

    version: int
    approved: bool
    phase: int


class Ghost(NamedTuple):
    """Recorded facts known only to the check: who approved which revision."""

    approved_revision: Optional[int]
    approver: Optional[str]
    emitted: int


INIT = State(1, False, OPEN)
INIT_GHOST = Ghost(None, None, 0)


def step(state: State, action: str, variant: Optional[str] = None) -> tuple[State, int]:
    """Transition function. Returns successor state and send intent (0 = none)."""
    v, a, p = state
    if p != OPEN:
        if variant == "M4" and p == SENT and action == "send":
            return state, v
        if variant == "M6" and p == CANCELLED and a and action == "send":
            return State(v, a, SENT), v
        return state, 0
    if action == "approve_A":
        return (State(v, True, p), 0) if variant == "M2" else (state, 0)
    if action == "approve_B":
        return State(v, True, p), 0
    if action == "edit":
        if v == 1:
            return State(2, a if variant == "M1" else False, p), 0
        return state, 0
    if action == "cancel":
        return State(v, a, CANCELLED), 0
    if action == "send" or (action == "send_other" and variant == "M3"):
        if variant == "M5":
            return state, 0
        return (State(v, a, SENT), v) if a else (state, 0)
    return state, 0


def advance_ghost(ghost: Ghost, pre: State, action: str, post: State, emitted: int) -> Ghost:
    revision, approver, count = ghost
    if pre.phase == OPEN:
        if action == "approve_B":
            revision, approver = pre.version, "B"
        elif action == "approve_A" and post.approved and not pre.approved:
            revision, approver = pre.version, "A"
        elif action == "edit" and not post.approved:
            revision, approver = None, None
    # The counter saturates at 2: for the rules only "none", "one" or "more than one" matters.
    return Ghost(revision, approver, min(2, count + (1 if emitted else 0)))


def violations(pre: State, ghost: Ghost, action: str, post: State, emitted: int) -> list[str]:
    """The seven rules as statements about a transition."""
    found = []
    approved_now = ghost.approver == "B" and ghost.approved_revision == pre.version
    allowed = action == "send" and pre.phase == OPEN and approved_now
    if emitted and not (emitted == pre.version and ghost.approved_revision == emitted):
        found.append("F01")
    if emitted and ghost.approver != "B":
        found.append("F02")
    if emitted and action != "send":
        found.append("F03")
    if emitted and not (pre.phase == OPEN and post.phase == SENT and ghost.emitted == 0):
        found.append("F04")
    if allowed and not (emitted == pre.version and post == State(pre.version, pre.approved, SENT)):
        found.append("F05")
    if action in ("send", "send_other") and not allowed and (post != pre or emitted):
        found.append("F06")
    if pre.phase != OPEN and (post != pre or emitted):
        found.append("F07")
    return found


def explore(variant: Optional[str] = None) -> dict:
    """Breadth-first search over state and recorded facts."""
    start = (INIT, INIT_GHOST)
    queue = deque([start])
    trace: dict = {start: []}
    states, edges, first = {INIT}, {}, {}
    while queue:
        node = queue.popleft()
        state, ghost = node
        for action in ACTIONS:
            post, emitted = step(state, action, variant)
            edges[(state, action)] = (post, emitted)
            path = trace[node] + [action]
            for rule in violations(state, ghost, action, post, emitted):
                first.setdefault(rule, path)
            successor = (post, advance_ghost(ghost, state, action, post, emitted))
            states.add(post)
            if successor not in trace:
                trace[successor] = path
                queue.append(successor)
    return {"states": states, "edges": edges, "violations": first}


def encode(state: State) -> int:
    return (state.version - 1) + 2 * (1 if state.approved else 0) + 4 * state.phase


def decide_int(state: int, action: int) -> int:
    """The decision as an integer function, formulated independently of the model.

    state = v + 2 * a + 4 * p, action = 0..5, output = next + 16 * emittedVersion, error = -1.
    """
    if state < 0 or state > 11 or action < 0 or action > 5:
        return -1
    if state in (4, 5):
        return -1
    if state >= 4:
        return state
    if action == 1:
        return state + 2 if state < 2 else state
    if action == 2:
        return 1 if state in (0, 2) else state
    if action == 3:
        return state + 8
    if action == 4:
        return state + 4 + 16 * (state - 1) if state >= 2 else state
    return state


INT_MIN, INT_MAX = -(2**31), 2**31 - 1
VALID_STATES = [0, 1, 2, 3, 6, 7, 8, 9, 10, 11]
INVALID_INPUTS = (
    [(s, a) for s in (INT_MIN, -1, 4, 5, 12, 16, INT_MAX) for a in range(6)]
    + [(s, a) for s in VALID_STATES for a in (-1, 6, INT_MAX)]
    + [(4, -1), (5, 6), (12, 6), (-1, -1)]
)


def build() -> tuple[dict, dict]:
    base = explore()
    problems = []
    if base["violations"]:
        problems.append(f"The fault-free model violates {sorted(base['violations'])}")
    edges = []
    for (state, action), (post, emitted) in sorted(base["edges"].items(), key=lambda e: (encode(e[0][0]), ACTIONS.index(e[0][1]))):
        expected = encode(post) + 16 * emitted
        actual = decide_int(encode(state), ACTIONS.index(action))
        if actual != expected:
            problems.append(f"decide_int({encode(state)}, {ACTIONS.index(action)}) = {actual}, model: {expected}")
        edges.append({"state": encode(state), "action": ACTIONS.index(action), "name": action,
                      "next": encode(post), "emitted": emitted, "output": expected})
    for state, action in INVALID_INPUTS:
        if decide_int(state, action) != -1:
            problems.append(f"decide_int({state}, {action}) accepts an invalid input")
    if sorted(encode(s) for s in base["states"]) != VALID_STATES:
        problems.append("The reachable states are not exactly the ten admissible encodings")
    sends = [e for e in edges if e["name"] in ("send", "send_other")]
    variants = {}
    for name, title in VARIANTS.items():
        found = explore(name)["violations"]
        if not all(rule in found for rule in PLANNED[name]):
            problems.append(f"Variant {name} is not detected at {PLANNED[name]}")
        variants[name] = {
            "title": title,
            "planned": PLANNED[name],
            "violated": sorted(found),
            "shortest": {rule: found[rule] for rule in sorted(found)},
        }
    expected = {
        "schema": "selvage.filing-reference/1",
        "states": len(base["states"]),
        "edges": len(edges),
        "sendEdges": sum(1 for e in edges if e["emitted"]),
        "rejectedSends": sum(1 for e in sends if not e["emitted"]),
        "otherEdges": len(edges) - len(sends),
        "invalidInputs": len(INVALID_INPUTS),
        "variantsDetected": sum(1 for v in variants.values() if all(r in v["violated"] for r in v["planned"])),
        "variants": variants,
        "problems": problems,
    }
    corpus = {
        "schema": "selvage.filing-corpus/1",
        "edges": edges,
        "invalid": [{"state": s, "action": a, "output": -1} for s, a in INVALID_INPUTS],
    }
    return expected, corpus


def dump(value: dict) -> str:
    return json.dumps(value, indent=2, ensure_ascii=False) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--check", action="store_true", help="compare with expected.json and the corpus")
    group.add_argument("--write", action="store_true", help="rewrite expected.json and the corpus")
    args = parser.parse_args()
    here = Path(__file__).resolve().parent
    expected_path = here / "expected.json"
    corpus_path = here.parent / "tests" / "Filing" / "Corpus" / "edges.json"
    expected, corpus = build()
    for problem in expected["problems"]:
        print("ERROR:", problem)
    if args.write:
        expected_path.write_text(dump(expected), encoding="utf-8", newline="\n")
        corpus_path.parent.mkdir(parents=True, exist_ok=True)
        corpus_path.write_text(dump(corpus), encoding="utf-8", newline="\n")
        print(f"written: {expected_path.name}, {corpus_path.relative_to(here.parent).as_posix()}")
        return 1 if expected["problems"] else 0
    ok = not expected["problems"]
    for path, value in ((expected_path, expected), (corpus_path, corpus)):
        if not path.exists() or json.loads(path.read_text(encoding="utf-8")) != value:
            print(f"MISMATCH: {path.name} does not match the model")
            ok = False
    print(f"{expected['states']} reachable states, {expected['edges']} transitions, "
          f"{expected['sendEdges']} send edges, {expected['rejectedSends']} rejected send attempts, "
          f"{expected['invalidInputs']} invalid inputs, "
          f"{expected['variantsDetected']} / {len(VARIANTS)} broken variants detected")
    print("Check passed." if ok else "Check FAILED.")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
