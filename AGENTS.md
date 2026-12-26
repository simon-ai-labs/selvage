# AGENTS.md — Generic .NET Verification Toolchain Rules

## 0. Precedence
This repository is **not an API**. It contains a verification toolchain: contracts written in C#, a compiler frontend, analyzers, a command-line tool, build integration and a proof library. The generic API rules of the parent folder about controllers, HTTP pipelines, persistence, tenants and migrations do not apply here, and nothing may introduce those concepts as a side effect of a feature. Where this file is silent, the repository's README and its documentation decide.

## 1. Architecture
Each project has exactly one job: contracts, frontend (binding and proof generation), analyzers, prover backend, evidence and release decision, reporting, command-line tool, build packages. The command-line tool is the only composition root; the other projects do not reference each other sideways. Do not introduce additional layers or parallel pipelines without a clear technical reason; a new dependency between projects is an architecture decision and is recorded as one.

## 2. Product Principles
Verification happens inside the normal .NET build, not as a separate step or a separate contract project. The user writes rules in ordinary C# at the method and never writes proofs; the toolchain generates the proof and has the prover check it, and there is no handwritten proof as a fallback. Every configuration is verified, and a rule that is refuted, open or not covered stops the build. A proof is a statement about the compiled assembly, not about the source text; in a build without optimisation that assembly is the optimised form that Selvage has the compiler make from the same command line, not the DLL in the output directory: the evidence is bound to the hash of the assembly, and a proof kept from an earlier build counts only if the proof file generated anew from this assembly is the same. Proof strategies are chosen by signature and body, never by a method, type or sample name. Sample projects are subjects for demonstration only and never grow into product features.

## 3. Soundness
Soundness outranks convenience, speed and a green build. An open, missing or mismatched proof blocks the build; there is no switch, property or default that lets it pass, and no status is ever upgraded to "proven". Observations such as examples, counterexample search or running the assembly may refute a rule but never prove one, and a counterexample is reported only with concrete inputs. Generated proofs use only the explicitly allowed axioms and no escape hatches of the prover. Whatever the automation does not cover stays open and is reported as open. The proof library and the pinned toolchain define what every rule means and what is trusted: a change to either is called out explicitly, never happens as a side effect, and requires a full acceptance run.

## 4. Generated Output
Everything the toolchain emits (generated proofs, evidence, results, reports, build output, prover caches) is output. It is never edited by hand and never committed in a hand-edited form; change the emitter and regenerate. No application-specific proof file belongs in a user or sample project.

## 5. Error Handling
The boundary for failures is the **diagnostic**, not an exception middleware. Every failure a user can cause or see ends as a diagnostic with a stable code, a status and the matching exit code. `catch` is allowed only where the outside world is touched (starting processes, reading files and structured input, loading an assembly, reflection on the assembly under test) or as a deliberate control-flow exit inside the proof generator. It catches named exception types, never the base exception type, and converts them into a diagnostic or a failed result. A caught failure must never become success, a weaker status or a silently skipped rule: no catch-and-log-and-continue and no silent fallback to another tool, cache or strategy. Unexpected exceptions are bugs and propagate unchanged.

## 6. Diagnostics and Security
Diagnostics point at the line the user wrote and name inputs by parameter name; they do not expose prover internals, generated file names or internal ids unless asked for. A diagnostic code is never reused for a different meaning, and a new or changed diagnostic is documented in the same change. User-facing messages follow the language and spelling conventions of the existing messages. The assembly under test is executed only in a separate child process, never loaded into the tool's own process; foreign assemblies are verified only in an isolated environment. Logs, reports and evidence contain hashes, locations and tool versions, but never credentials, tokens or environment dumps.

## 7. Unit Tests
Unit tests run without the prover, without a container and without network access, and must stay that way. They cover success paths, every diagnostic, branches, boundary values (overflow, minimum and maximum values, empty and maximal state spaces) and cancellation by an already cancelled token. Every proof strategy and every diagnostic has a test that produces it and a test showing that the neighbouring case does not. Binding and analyzer tests assert the exact source location, not only the code.

Tests check business behaviour, never time. No test, unit or end-to-end, runs into a time budget, waits, sleeps, hangs a process or asserts a measured duration. What only an elapsed time budget triggers (stopping a process, the open result for a used-up budget) is not tested, is exempt from the rule that every diagnostic is produced by a test, and is named as untested in the documentation. How a recorded timeout is evaluated from evidence is business behaviour and is tested.

