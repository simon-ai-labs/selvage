# ADR-53. One search process for several rules

Accepted (2026-12-30). Amends [ADR-19](ADR-19-reuse-per-method.md), which left open that every rule starts processes of its own ([issue 185](https://github.com/simon-ai-labs/selvage/issues/185)).

## Context

The search for counterexamples runs the method in a child process, once with the default settings of the runtime and once with optimised code. Each rule started two processes. After a small change all proofs but one are kept, but the observations belong to the bytes of the DLL, so the search runs again
for every rule and was the largest part of the phase.

## Decision

1. A child can take several jobs (`selvage probe --serve`). It reads each as a line from its input and answers with the lines it gave before and an end line. Every line begins with a mark that is new for each job. A line without it was written by something else.
2. Each rule at work has at most one child for each of the two modes, because the mode is fixed when a process starts. When the rule is done, the next one takes them over.
3. Every job loads the DLL into a load context of its own. Its static fields start from their first values. The contexts cannot be unloaded, so a child is replaced after 50 jobs.
4. **Only a clean answer counts.** That is one with a complete result for every input in both modes, without a violated postcondition, an example that contradicts the rule, a difference between the modes or an `OutOfMemoryException`. After anything else, also a child that ended or used up its time,
   the children are stopped and the rule is observed again, completely, in processes of its own as before. What the user reads comes from there.
5. **`selvage accept` observes every rule in processes of its own.**

## What can pass from one rule to the next

Environment variables, the default culture and that of the thread, the state of the thread pool, `Console`, static state of the base library, threads and timers a method left behind, the working directory, and methods of the base library that were already compiled at a higher tier.

Before each job `Console.In`, `Console.Out` and `Console.Error` are set to empty streams ([issue 486](https://github.com/simon-ai-labs/selvage/issues/486)). So a method that reads gets the end of the input and not the next job, and what it writes hides no message of Selvage. A method that opens the raw streams
(`Console.OpenStandardInput`, `OpenStandardOutput`) still reaches them. Then the answer is not clean, and point 4 holds.

Such a remainder cannot cause a false report, because of point 4. It could hide a violation: a method that is wrong only in a fresh process would be missed. The search never proves anything, so the rule still needs its accepted proof. What is lost in that case is a hint that the model of the runtime
is wrong (assumption A3), and `accept`, which observes every rule alone, still gives it.

## Consequences

Measured on 30 December 2026 with 4 cores, Linux x64, the SDK 11.0.100, on a machine with other work, four runs each in turns. The project has the ten methods of `samples/Examples` four times. The DLL changed and all 40 proofs were kept:

| | One process for each rule and mode | Shared |
|---|---:|---:|
| the phase `rules` | 3.0 s to 4.2 s | 1.1 s to 1.6 s |
| the whole run | 8.8 s to 10.6 s | 6.2 s to 7.2 s |

The run on the right also has the change of [issue 265](https://github.com/simon-ai-labs/selvage/issues/265), which saves about 0.3 s of the whole run and nothing of the phase.

- A rule that is refuted is observed twice.
- The proof library, the axioms, the lock and the format of the evidence are unchanged.

## Rejected

- *Both modes of a rule at the same time.* It saves time only while cores are free and starts the second process also for rules that the first refutes.
- *One child for the whole project.* A method that hangs would hold up all others.
- *The DLL in the process of the tool.* The method under test never runs there.
