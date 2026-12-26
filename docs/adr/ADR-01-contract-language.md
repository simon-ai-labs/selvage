# ADR-01 - Contract at the method, verification in the build

**Status:** accepted; replaces the first version (separate contract project with a catalog file)

**Decision.** A rule is written in the method it concerns: `[Verify]` marks the method, and
`Spec.Requires` and `Spec.Ensures` at the start of the body are the contract (second version after
package 2.1; the first used attributes with strings and handwritten proofs, both are
removed). `dotnet build` generates the proof and checks it against the DLL that was just built.
A failed proof is a build error at the method. The model is Anthropic's language
Rattle, in which code and proof are built together.

**What changes compared with the implementation plan.**
- The plan provided for a separate contract project and a hand-maintained, protected catalog.
  That separates rule and code and makes verification a step beside development.
- Now the source code is the only source. The required set (every method with `[Verify]`) is
  derived on every run; its version is a hash over all rules.
- The notation `Verify.For(...).Rule(...)` in a project of its own is kept as a second form
  (`tests/fixtures/Invoice.Contracts`) and yields the same contract representation. Such a project has no method with
  `[Verify]`. **A rule of the second form is never proven**, because a proof is generated from the source of a marked method:
  `selvage bind` and `selvage emit-lean` show its contract, and `verify --catalog <file> --contracts <project>` looks for a
  counterexample and otherwise leaves it open (`SEL3001`). Whoever wants a proof writes the rule in the method.
- Next to a method with `[Verify]`, and in every project that is read with `--project` or verified by the build, a `Verify.For`
  is an error at its line (`SEL1017`). There the marked methods are the required set, and in `1.1.0` a rule of the second form
  was bound and then dropped without a word (issue 250). It is refused and not proven, because two forms for the same rule in
  one project would need two answers to what is required. For the same reason `--project` stands neither beside `--contracts`
  nor beside `--catalog` (`SEL4022`), and a catalog has to require every rule of the project of `--contracts` in
  the profile of the run (`SEL4019`).

**What is lost, and the replacement.** The protected catalog prevented someone from weakening
code and rule together. With the contract in the source code, only the review of the change
does that: a changed rule is visible in the diff, and the old evidence becomes
invalid (SEL4017, SEL3001). `selvage catalog` writes the derived required set as a file when
a review wants to see it separately; `selvage verify --catalog <file> --contracts <project>` checks the
project against that file. `selvage approve` records the required rules in
`selvage.required.json`; if one of them disappears, `SEL4003` blocks. Since schema 2 the file also
records the digest and the text of every contract: a clause that is removed, narrowed or added
blocks with `SEL4004` until the change is approved, while a change of the implementation alone keeps
the approval. Since schema 3 it also holds the contract itself, and the message says how the new one relates to it: weaker, shown by
an input or a result that only one of the two admits; at least as strong or equivalent, proven by Lean for every method body
(`Selvage.Program.Refines`); or not decided. That is information for the person who approves and never an approval: the message stays an
error. A refinement that holds only because of how two places in the objects depend on each other is not decided. The file lies in the project, so its own change is still a matter of review. A file
with schema 1 is still read and protects only the presence of the rules; the run says so.

**Unchanged.** The proof cannot choose what it shows: Selvage generates the required type from
the contract ([spec/contract-ir-v1.md](../../spec/contract-ir-v1.md)), and the proof lemma must
have exactly this type. Rules about state machines are also written in the method, as
`[Transition]` with `Spec.State` and `Spec.Step`.

**Technique.** `[Verify]`, `[Transition]` and `Spec` are recognised by their symbol in the assembly `Selvage.Contracts`, never by name alone.
A referenced library can have types of the same names, for example a merged, internal copy; they mark no rule and hide none.
In `1.0.0`, `1.0.1` and `1.1.0` such a library made every rule of the project disappear (issue 137).
The binder lowers the Spec calls into the same call chain that it already
understands for the second notation, and maps every diagnostic back to the position in the
expression. A clause of a rule about values is judged where it is written and then copied as text into
that chain, where a name can mean something else, so a constant is written there as its value *and* its type:
C# computes `uint - short` in `long` and `uint - 1` in `uint`. In `1.0.1` and `1.1.0` a constant of type `short`
or `sbyte` lost its type there, and a false rule about a `uint` could be proven (issue 131). Only the tokens that
the compiler has chosen are copied, not the directives between them: a `#define` or `#undef` holds only in the file it stands in,
so an `#if` in the copy could choose others. In `1.0.0`, `1.0.1` and `1.1.0` the copy kept the `#if`, a condition could disappear
from a clause or come into it, and a false rule could be proven (issue 132). A type is written with its full name, but another type
can have the same one: in a library behind `extern alias`, or in the project itself, which then hides that of a library. The copy
therefore declares the aliases of all references, and the binder asks the compiler what a name means there. It takes the first
of `global::` and the aliases that leads to the very same type. If none does, the clause is refused (SEL1001); with the wrong type, `Color - Color`
would be computed in the integer type of another enum (issue 225). A rule about objects
or with `Spec.Throws` is bound where it is written and is not copied. The build explicitly passes the
verification the DLL that it produced itself.

**Cross-checks.** `samples/Invoice/Acceptance/run.sh` (every broken variant aborts the build with a
counterexample), `tests/Selvage.Tests/EvaluatorTests.cs`
(evidence for a different theorem is rejected with `SEL4012`).
