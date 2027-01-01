# Selvage 1.1.3 — Release notes

**This version was never published.** Everything in it is part of [1.5.0](release-notes-1.5.0.md); the files named below exist only with the number `1.5.0`.

## Check your project before upgrading

- **Coming from `1.1.1`, read the [notes of 1.1.2](release-notes-1.1.2.md) first.** Its check of preconditions at calls can turn a green build red although neither the code nor the DLL changed.
- **Debug builds can take a proof from your own machine.** A proof that Lean accepted for an edit or a build is kept in `~/.selvage/proof-store`, and the next build without `Optimize` takes it if the proof file generated anew is the same ([#378](https://github.com/simon-ai-labs/selvage/issues/378), [ADR-50](adr/ADR-50-local-proof-store.md)). This is a new trusted input of such builds. Release builds, `publish`, `pack`, `selvage accept` and the second kernel never use it, and neither does a build with `-p:SelvageReuseProofs=false`. An entry that was changed is refused with the warning `SEL1105` and proven again.
- **An editor with the extension verifies in every trusted project.** To switch that off for a project, write `{"liveVerification":false}` into its `selvage.config`. Builds stay as they are.

## Mistakes are marked while you type

- VS Code, Visual Studio and Rider mark a refuted rule at its `return` before the file is saved, with the input that breaks it, and take the mark back after the repair ([#379](https://github.com/simon-ai-labs/selvage/issues/379), [quickstart](quickstart.md#6-verify-while-you-type)). **What the editor shows is no evidence: only a build proves.**
- The extensions are files of this release, `Selvage.VSCode.1.1.3.vsix`, `Selvage.VisualStudio.1.1.3.vsix` and `Selvage.Rider.1.1.3.zip`. They are not signed ([how to install them](../editors/README.md)).
- `selvage live verify` gives the same verdict without an editor, and `selvage lsp` serves any other editor that speaks the Language Server Protocol.

## One command for the setup

`dotnet tool exec selvage start` references the package, installs the tool and Lean, installs or fetches the extension of your editor and builds once if there is a rule. It asks before it changes anything.

## Security

- **A false proof is closed, also in `1.1.1` and `1.1.2`.** If a library has a name that no compiler gives it, such as `!Lib`, two types could count as one, and a rule was proven for a method that .NET cannot load ([GHSA-fwhr-q2vv-5v9r](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-fwhr-q2vv-5v9r)). Names of libraries no longer take part in that comparison, and a library with a name that is no valid text is refused (`SEL1101`). Build again with this version if you use DLLs you did not get from a compiler you trust.
- `selvage live` starts `dotnet` only from a full path on the search path, not a program of that name in the current directory ([GHSA-f3mp-rgpq-v33g](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-f3mp-rgpq-v33g)).
- Without trust the language server reads no file of a workspace, and a reference with a directory in its name is refused ([GHSA-9pwq-6w7x-29pg](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-9pwq-6w7x-29pg)).

## Limits

- Four time targets are missed. With 40 methods an unchanged Debug build costs 2.7 s more than plain C# (target 0.25 s) and a build after a prepared edit 3.3 s more (target 0.5 s). In the editor a refutation takes 414 ms (target 200 ms) and a proof 1.6 s (target 1 s) after the pause in typing, both at the 95th percentile. See [the measurements](live-performance.md) for the causes.
- Rider was run in its test framework on Linux only, not by hand and not on Windows. Visual Studio was tried in version 2026 only, and it needs the variable `SELVAGE_LSP_TRUST=1`, because it does not tell an extension whether you trust a solution.
- New C# files, changes of the project file and source generators need a build before the editor can judge again.

The proof library, the toolchain lock and the allowed axioms are those of `1.1.2`. All proofs are made again on the first build; commit the new `selvage.proofs.json`. See the [status report](status.md) for what was run.
