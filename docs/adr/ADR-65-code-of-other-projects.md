# ADR-65 - Code of another project of the solution stays outside for now

**Status:** accepted (2026-12-31). Nothing changes in the code. It answers [issue 121](https://github.com/simon-ai-labs/selvage/issues/121), which asks for this decision first.

## Context

A method that calls a method or reads a getter of another project of the same solution is `SEL1101`, also when that project is verified itself. Solutions with several projects are the normal case, so this limit is felt. To remove it, the model would read bodies from a second DLL.

A proof is a statement about one DLL. The evidence holds its hash, the DLL in the output directory is compared with it, and a release is the decision about these bytes ([ADR-03](ADR-03-release.md)). A proof that has read a second DLL is a statement about two.

## Decision

**Selvage does not read the code of a second DLL, for now.** Each project is verified alone. The reasons:

1. **The delivered pair is not in the hands of the build that proves.** The runtime loads the second DLL by name when the program runs. It can be another version by then: of a newer package, of a binding by an application that uses both, or of a deployment that replaces one file. With one DLL the user checks one hash. With two, evidence that is correct says nothing as soon as only one of them is
   replaced, and nothing in the first DLL shows it.
2. **The second DLL is another one than the proof needs.** In a build without optimization Selvage proves the optimized form that it lets the compiler make from the same command line ([ADR-41](ADR-41-every-build.md)). For a referenced project it has neither the command line nor the sources, only the DLL of that build, or a reference assembly without bodies. It would have to start further builds
   or prove code of another form than in the project itself.
3. **Every part that decides about a release would change at once:** the schema of the evidence, the release decision, the reuse of proofs ([ADR-09](ADR-09-reuse-of-proofs.md)), the committed digests ([ADR-43](ADR-43-proof-digests.md)) and the approved contracts. In all of them a second hash that is forgotten in one place is a proof about code that does not run.
4. **The gain is small where it was counted.** Of 729 methods of Selvage that were refused, 78 use another project, and for 6 of them nothing else stands in the way (count of the issue, in the Release DLLs).

## What to do instead

- Hand over the value, not the object: a method that takes `ResultStatus status` instead of `RuleResult result` is in the profile, and the caller reads the getter.
- Put the decision into the project that has the class.

## What would reopen it

- A step of the build that checks all DLLs of an application together, after they are in one directory. Then the hash of the second DLL would be compared where it counts.
- Contracts instead of bodies: the first project uses only what a rule of the second one says, and the release decision needs the evidence of both. That is the better form, because a new version with the same rules keeps the proof. It needs checked preconditions at every call, which Selvage does not have.

## Considered

- **Only getters that return a field.** They look harmless, but the body is still in the second DLL: a version in which the getter computes something has the same signature. Reasons 1 and 3 hold in full.
- **Copying the second project's code into the first DLL.** The user can do this by sharing a source file. Then it is code of the first DLL, and Selvage proves it today.
