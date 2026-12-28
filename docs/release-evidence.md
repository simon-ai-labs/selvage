# Evidence for a release candidate

What has to be on the table for a tag before a person publishes its draft release, and what is there today.
## Release 1.1.1 (2026-12-28)

[Tag v1.1.1](https://github.com/simon-ai-labs/selvage/releases/tag/v1.1.1) points to `7014a5af6878eeff25de6fe271c0d43de6246900`. All 15 jobs of [release](https://github.com/simon-ai-labs/selvage/actions/runs/52133217317) passed, including the Windows consumer test. The [publish workflow](https://github.com/simon-ai-labs/selvage/actions/runs/52326975733) uploaded all four packages. Their 1.1.1 downloads on nuget.org responded on 2026-12-28.

On Linux x64 with SDK 11.0.100 and Lean 4.37.1, the release files of 1.1.1 and the previous 1.1.0 matched the GitHub digests and each release's `SHA256SUMS`. Each version used its own profile and empty package cache. The test installed the template and tool, created a project from the template, added Selvage.Build to a class library, and built with both Selvage.Build and Selvage.Sdk. The commands `doctor`, `approve`, `accept` (two fresh runs) and `check --delivered` succeeded. Removing the clamp in `Outstanding` produced `SEL2001` at Amounts.cs(16,9) for total 0 and paid 1. With 1.1.1 the SDK Debug build kept the proof from Release.

The author did not sign the packages. The release includes neither an attestation nor a component list. The consumer test above used GitHub files. Rechecking all [previous false proofs](status.md#false-proofs-of-published-versions) with the NuGet downloads remains open.

## Required for every candidate

1. The commit of the tag, and the runs of `tests`, `proofs`, `sast` and `sca` for exactly this commit.
2. The digests of the release files, equal in `SHA256SUMS`, on GitHub and in the consumer test.
3. The consumer test with exactly these files, in a profile of its own with an empty package cache:
   `dotnet add package Selvage.Build`, `selvage doctor`, `dotnet new selvage`, Release build, `approve`, `accept`, `check --delivered`,
   and one broken variant that is refuted at its source line.
4. Origin, signature and component list of the packages, or the statement that they are missing.
5. The previous release, installed and checked in the same way (restore).
6. The name of the person who decides.

A different commit, a missing run or a restore that was not carried out leaves the question open.

## State on 2026-12-24

| Point | State |
|---|---|
| Required checks | Rule set on `main`: pull request required, checks `tests`, `proofs`, `sast`, `sca` required, no bypass, no deletion or force push. No approving review is required. Tags are not protected by a rule set |
| Candidate | None. `v1.1.0` on commit `27946ca` went through `release` run 51634879616 with `tests`, `proofs`, `sast`, `sca` and the use of the packages on a fresh Windows machine, and is published. `v1.0.1` on commit `95496a9` went through `release` run 51420302990 and is published. `v1.0.0` on commit `20d4a82` went through `release` run 51169269713 with `tests`, `proofs`, `sast`, `sca` and the use of the packages on a fresh Windows machine, and is published. `v0.1.0-pilot.3` on commit `fadfb71` went through `release` run 51115856869 with `tests`, `proofs`, `sast` and `sca`, and is published. The tag `v0.1.0-pilot.2` on commit `7cfd1e1` went through `release` run 51060496454 with `tests`, `proofs`, `sast` and `sca`, but is no candidate, see the next row |
| Published | `1.1.0`: on GitHub and, by `publish` run 51638773995, on nuget.org. **Versions 1.0.0, 1.0.1 and 1.1.0 can all report false rules as proven.** Review [the affected patterns by version](status.md#false-proofs-of-published-versions). `1.0.1`: on GitHub and, by `publish` run 51429849610, on nuget.org. `1.0.0`: on GitHub and, by `publish` run 51175095362, on nuget.org. **`0.1.0-pilot.3` must not be used:** it can report a rule as proven that does not hold, see [status.md](status.md). It was published as `v0.1.0-pilot.3`, as a prerelease on GitHub and, by `publish` run 51122414399, on nuget.org. The publication was approved in the environment `nuget`. This repository has no dated review with GO or NO-GO for any of these versions |
| Consumer test | `1.0.1` and `1.1.0`: the job `try` on Windows with the release files; `Selvage.Build` from nuget.org proves the 69 rules of this repository about itself on Linux (2026-12-24). `1.0.0`: the job `try` on Windows with the release files; `Selvage.Build` from nuget.org proved one class library on Linux (2026-12-23), nothing else from there is recorded. `0.1.0-pilot.3`: before the publication the job `try` on Windows with the release files (package, template, one defect each); after it the packages from nuget.org on Linux, with `doctor`, `approve`, `accept` and `check --delivered`, and on Windows without these commands, see [status.md](status.md) |
| Draft release | None. The drafts of `v0.1.0-pilot.1` and `v0.1.0-pilot.2` are deleted, neither was published; the tags are still there. **Neither of these two tags may be released.** Both build packages with the old name `Sizzle`. `v0.1.0-pilot.2` can report a method as proven that the runtime refuses for every input ([ADR-08](adr/ADR-08-valid-paths.md)). `v0.1.0-pilot.1` contains the version with LeanCIL. A new candidate needs a new tag |
| Proof run | `release.yml` runs the whole workflow `verify` for the tagged commit before it creates a draft. It did so for `v0.1.0-pilot.2`, `v0.1.0-pilot.3`, `v1.0.0`, `v1.0.1` and `v1.1.0` |
| Package digests | `SHA256SUMS` is part of the draft. Two packs of the same sources contain the same files, but the packages are not byte-identical. `publish.yml` compares the files with `SHA256SUMS` before it pushes them. nuget.org adds its repository signature, so the files downloaded from there have other digests than the release |
| Origin | No attestation |
| Signature | Packages are not signed by the author. Those on nuget.org carry only its repository signature |
| Component list | No SBOM in the release. `artifacts/Selvage.Build.contents.txt` and `artifacts/Selvage.Sdk.contents.txt`, written by `eng/release/pack.sh`, list the files of the packages, not the origin of its components |
| Restore | Not carried out. The release before `1.1.0` is `1.0.1` |
| Responsible role | Not named in the repository. Open |
