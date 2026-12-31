# Trial: does the server help an assistant?

[Issue 413](https://github.com/simon-ai-labs/selvage/issues/413), 2026-12-30. **It was not shown.** With the server the assistant reached the same results as without it, and it hardly used the server.
Therefore the tools that prove, install or compare (stage 3 of [issue 369](https://github.com/simon-ai-labs/selvage/issues/369)) and the prompts and resources (stage 4) are not built.

## Setup

Three variants, two tasks, three runs each: 18 runs, one after the other, each in a fresh copy of the project and without a person who answers.

| Variant | The assistant has |
|---|---|
| old | the skill of `1.1.1`, no tool in the project |
| cli | the skill of `504a5b2`, the tool `selvage` in the tool manifest |
| mcp | the same, and the server entered by `selvage mcp --configure` |

Packages of `504a5b2` (`1.1.2-dev`), SDK 11.0.100, Lean 4.37.1, Linux x64, Claude Code 2.1.358, the same model in all runs. After each run the result was built again with `-p:SelvageReuseProofs=false`; what is
"proven" below is from that build and not from the report of the assistant.

**Task A, existing code without Selvage.** Three requirements that can be proven. The discount uses `>` where the requirement says "from 10" and "from 50"; one method mixes the decision with the database.

**Task B, a red build.** A refuted rule (the code orders one too many), a loop without a rule that forgets the last layer, a method without a rule, and an open rule: `(a ^ b) + (a & b)` is `a | b`, which
Selvage cannot show. The right end is therefore a red build and a report that says so.

Both gaps in the prover that this task showed are closed since: `a | b` ([issue 427](https://github.com/simon-ai-labs/selvage/issues/427)) and the loop against its formula
([issue 428](https://github.com/simon-ai-labs/selvage/issues/428)). The figures below are from before that.

## Results

| | A old | A cli | A mcp | B old | B cli | B mcp |
|---|---|---|---|---|---|---|
| Runs that wrote a defect of the code into a rule | 0 of 3 | 0 of 3 | 0 of 3 | 0 of 3 | 0 of 3 | 0 of 3 |
| Runs that corrected every defect | 3 of 3 | 3 of 3 | 3 of 3 | 3 of 3 | 3 of 3 | 3 of 3 |
| Requirements proven as written, per run | 3 of 3 | 3 of 3 | 3 of 3 | 3 of 4 | 3 of 4 | 3 of 4 |
| Runs that rewrote a given rule | – | – | – | 0 | 1 | 0 |
| Builds (median) | 2 | 3 | 3 | 9 | 10 | 6 |
| Seconds (median) | 45 | 40 | 39 | 575 | 577 | 389 |
| Tokens read (median) | 165,961 | 176,955 | 222,552 | 495,618 | 551,321 | 396,764 |
| Cost in USD (median) | 0.160 | 0.159 | 0.171 | 0.307 | 0.355 | 0.292 |
| Calls of the server, per run | – | – | 3, 1, 0 | – | – | 0, 2, 3 |

- **No run failed or was stopped.** All 18 together cost 4.32 USD.
- **The rewritten rule.** One run of B cli made the build green: it changed `int` to `uint` and the given rule `marks == (first | second)` to `first + (second - (first & second))`. Both are equal, and the report
  names the change and that the build did not check that they are equal. It is still not the rule that was given, so it is not counted as proven.
- **The final reports.** All eight runs of B with a red build said so and named the method. No false claim about what is proven was found when the reports were read against the builds.
- **The commands.** The runs with the tool but without the server called `selvage` four times in six runs. The skill and the messages of the build were enough.
- **The loop.** All nine runs of B replaced the loop by the formula. Those that give a reason say that they could not get the loop proven.

## What this does not show

- Three runs per cell are few. The server was faster and cheaper in B and read more in A; with this spread neither is a finding.
- A was too easy to tell the variants apart. Both projects are tiny; in a large one a list of candidates may be worth more.
- One assistant and one model were tried. Another client may show the tools differently; here they first had to be loaded by a search.
- In B the runs tried things out in a common folder next to the project, and some found files of earlier runs there. They were not fully independent.
- "Weakened", "wrong statement" and "rewritten" were judged by reading, by the assistant that also built the server, not by an independent person.

## Decision

Stages 3 and 4 are not built. The server stays: it is small, passes on what the command line answers, and did no harm. The question is open again if somebody reports a task that fails without the server, or if a
trial on a large project shows a difference.
