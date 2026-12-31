# ADR-17 - One compiled Lean library for the projects of a machine

**Status:** accepted and implemented (2026-12-24); points 3, 4 and 6, the limits and the addition are replaced by [ADR-55](ADR-55-one-library-for-the-machine.md): projects have no copy any more. The proof library, the lock and the axioms are unchanged.

## Context

Every project has its own Lean package under `proofs/` and compiled the same Lean library in it. A solution with four projects did that four
times. The packages themselves cannot be shared, because projects that MSBuild builds side by side write their proofs there.

## Decision

1. **`selvage init` compiles the library once** in `~/.selvage/library/<digest>` (`SELVAGE_HOME` moves it) and copies the result into the package of
   each project. The digest covers the pinned Lean, the platform, and name and content of every source file of the library.
2. **It is compiled in a directory of its own**, from the sources in the package of Selvage. What a project has compiled never gets there, so an
   altered file in one project cannot reach another one. Before that `init` asks Lean for its version and stops with `SEL4009` if it is not the pinned one, whether the
   Lake comes from `SELVAGE_LAKE` or from the search path: the digest names the pinned version, so what another one compiled must not lie there.
3. **Every file is compared before it is copied**, by SHA-256 with the list written after the build. If one does not match, the build says so
   and compiles the library again.
4. **Lake has the last word.** After the copy `lake build` runs in the project as before: it compares the sources there with the traces and compiles
   what does not fit.
5. **One build at a time** prepares the library; others wait, behind the same kind of lock as the download of Lean.
6. **The packages have one name**, `selvage_proofs`, because Lake takes the name into its traces. A package from an earlier version keeps its
   lakefile and its name (but see item 8); it compiles its own library as before. To share, delete its `lakefile.toml` and build again.
7. **The name of the project decides nothing.** The lakefile also names a library for the assembly, which is always empty since no proof is written
   by hand. It stays for the projects that had one, because the lakefile belongs to the proof tree in the evidence. Where the name is outside the plain ASCII
   form that a catalog admits, as with `my-app` or `Größe`, or a library of that name is there already (`Selvage`, `Init`, `Lean`, `Std`), it is left out. `init` therefore works
   for every name and without `--name`.
8. **A lakefile with which the library cannot be built is renewed.** Up to 1.1.0 `init` named a library `Lean`, `Init` or `Std` for an assembly such as `Lean.Tools`, until 1.0.1 also a
   second `Selvage`. Lake then looks for the modules of Lean in the package and fails, or refuses the second name. No evidence that still counts is bound to such a file, so
   `init` replaces it, but only if it is unchanged. An edited one stays; delete it and build again.

If the directory cannot be used, for example because it is read-only, the build says so and the package compiles its own library.

## Limits

- The files are copied, so the space on disk per project stays the same (118 MB measured). Links would save it, but then a change in one
  project would reach all others.
- The list of digests lies next to the files. It finds damage, not an attacker who can write to `~/.selvage`; that person can also replace
  Lean there ([soundness](../soundness.md)).
- Entries of earlier versions stay until somebody deletes them.

## Addition of 30 December 2026: the place of the package

The reason in the context no longer holds: proofs are written into the output of the run, and only the library is written into the package. It is build output, so its default place is now `obj/selvage/proofs` and no longer `proofs/` next to the sources
([issue 209](https://github.com/simon-ai-labs/selvage/issues/209)). A `proofs/lakefile.toml` that is there keeps the old place, so an update moves nothing and never makes a second copy. The copy for each project stays. Whoever deletes `obj` deletes the package too; the next
proof creates it again from `~/.selvage/library`.
