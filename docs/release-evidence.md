# Evidence for a release candidate

What has to be on the table for a tag before a person publishes its draft release, and what is there today.
GitHub was only read for this page (2026-12-22); nothing was published.

## Required for every candidate

1. The commit of the tag, and the runs of `tests`, `proofs`, `sast` and `sca` for exactly this commit.
2. The digests of the release files, equal in `SHA256SUMS`, on GitHub and in the consumer test.
3. The consumer test with exactly these files, in a profile of its own with an empty package cache:
   `dotnet add package Sizzle.Build`, `sizzle doctor`, `dotnet new sizzle`, Release build, `approve`, `accept`, `check --delivered`,
   and one broken variant that is refuted at its source line.
4. Origin, signature and component list of the packages, or the statement that they are missing.
5. The previous release, installed and checked in the same way (restore).
6. The name of the person who decides.

A different commit, a missing run or a restore that was not carried out leaves the question open.

## State on 2026-12-22

| Point | State |
|---|---|
| Required checks | Rule set on `main`: pull request required, checks `tests`, `proofs`, `sast`, `sca` required, no bypass, no deletion or force push. No approving review is required. Tags are not protected by a rule set |
| Candidate | Tag `v0.1.0-pilot.1` on commit `59fcc47`. `verify` run 50846763875 and `release` run 50871986049 succeeded for it. `sast` and `sca` did not exist at that commit |
| Draft release | Not published. It contains the version with LeanCIL and none of the later changes. **It is not a candidate for the present code.** A new candidate needs a new tag |
| Proof run | `release.yml` runs the whole workflow `verify` for the tagged commit before it creates a draft. This version of the workflow has not run for a tag yet |
| Package digests | `SHA256SUMS` is part of the draft. Two packs of the same sources contain the same files, but the packages are not byte-identical |
| Origin | No attestation |
| Signature | Packages are not signed |
| Component list | No SBOM in the release. `artifacts/Sizzle.Build.contents.txt` and `artifacts/Sizzle.Sdk.contents.txt`, written by `eng/release/pack.sh`, list the files of the packages, not the origin of its components |
| Restore | Not carried out: there is no earlier published release |
| Responsible role | Not named in the repository. Open |
