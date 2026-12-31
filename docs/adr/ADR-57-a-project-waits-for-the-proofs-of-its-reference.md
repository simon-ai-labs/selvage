# ADR-57. A project is compiled only after the proofs of its references

Accepted (2026-12-30). Nothing changes ([issue 201](https://github.com/simon-ai-labs/selvage/issues/201)). The proof library, the axioms and the lock are not touched.

## Context

A project that references another one waits for its proofs, although the compiler needs only its DLL, which is finished before the first proof starts. In a solution with layers the verifications therefore run one after another along the references.

There are two reasons. The verification hangs on `AfterTargets="Build"`, and MSBuild answers a request for a target only after the targets behind it have run. And while the verification runs, it occupies the MSBuild node that holds the project, so
a request for a target that has long been finished waits as well.

## Options

| Option | For | Against |
|---|---|---|
| (a) leave it | a project is compiled only against a proven reference; one target, no order to get wrong | layers wait |
| (b) verify in the background, join at the end of the build | layers do not wait | MSBuild has no last target at which every caller arrives (`dotnet build B.csproj`, `publish`, the editor). A verification nobody waits for can fail unseen. **Rejected** |
| (c) ask the reference for its DLL first, and for its complete `Build` after the own one | layers do not wait, and an error of the reference is an error of the project | a second target in every project, two steps that are a hole if one of them is missing, a user target that changes the DLL after `Build` would run after its use |
| (d) one verification for the whole solution | the best order | a separate step with a separate project, which AGENTS.md, section 2, excludes. **Rejected** |

Cargo starts a crate as soon as the metadata of its dependencies exist. It owns the whole graph and always waits for every crate at the end; MSBuild gives a package no such place.

## Measured

2026-12-31, 4 cores, 15 GB, Linux x64, Lean 4.37.1, .NET SDK 11.0.100, one build each, all proofs run. The Lean processes come from `timings.json`, for this repository from `/proc` every 250 ms.

| Build | Total | A project waits for its references | Lean processes at work in that time, of 4 |
|---|---:|---|---|
| `src/Selvage.Cli` of this repository, verified by the package 1.1.0 | 192 s | `Selvage.Cli` 170 s; then it needs 22 s | 3 on average |
| three layers with 41, 21 and 21 rules | 30.1 s | the second 12.1 s, the third 7.6 s more | 2.0 and 1.7 |
| three layers, the first one method with seven independent `if`, then 21 and 21 rules | 25.8 s | the second 6.9 s, the third 8.0 s more | 0.5 and 1.7 |

In this repository (c) could save at most the 22 s, 11 percent, and less because the cores are mostly busy. In the small solutions the waits are 15 s to 20 s, of which more than half has free cores: at the start of each verification
Selvage reads the project on one core for 2 s to 3 s, and at its end the last rules run alone.

## Decision

(a). The time in which a project only waits is not the time that (c) would save: (c) saves it only where cores have less to do than they could. That is the case in a build that runs all proofs, and it is rare: a change runs few of them. What (c) could save there does not outweigh two steps that are a hole as soon as one of them is missing.

## What would change it

A solution in which one slow rule holds everything behind it while the other cores are idle, and in which this is a relevant part of the build. `obj/selvage/<profile>/timings.json` of each project shows it: few overlapping `lean` phases over a
long time. Then (c) is an issue of its own, with a test for each way to start a build, for a failing reference and for `publish`.

## Consequences

- [quickstart.md](../quickstart.md) says that a project waits for the proofs of its references.
- An unchanged reference costs nothing ([ADR-54](ADR-54-unchanged-builds.md)), and one with kept proofs only its search. The wait is long only where proofs run.
- The places for Lean belong to the machine ([ADR-15](ADR-15-build-time.md)), so projects that do not reference each other are verified side by side as before.
