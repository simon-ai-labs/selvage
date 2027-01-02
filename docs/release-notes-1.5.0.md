# Selvage 1.5.0 — Release notes

The version before this one is `1.1.2`. `1.1.3`, `1.2.0` and `1.3.0` were prepared or developed and never published; everything in them is part of `1.5.0`, and so is what was developed as `1.4.0`. The [change log](datasheet/Selvage-Changelog-EN.pdf) lists every issue.

## Check your project before upgrading

- **Coming from `1.1.1`, read the [notes of 1.1.2](release-notes-1.1.2.md) first.** Its check of preconditions at calls can turn a green build red although neither the code nor the DLL changed.
- **All proofs are made again on the first build.** The proof library changed, and `selvage.proofs.json` has the new format `selvage.proofs/2`. Commit the new file.
- **Debug builds can take a proof from your own machine.** A proof that Lean accepted for an edit or a build is kept in `~/.selvage/proof-store`, and the next build without `Optimize` takes it if the proof file generated anew is the same ([#378](https://github.com/simon-ai-labs/selvage/issues/378), [ADR-50](adr/ADR-50-local-proof-store.md)). This is a new trusted input of such builds. Release builds, `publish`, `pack`, `selvage accept` and the second kernel never use it, and neither does a build with `-p:SelvageReuseProofs=false`. An entry that was changed is refused with the warning `SEL1105` and proven again.
- **An editor with the extension verifies in every trusted project.** To switch that off for a project, write `{"liveVerification":false}` into its `selvage.config`. Builds stay as they are.
- **Projects have no Lean package of their own any more.** Proofs are checked against one library for the machine in `~/.selvage/library` ([#210](https://github.com/simon-ai-labs/selvage/issues/210), [ADR-55](adr/ADR-55-one-library-for-the-machine.md)). A `proofs/` directory that an earlier version created is not used and not deleted.
- **Programs that read the evidence** find the format `selvage.evidence/10` instead of `/7`.

## Security

- **A false proof is closed, also in `1.1.1` and `1.1.2`.** If a library has a name that no compiler gives it, such as `!Lib`, two types could count as one, and a rule was proven for a method that .NET cannot load ([GHSA-fwhr-q2vv-5v9r](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-fwhr-q2vv-5v9r)). Names of libraries no longer take part in that comparison, and a library with a name that is no valid text is refused (`SEL1101`). Build again with this version if you use DLLs you did not get from a compiler you trust.
- `selvage live` starts `dotnet` only from a full path on the search path, not a program of that name in the current directory ([GHSA-f3mp-rgpq-v33g](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-f3mp-rgpq-v33g)).
- Without trust the language server reads no file of a workspace, and a reference with a directory in its name is refused ([GHSA-9pwq-6w7x-29pg](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-9pwq-6w7x-29pg)).
- A target framework given to `selvage mcp`, `candidates`, `method` or `bind` can no longer bring further properties for MSBuild, some of which run a program ([GHSA-cg7h-qmg9-wvh3](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-cg7h-qmg9-wvh3)).
- `selvage status` ignores response files and starts no SDK that a `global.json` of the repository names ([GHSA-6gx4-wm2w-j666](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-6gx4-wm2w-j666)).

## Mistakes are marked while you type

- VS Code, Visual Studio and Rider mark a refuted rule at its `return` before the file is saved, with the input that breaks it, and take the mark back after the repair ([#379](https://github.com/simon-ai-labs/selvage/issues/379), [quickstart](quickstart.md#6-verify-while-you-type)). **What the editor shows is no evidence: only a build proves.**
- The extensions are files of this release, `Selvage.VSCode.1.5.0.vsix`, `Selvage.VisualStudio.1.5.0.vsix` and `Selvage.Rider.1.5.0.zip`. They are not signed ([how to install them](../editors/README.md)). In VS Code the extension is called "Selvage for C#" and has the id `simon-ai-labs.selvage`. The Marketplace refused it because of its name, so it is only a file of this release; [1.5.1](release-notes-1.5.1.md) gives it another name.
- `dotnet tool exec selvage start` references the package, installs the tool and Lean, installs or fetches the extension of your editor and builds once if there is a rule. It asks before it changes anything.

## What can be proven now

- A rule for every object of a sealed class, said once with `Spec.Always` ([#354](https://github.com/simon-ai-labs/selvage/issues/354), [ADR-66](adr/ADR-66-rules-of-a-class.md)).
- `Count` and the entries of lists, `Contains` of sets and lists, and `ContainsKey`, `TryGetValue`, `GetValueOrDefault` and the indexer of dictionaries ([#117](https://github.com/simon-ai-labs/selvage/issues/117), [#565](https://github.com/simon-ai-labs/selvage/issues/565)). Changing a collection stays outside.
- `Any` and `All` with a condition over an array or a list ([#118](https://github.com/simon-ai-labs/selvage/issues/118)).
- `StartsWith` and `EndsWith` in a method ([#116](https://github.com/simon-ai-labs/selvage/issues/116)), and the text of an `int` or an enum ([#115](https://github.com/simon-ai-labs/selvage/issues/115)).
- Exception classes of the project can be thrown ([#234](https://github.com/simon-ai-labs/selvage/issues/234)), and `a ?? b` may have a variable on the right ([#233](https://github.com/simon-ai-labs/selvage/issues/233)).
- Up to 16 parameters instead of five ([#548](https://github.com/simon-ai-labs/selvage/issues/548)).
- More rules about squares, bits of two variables, sums in loops and many independent branches ([#175](https://github.com/simon-ai-labs/selvage/issues/175), [#427](https://github.com/simon-ai-labs/selvage/issues/427), [#428](https://github.com/simon-ai-labs/selvage/issues/428), [#172](https://github.com/simon-ai-labs/selvage/issues/172)).

## Less waiting

- A build in which nothing changed does not start the verifier ([#264](https://github.com/simon-ai-labs/selvage/issues/264)), and Lean is needed only when a rule has to be proven ([#265](https://github.com/simon-ai-labs/selvage/issues/265)).
- A new method or class costs no proof of another rule ([#200](https://github.com/simon-ai-labs/selvage/issues/200)).
- `selvage prove <method>` answers for one method. It is no release ([#207](https://github.com/simon-ai-labs/selvage/issues/207)).

## Messages and questions

- `selvage explain <code>` says what a diagnostic means, and an open rule names a next step ([#212](https://github.com/simon-ai-labs/selvage/issues/212), [#214](https://github.com/simon-ai-labs/selvage/issues/214)).
- `selvage candidates` lists the methods that can carry a rule, and `selvage mcp` gives such answers to an AI assistant ([#409](https://github.com/simon-ai-labs/selvage/issues/409), [#412](https://github.com/simon-ai-labs/selvage/issues/412)). In a trial the results with the server were the same as without it.
- New codes: `SEL1018` and `SEL3004` about `Spec.Always`, `SEL1105` about the local proof store, `SEL4033` for a library in which a rule means something else, and `SEL4034` for a rule without approval, which is an error only with `SelvageRequireApproval` ([all codes](diagnostics.md)).

## What is trusted

The model of the .NET instructions describes more of .NET, and assumptions were added with it ([assumptions.md](assumptions.md)). The Lean version and the allowed axioms are those of `1.1.2`. The toolchain lock names one more archive of this Lean version, for Macs with an Apple processor.

## Limits

- Four time targets of the verification while you type were missed when they were measured for `1.1.3`; the [measurements](live-performance.md) name the causes. They were not repeated for `1.5.0`.
- Rider was run in its test framework on Linux only, not by hand and not on Windows. Visual Studio was tried in version 2026 only, and it needs the variable `SELVAGE_LSP_TRUST=1`, because it does not tell an extension whether you trust a solution.
- New C# files, changes of the project file and source generators need a build before the editor can judge again.
- There has been no review by an outside party.

See the [status report](status.md) for what was run.
