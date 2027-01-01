# ADR-72. A rule that is too large, and a tool that failed

Accepted for 1.7.0. Part of [issue 575](https://github.com/simon-ai-labs/selvage/issues/575).

A rule can be too large for the prover. Then it is open (`SEL3002`, *Unknown*), says so, and `selvage.config` may let a build go on with a warning. A tool that failed says nothing about the rule: `SEL4010`,
*Error*, which always stops the build. Both end without a proof, so a confusion proves nothing wrong, but it hides a failure in one direction and blames the tool in the other.

## What was tried

With the real prover, Lean 4.37.1 on Linux x64, 4 cores and 15 GB, one generated method for each row, before this decision:

| Rule | What Lean or Selvage did | Result |
|---|---|---|
| clause with 300 operands, 250 clauses, text of 7,000 characters | `maximum recursion depth has been reached` | `SEL3002` |
| text of 2,000,000 characters, proof file of 50 MB | `maximum number of heartbeats` | `SEL3002` |
| 90 `if` inside each other, 400 methods that call each other, 400 `if` in a row | `(kernel) excessive memory consumption detected` | `SEL3002` |
| 1,000 `if` inside each other, `switch` with 3,000 cases | more than 512 paths, Lean is not asked | `SEL3001` with this reason |
| 300 multiplications in a row | the process of Lean ended with code 134; `excessive memory consumption detected` stood only in its standard error | **`SEL4010`** |
| clause with 5,000 operands, 6,000 clauses | the stack of Selvage's own process was used up; .NET ended it | **no diagnostic at all** |

The largest that was proven: 200 clauses, a clause with 150 operands, a text of 5,500 characters.

The stack of Lean was not used up by any of these rules. With a function that calls itself a hundred million times Lean ends with code 134 and `deep recursion was detected at 'interpreter'` in its standard error.

## Decision

1. **Only what Lean itself calls one of its limits is about the rule.** These are its messages about heartbeats, steps, recursion depth and memory, also `(kernel) deep recursion detected`, which was
   read as "Lean does not accept the proof" (`SEL3001`) before, and one sentence in standard error: that of `memory_exception`
   ([`src/runtime/exception.cpp`](https://github.com/leanprover/lean4/blob/v4.37.1/src/runtime/exception.cpp), read at v4.37.1). Lean throws it when it passes `--memory`. In the kernel it becomes a message; in a tactic it ends the process.
2. **The sentence is part of the evidence.** The report of a rule (`lean.raw.json`) has it as `limit`, because `check` decides from the evidence alone. The field is there only in this case, so the schema stays
   `selvage.lean-run/1`. An earlier version reads such a report as a failure of the tool.
3. **Everything else is a failure of the tool**, also:
   - **Code 137.** Before, it counted as used-up memory and left the rule open. But it only says that somebody else ended the process. Most often it is the system when the memory of the machine is used
     up, by whatever process; Lean ends itself at 4096 MB. Such a run is repeated, and the rule is not made smaller. `SEL4010` says so.
   - **A used-up stack.** No rule is known that does it. It is more likely an endless recursion in a tactic, which is a defect of Selvage.
   - `INTERNAL PANIC: out of memory` and `out of memory`: the system gave no memory although Lean was below its limit.
4. **A contract has at most 500 levels.** All code that reads a condition calls itself for each level, also in the analyzer, which runs in the process of the compiler. .NET cannot catch a used-up stack.
   A condition with more than 500 operations inside each other, or clauses that are more than that together, are `SEL1001` at the condition or at the method, like the integer `Math` calls with more than 4096 terms
   ([ADR-44](ADR-44-integer-math-and-null-guard.md)). `a + b + c` counts as two inside each other. The limit is fixed, because a check of the stack that is left would decide differently on two machines. Linux gave
   the thread 8 MB, which were enough for about 4,700 levels. With threads of 1.5 MB (`DOTNET_Thread_DefaultStackSize`) a clause with 498 operands was still read and given to Lean. Lean gives up between 200 and
   250 clauses, so no rule is known that is lost and could be proven. A rule behind the limit is refused and not open: there is no contract that could be searched for a counterexample.

`EnsureSufficientExecutionStack` in each of these methods was rejected for the same reason, and because the next one could forget it.

## Not done

- A rule between 200 and 500 levels still costs a call of Lean before it is open.
- What a used-up time budget does is not tested (AGENTS.md, section 7). It leaves the rule open with `SEL3001`, as before.
- The sentence in standard error is no interface of Lean. `ToolTests.LimitsOfLeanAreToldFromAFailure` runs the pinned Lean into each limit; if a later version words it differently, the test fails and until then the rule is `SEL4010`.
