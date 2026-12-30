# ADR-46. Code fixes for contract errors with one correction

Accepted. Issue 213. Adds a project under `src/`.

The analyzer reports a contract error while the user types. For some of them only one correction makes sense, and the user still typed it by hand.

## Decision

1. **A new project `Selvage.CodeFixes`** (`netstandard2.0`). Its one dependency is `Microsoft.CodeAnalysis.CSharp.Workspaces` 4.14.0, the version of the analyzer. It references no other project, and none references it. It cannot be a part of
   `Selvage.Analyzers`: the compiler loads that DLL on the command line, where there are no workspaces. Both packages put it next to the analyzer.
2. **The binder says which case it is**, in the property `fix` of the diagnostic. The provider never reads a message and never repeats a decision of the binder. Without the property nothing is offered.
3. **The corrections are these:**

   | Code | `fix` | Correction | Everywhere at once |
   |---|---|---|---|
   | `SEL1013` | `verify` | add `[Verify]` to a method or accessor whose clause already stands at the start | yes |
   | `SEL1006` | `result-type` | write the return type of the method at the parameter of `Spec.Ensures` | yes |
   | `SEL1005` | `result-name` | name the return value as the first `Spec.Ensures` does | yes |
   | `SEL1012` | `start` | move `Spec.Requires` or `Spec.Ensures` behind the clauses at the start | no |

   Without "everywhere at once" `dotnet format analyzers` leaves the code alone, and a person decides at each place: to which paths a clause applies is more than a slip of the pen.
   A correction for `SEL1009`, `private` to `internal`, went away with issue 145: such a method can carry a rule now.
4. **Some changes are never offered.** No correction adds or changes the condition of a `Spec.Requires`, removes a clause or a `[Verify]`, or proposes an invariant. The compiler of another language checks a corrected program by the same rules. A weaker contract
   would be accepted here and proven, and assumption A10 says that nobody weakens a rule along with the code. A correction is applied with one key, and by `dotnet format` with none.
5. A clause is moved only if it reads its own parameters, constants, and parameters of the method that nothing assigns. A local variable does not exist at the start, and a member of an object may have another value there.

## Soundness

No build uses the new DLL. A corrected contract is bound and proven like one written by hand. `[Verify]` adds an obligation, and no other correction removes one. Proof library, axioms, lock and statements stay as they are.

## Checks

`CodeFixTests` applies each correction to a document, compares the text and binds the result. The neighbouring cases offer nothing. `CodeFixPackageTests` runs `dotnet format analyzers` with the packed `Selvage.Build` and `Selvage.Sdk`, and compiles with warnings as errors.
How the light bulb looks in an IDE was not tried.
