# Selvage 1.5.1 — Release notes

This version brings the extension for VS Code into the Visual Studio Marketplace. The Marketplace refused it in [1.5.0](release-notes-1.5.0.md), because another product there has the name `selvage`.

- The extension is called "Selvage: Live Verification for C#" and has the id `simon-ai-labs.selvage-live-verification`. What it does is unchanged: it shows while you type whether your C# methods keep the rules written on them, with the input that breaks one. Only a build proves.
- **If you installed the extension of 1.5.0 from its file, remove it first** (`simon-ai-labs.selvage`, shown as "Selvage for C#"). For VS Code the two are different extensions, and both would run.

Everything else is as in `1.5.0`: what can be proven, the proof library, the allowed axioms, the toolchain lock and the commands. Coming from an earlier version, read the [notes of 1.5.0](release-notes-1.5.0.md) first. All proofs are made again on the first build; commit the new `selvage.proofs.json`.

See the [status report](status.md) for what was run.
