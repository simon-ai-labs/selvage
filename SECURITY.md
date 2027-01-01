# Security

Use [Report a vulnerability](https://github.com/simon-ai-labs/selvage/security/advisories/new). Only the maintainers and you see the report.

## What belongs there

- A rule that Selvage reports as proven although it does not hold.
- Evidence that is accepted although the DLL, a rule or the evidence was changed.
- A file outside the output of Selvage that is changed or deleted.
- Anything else that lets somebody do what the documentation rules out.

Name the version, the smallest project that shows it, and what you expected.

## What does not

- A rule that stays open or is refused, a wrong message, or a build that stops: [a normal issue](https://github.com/simon-ai-labs/selvage/issues).
- The limits and assumptions that are written down: [docs/status.md](docs/status.md), [docs/soundness.md](docs/soundness.md) and [docs/assumptions.md](docs/assumptions.md).
- Selvage runs the DLL that it verifies. Foreign DLLs belong in an isolated environment.

## Versions

Only the newest published version is corrected. An advisory names the versions that are affected.
