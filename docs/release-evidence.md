# Evidence for a release candidate

What has to be on the table for a tag before a person publishes its draft release, and what is there today.
`0.1.0-pilot.3` was published on 2026-12-22.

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
| Candidate | `v0.1.0-pilot.3` on commit `fadfb71`, `release` run 51115856869 with `tests`, `proofs`, `sast`, `sca` and the use of the packages on a fresh Windows machine. All passed |
| Published | The draft was published on GitHub, and `publish` run 51122414399 put `Selvage.Build`, `Selvage.Sdk` and `Selvage.Templates` on nuget.org after approval in the environment `nuget` |
| Consumer test | From nuget.org: `dotnet add package`, `dotnet new selvage`, Release build, one refuted defect, see [status.md](status.md). Not run with these packages: `doctor`, `approve`, `accept` and `check --delivered` |
| Earlier drafts | The drafts of `v0.1.0-pilot.1` and `v0.1.0-pilot.2` are deleted, neither was published; the tags are still there. **Neither tag may be released.** Both build packages with the old name `Sizzle`. `v0.1.0-pilot.2` can report a method as proven that the runtime refuses for every input ([ADR-08](adr/ADR-08-valid-paths.md)). `v0.1.0-pilot.1` contains the version with LeanCIL. |
| Proof run | `release.yml` runs the whole workflow `verify` for the tagged commit before it creates a draft. It did so for `v0.1.0-pilot.3` |
| Package digests | `SHA256SUMS` is part of the GitHub release; the three packages of `v0.1.0-pilot.3` were compared with it before publication. Two packs of the same sources contain the same files, but the packages are not byte-identical |
| Origin | No attestation |
| Signature | Packages are not signed |
| Component list | No SBOM in the release. `artifacts/Selvage.Build.contents.txt` and `artifacts/Selvage.Sdk.contents.txt`, written by `eng/release/pack.sh`, list the files of the packages, not the origin of its components |
| Restore | Not carried out: there is no earlier published release |
| Responsible role | Not named in the repository. Open |
