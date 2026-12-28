# Selvage 1.1.1 — Release notes

## Check your project before upgrading

- Optimised builds need a portable PDB. Keep the sources and compiler inputs unchanged throughout compilation. Rewriting the assembly after compilation, including through a weaver, can cause verification to fail with `SEL4027`.
- Every configuration now verifies rules. Without `Optimize`, Selvage checks an optimised compilation of the same sources without `DEBUG`. Code that compiles only with `DEBUG` can stop the build with `SEL4030`. The unoptimised DLL cannot be shipped.
- A project without a `net11.0` target or with verification disabled now fails. Allow for Lean setup on the first Debug build.

- The optional `selvage.config` can turn open rules into warnings. Review the nearest file and its separate delivery setting. Without it, open rules still block the build.

## Recheck earlier results

Earlier packages could report false rules as proven. Review the [cases by version](status.md#false-proofs-of-published-versions). Rebuild with the fixed packages using `dotnet build -p:SelvageReuseProofs=false`. Resolve every refutation and review rejected clauses.

An approved clause combining `uint` with a `short` or `sbyte` constant, or using a nullable operand that can fail, may produce `SEL4004` once even when the previous translation happened to give the right answer. Review the contract before approving it again.

## Verification changes

Debug and Release now use `selvage.proofs.json` beside each project. Commit the generated file and never edit it. A contributor can invent a matching digest. Force fresh proofs for untrusted changes and use `selvage accept` before release. The file formats are `selvage.evidence/7` and `selvage.result/7`. A kept proof names the file in `provenIn` and omits the original report, `provenFor` and `axioms`.

The proof library changed since 1.1.0, including the model of programs and its treatment of objects and exceptions. The toolchain lock still pins Lean 4.37.1 and the same allowed axioms. See the [status report](status.md) for the scope of each change.
