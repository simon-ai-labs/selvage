# Evidence for a release candidate

What has to be on the table for a tag before a person publishes its draft release, and what is there today.
GitHub and nuget.org were only read for this page (2026-12-22).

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

## State on 2026-12-22

| Point | State |
|---|---|
| Required checks | Rule set on `main`: pull request required, checks `tests`, `proofs`, `sast`, `sca` required, no bypass, no deletion or force push. No approving review is required. Tags are not protected by a rule set |
| Candidate | `1.0.0` is prepared and has no tag yet. `v0.1.0-pilot.3` on commit `fadfb71` went through `release` run 51115856869 with `tests`, `proofs`, `sast` and `sca`, and is published. The tag `v0.1.0-pilot.2` on commit `7cfd1e1` went through `release` run 51060496454 with `tests`, `proofs`, `sast` and `sca`, but is no candidate, see the next row |
| Published | **`0.1.0-pilot.3` must not be used:** it can report a rule as proven that does not hold, see [status.md](status.md). It was published as `v0.1.0-pilot.3`, as a prerelease on GitHub and, by `publish` run 51122414399, on nuget.org. The publication was approved in the environment `nuget`. This repository has no dated review with GO or NO-GO for this version |
| Consumer test | `0.1.0-pilot.3`: before the publication the job `try` on Windows with the release files (package, template, one defect each); after it the packages from nuget.org on Linux, with `doctor`, `approve`, `accept` and `check --delivered`, see [status.md](status.md) |
| Draft release | None. The drafts of `v0.1.0-pilot.1` and `v0.1.0-pilot.2` are deleted, neither was published; the tags are still there. **Neither of these two tags may be released.** Both build packages with the old name `Sizzle`. `v0.1.0-pilot.2` can report a method as proven that the runtime refuses for every input ([ADR-08](adr/ADR-08-valid-paths.md)). `v0.1.0-pilot.1` contains the version with LeanCIL. A new candidate needs a new tag |
| Proof run | `release.yml` runs the whole workflow `verify` for the tagged commit before it creates a draft. It did so for `v0.1.0-pilot.2` and `v0.1.0-pilot.3` |
| Package digests | `SHA256SUMS` is part of the draft. Two packs of the same sources contain the same files, but the packages are not byte-identical. `publish.yml` compares the files with `SHA256SUMS` before it pushes them. nuget.org adds its repository signature, so the files downloaded from there have other digests than the release |
| Origin | No attestation |
| Signature | Packages are not signed by the author. Those on nuget.org carry only its repository signature |
| Component list | No SBOM in the release. `artifacts/Selvage.Build.contents.txt` and `artifacts/Selvage.Sdk.contents.txt`, written by `eng/release/pack.sh`, list the files of the packages, not the origin of its components |
| Restore | Not carried out: `0.1.0-pilot.3` is the first published release |
| Responsible role | Not named in the repository. Open |
