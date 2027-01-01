# ADR-54. A build in which nothing changed does not start the verifier

Accepted (2026-12-30). It adds to [ADR-41](ADR-41-every-build.md) and [ADR-43](ADR-43-proof-digests.md) ([issue 264](https://github.com/simon-ai-labs/selvage/issues/264)).

## Context

A second build of an unchanged project skips the compiler since [issue 186](https://github.com/simon-ai-labs/selvage/issues/186), and still started the verifier, which generated every proof file again to find that nothing differs. Every `dotnet test` and `dotnet run` paid for that.

## Decision

1. After a run that proved every rule, the build writes `verified.inputs` next to the receipt `verified.txt`: one line for each thing the run depended on, files with their SHA-256. The digests are taken **before** the run. One taken later could be that of a file no run has read.
2. The next build makes the same list. If both are equal byte by byte, and the receipt names this DLL and the approved rules as they are now, the verifier is not started and the build says so. Everything else starts it.
3. The list holds:

   | Input | Why |
   |---|---|
   | the verified DLL, its PDB, every DLL beside it | the statement is about the first; the values of enums and the search come from the others |
   | the digest of the compilation: every option and every file handed to the compiler, and what it wrote, with its command line (`Selvage.Compile.targets`); the reference assemblies of .NET by content | the contract is read from them |
   | the files of the source generators | as above |
   | `selvage.proofs.json`, the approved rules, the toolchain lock, the nearest `selvage.config` | they decide about the result |
   | the proof package without `.lake`, if the project names one (`SelvageProofs`) | the library |
   | every file in the directory of the tool, and the library it brings | binder, generator and decision |
   | the names of the runtimes beside the `dotnet` that starts the tool, and three DLLs of each | the tool starts on the newest one, and some proof files name these digests (assumption A20) |
   | `SelvageCommand`, the arguments without those of one run, and the variables that choose the runtime | which tool runs, and how |

4. The run writes two of them itself: the index of the proofs, and a proof package that `SelvageProofs` names, in a new project or after an update. They are taken again after the run, the package only if its library is then the one that the tool brings.
5. `verified.txt` is set aside at the start of a build as `verified.previous.txt` and gets its name back only in the case of point 2. A build that stops in between leaves no receipt, as before.
6. **The verifier always starts** with `SelvageReuseProofs=false`, with a second kernel, with an item `SelvageProject`, where the compiler reads something that is not in its digest (a response file, a key container, another compiler), and where `SelvageCommand` is not a full path of `dotnet` followed by that of `selvage.dll`.
7. A build that finds nothing changed still writes what it compiled (`<project>.compilation.txt`, `obj/<project>.selvage.live.txt`), before it takes the digests ([issue 476](https://github.com/simon-ai-labs/selvage/issues/476)). `selvage result` and the verification of edits compare with these two, so a file that only got a new time is settled by the next build. They decide nothing in a build.
8. **Each file is hashed in a call of its own** ([issue 459](https://github.com/simon-ai-labs/selvage/issues/459)). `GetFileHash` of MSBuild 18 blocks a thread of the pool for each file of a call and waits until another thread has read it. .NET adds threads for that at once only while there is free memory, so the
   list of about 250 files made an unchanged build wait. The condition `'%(FullPath)' != ''` at the task makes MSBuild call it once for each file; every list that the targets hash has it. The result of the task then speaks only about the last file, so the build compares how many files were listed
   and how many have a digest: one that vanished in between starts the verifier. Measured with ten and with 40 rules on four cores, `dotnet build -c Release` with nothing changed:

   | Memory in use before the build | One call for the list | One call for each file |
   |---|---|---|
   | 5 % | 1.7 to 2.1 s | 1.2 to 1.4 s |
   | 57 % | 1.7 to 2.1 s | 1.3 to 1.5 s |
   | 77 % | 5.2 to 7.7 s | 1.3 to 1.5 s |
   | 92 % | 5.1 to 8.2 s | 1.3 to 1.4 s |

## Soundness

A kept proof counts only if the proof file generated anew is the same. The generator is deterministic. With the same bytes of everything it reads, of the tool and of its runtime it generates the same file, so generating it again adds nothing. The proof is a statement about the DLL, and its digest is compared.

`dotnet publish --no-build` already trusts `verified.txt` for these bytes. The list lies in the same directory. Whoever can write there could forge both before as well. For changes of somebody else `SelvageReuseProofs=false` stays the answer.

The danger is an input that is missing in the list. So the parts are taken wide: whole directories, and all runtimes instead of the newest.

## Consequences

- Warnings of an earlier run, such as SEL5001 or the note that no approved rules are recorded, do not appear again, as those of the compiler do not.
- Digests and not times are compared. A file from a backup can be older and differ.
- A build of a project in a directory that another build uses at the same time is verified.

## Rejected

- *`Inputs` and `Outputs` of the target.* That compares times.
- *A tool that stays in memory.* It can keep old state, and there is nothing left for it to do here.
