# ADR-52. Proofs are checked against the one compiled library of the machine

Accepted (2026-12-30). It replaces points 3, 4 and 6 and the limits of [ADR-17](ADR-17-shared-library.md), and the place of the package from its addition ([issue 210](https://github.com/simon-ai-labs/selvage/issues/210)). The proof library, the pinned Lean and the axioms are unchanged.

## Context

Since ADR-17 the library is compiled once for a machine, and every project gets a copy of the result in a Lean package of its own (118 MB each, measured for ADR-17; the modules Lean loads have 168 MB on 2026-12-31). The proofs of a project are written into the output of the run since then, so nothing of a project lies in that package any more. The copy costs disk space, is a second place where a compiled file can be changed, and `lake build` had to run before every verification.

What Lean loads was compared only when it was copied, and only with a list that the same machine had written.

## Decision

1. **There is one directory**, `~/.selvage/library/<digest>` (`SELVAGE_HOME` moves it), and Lean loads from there. The digest covers the pinned Lean, the platform, and name and content of every source file of the library. A project has no Lean package; `--proofs` and `SelvageProofs` are not needed.
2. **It is compared before every run that starts Lean**, by SHA-256: every compiled module, every source and the lakefile. A module that is changed or missing makes the library another one, and so does **one module more**, because Lean looks for its own modules in this directory before it looks in its installation. A file that Lean does not load changes nothing.
3. **The packages carry the list** (`lean/compiled.sha256`). `eng/release/compiled.sh` compiles the library twice in two directories, and only if both are the same byte for byte it writes the list. A list that an earlier run left in `artifacts` refuses every proof once the library has changed; run `eng/release/compiled.sh` again or delete it. A machine whose own compilation differs from it checks no proof: `SEL4010` names the file. Without a list, as with a tool from a checkout, the one that the compilation left beside the files is taken; it finds damage, not intent.
4. **What differs is compiled again**, once, and the build says which file it was. If it still differs, the run ends with `SEL4010`. It is compiled in a directory beside the final one and compared before it gets its name, so a compilation that failed is never found by the next run.
5. **Lake does not build in a run any more.** The comparison takes its place. `lake env` is still asked for the search path, and a run whose first entry is another directory ends with `SEL4010`.
6. **One at a time compiles.** The comparison needs no lock.
7. **If nothing can be written to the home directory**, the library goes into the output of the project (`<out>/library`), and the build says so. A library that is already in the home directory is used even if it is read-only.
8. **`check` needs no compiled library.** The digest of the proof tree in the evidence covers sources only, and they are those that the tool brings.
9. **`--proofs` and `SelvageProofs` stay** for a Lean package of its own: the checkout of this repository, its samples and tests. `init --proofs` copies the compiled library there, and Lake compares it with the sources as before. Such a package is on no list.

A `proofs/` or `obj/selvage/proofs` that an earlier version made is neither used nor deleted. The packages leave `proofs/**` out of the items of the project as before, so that nothing of it is compiled or published.

## Soundness

What a rule means depends on the compiled modules, not only on their sources. Before, nothing compared them with anything from outside the machine. Now a run with the packages uses only modules whose digest came with the package. The list is as trustworthy as the package, which also brings the tool.

Between the comparison and the moment when Lean opens a file somebody who can write to the directory can still change it. The same person can replace Lean itself, whose installation is compared when it is downloaded and not before each run. The home directory of Selvage stays part of what is trusted ([soundness](../soundness.md)).

## Consequences

- All projects of a machine read the same files. A changed file reaches all of them, and is found by all of them.
- Whether a compilation on Windows or on a Mac gives the same bytes as on Linux is shown by the jobs `windows` and `macos`, which use the packages: they end with `SEL4010` if not.
- Entries of earlier versions stay until somebody deletes them.

## Rejected

- *The compiled files in the package.* They would make every package 168 MB larger before compression, and a machine that compiles them itself also shows that the sources and the list belong together.
- *Links instead of copies.* The package of each project would remain, with nothing in it.
- *Comparison once a day or by the time of the files.* A time says nothing about content.