## 8. Acceptance and Adversarial Tests
What the toolchain claims is shown only by running the real prover at the pinned versions. Acceptance runs build each unchanged sample, where everything must be proven, and each deliberately broken variant, which must be refuted with concrete inputs at the source line. Tampering cases such as a swapped assembly, altered evidence, a removed required rule or a proof of a different statement must be rejected with their specific diagnostic. The prover is never mocked, and a run that cannot find it fails; it does not pass, skip or fall back.

## 9. Coverage
All handwritten production code requires **at least 90% line coverage and at least 90% branch coverage**, measured in the build; a run below either floor fails. Generated output may be excluded only with an explicit, stated reason. No coverage figure is quoted that was not measured. Tests are written to check behaviour, not to touch a line or a branch.

A percentage is the weaker claim and is never mistaken for the stronger one. The gates that carry the claim are complete rather than partial: every sample method proven, every broken variant refuted, every tampering case rejected, every diagnostic produced by a test (apart from the time-triggered behaviour named in section 7). These hold regardless of the percentage, and when the two disagree about what to work on next, the complete gates win.

## 10. Honest Documentation
The documentation states what is proven, what is assumed and what is missing, and is kept true in the same change that alters the behaviour. "Verified" means executed, with the way it was verified named; something built but not run is described as present and not verified. Counts, timings and sizes are written down only when measured on the current state of the code. A limitation that is removed leaves the documentation, and a new one enters it.

The data sheet `docs/datasheet/Selvage-EN.pdf` is part of the documentation. A change that affects anything it states (commands, setup, diagnostics, statuses, exit codes, schemas, versions, strategies, guarantees or limits) updates its source `docs/datasheet/Selvage-EN.tex`, including the document date, and rebuilds the PDF in the same change: run `latexmk` in `docs/datasheet` (LuaLaTeX, configured in `latexmkrc`), then copy `.build/Selvage-EN.pdf` over `docs/datasheet/Selvage-EN.pdf`. Source and PDF are committed together; the PDF is never edited by hand and `.build/` is never committed. If LuaLaTeX is not available, the rebuild is reported as not done.

## 11. Definition of Done
Development is test-driven. Before the first line of production code, the definition of done of the issue is written as tests: every point that changes behaviour becomes at least one test. The test is run and must fail, and it must fail because the behaviour is missing, not because it does not compile or the setup is wrong. Then the change is developed until the test passes. A test that was already green before the change proves nothing about it. If the definition of done turns out to be wrong or incomplete, the issue and the test are corrected openly; the test is never bent to fit the code.

A unit test is the default. Where only the real prover or a real build can show the behaviour, it is an end-to-end or an acceptance test, which stays subject to section 8. The number of the issue stands at the test (`// issue 263`), and the pull request names the test for each point. A change without behaviour, such as a correction of a text, needs no new test; the pull request then says so and gives the reason. Section 7 still decides what is not tested at all.

A change is complete only when the release build passes without warnings, all unit tests pass, the coverage floors from section 9 are met, and, for any change that can affect what is proven or released, the acceptance and adversarial runs pass with the real prover, including the broken variants. Diagnostics and documentation, including the rebuilt data sheet where section 10 requires it, match the behaviour, and the CI configuration refers only to things that exist. If the prover is not available, the acceptance step is reported as not run; it is never reported as passed on the strength of the unit tests.

## 12. Official Sources
Facts about the prover, the bytecode extraction and the runtime semantics are checked against the pinned versions and the official specifications themselves, never against memory or secondary sources. The toolchain's guarantees never exceed what those sources support; where they are silent, the gap is recorded as an assumption.

## 13. Pull Requests
Every pull request is opened with auto-merge turned on (as a merge commit), and whoever opens it looks after it until it is merged: red checks, merge conflicts and review comments are repaired without being asked. This is the default for every pull request and needs no separate request.

Auto-merge never replaces a check: a pull request is merged only when its required checks are green. A red check is repaired at its cause; no test is skipped, weakened or removed to get it green. The description closes the issue it solves with `Closes #<number>`, and after the merge it is checked that the issue is closed.
