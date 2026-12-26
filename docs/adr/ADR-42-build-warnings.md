# ADR-42 — Warnings for open rules in a build

Accepted for [#340](https://github.com/simon-ai-labs/selvage/issues/340). This qualifies the build and delivery decisions of [ADR-41](ADR-41-every-build.md).

A team may want to run its tests while a contract is still open. The nearest `selvage.config` selects the severity by optimisation and separately for delivery. Every omitted setting means error. The verifier still checks every rule. A warning requires a completed evaluation, no technical problem, the identity of this run and the bytes compared with the sources. The [diagnostic list](../diagnostics.md) is exhaustive.

The result and evidence retain their status. The internal build command returns 5 for warnings and marks each DLL line of the receipt with `!open!`. It records the open rules separately. The build checks the run, approved sets and bytes even for exit 5. The ordinary proof receipt cannot match a marked DLL line.

Delivery reads the policy again, including after a build on another day. Only an explicit publish warning permits the marked lines to enter the usual checks of configuration, approved sets and DLL hashes. An unoptimised output DLL still has no receipt. Changes to the policy and to build inputs require review. Use `selvage accept` for a fresh release decision independent of the build settings.
