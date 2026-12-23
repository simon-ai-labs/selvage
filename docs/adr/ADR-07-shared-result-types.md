# ADR-07 - Reporting reads the result types of Evidence

**Status:** accepted (2026-12-22)

**Context.** AGENTS.md, section 1, says that the projects do not reference each other sideways and that only
the command-line tool composes them. `Selvage.Reporting` references `Selvage.Evidence`. It is the only
reference between two projects under `src/` that does not start at the command-line tool.

**Decision.** The reference stays, limited to the result types: `ResultDocument`, `RuleResult`,
`Counterexample`, `SubjectIdentity`, `ToolIdentity`, `ResultStatus`, `EvidenceLevel`, and the JSON options and exit codes
that belong to them. They are the versioned format `selvage.result/3`, which other readers use as a file.
`Selvage.Reporting` does not call the release decision (`ReleaseEvaluator`) and takes no evidence apart. It
turns a finished decision into text. `ArchitectureTests.ReportingReadsOnlyTheResult` checks this
against the compiled assembly.

**Reason.** The alternatives are a second copy of the result types, which could drift from the first, or a
project that contains only them. A new layer for one reader has no technical reason today.

**When to decide again.** A second project needs the types, or Reporting needs something else from Evidence.
