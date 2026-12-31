# ADR-47. Rules that hold although other threads write

**Status:** accepted and implemented for 1.1.2 ([issue 352](https://github.com/simon-ai-labs/selvage/issues/352)). The proof library has a new file, `proofs/Selvage/Program/Threads.lean`, and no new axiom.
The meaning of every rule stays the same. `result.json` and `report.md` say one thing more about a proven rule. There is one new assumption, A40.

## Context

A rule about objects rests on assumption A14: during the call no other thread changes them. Nothing in the result said whether a given rule needs this. A method that reads no memory location twice and writes
nothing gives the result that it gives alone in *one* fixed state of the memory. A rule proven for every state then holds without A14.

## Decision

1. **The theorem is about the CIL model.** `runShared` runs a program while each instruction finds another state of the memory: any sequence of states whose objects have the same classes, and arrays the same
   length. `Independent body` says: for all arguments and every such sequence there is one state in which the ordinary run does exactly the same, with the same value, exception or number of steps. In it each field has a
   value that it had while the method ran, for every object at the same moment.
2. **The criterion is one that the kernel computes.** `independent` is true for a program that touches no object and no static field, and for one without loops, recursion, handlers and writes that names no field twice on
   any path, with the methods it calls. `Independent.of_check` turns that into the theorem. Two objects count as the same one: `a.N + b.N` names the field `N` twice, and `a` and `b` can be the same object.
3. **A rule has one of two verdicts**, `needsA14` in `result.json` and the line "Other threads" in `report.md`. It is `false` only if the proof file contains the theorem `independent` and Lean checked it with the
   three allowed axioms, or if the rule is about the model of a single method, whose statement has no memory at all. In every other case it is `true`. A rule that is not proven has no verdict.
   The verdict has no influence on status, exit code or release.
4. **C# only decides whether the theorem goes into the proof file** (`ThreadReads`). It uses the same criterion and stops earlier where the two could differ. If it said yes where Lean says no, the proof file would not
   compile and the rule would stay open. The decision generates the file anew, so evidence that claims another verdict is refused (`SEL4012`, `SEL4017`). `--second-kernel` checks the theorem as well.
5. **A second read is named at its line** (`SEL5003`), as information only, like `SEL5001` and `SEL5002`. It is given only where nothing but second reads stands in the way, so that one read into a local variable is
   enough to change the verdict. A read in a loop is a second one of itself.

## What the verdict means

- **The precondition has to hold for the state that the method saw**, not for the one at the call. With `Spec.Requires(Limit >= 0)` the rule speaks about the value of `Limit` that the method read.
- **That state need not have existed.** Two fields read one after the other can come from different moments. A rule that relies on how two fields belong together needs that as a precondition, and then the
  precondition is about this mixture.
- **Each read takes one step.** That holds for numbers up to 64 bits, `bool` and references on a 64-bit system. A field with a struct, a `Nullable<T>` or a `BigInteger` can be read half before and half after a write. A method
  that reads such a field needs A14.
- **The runtime adds no reads** (A40). Its memory model says so: "Reads cannot be introduced" ([Memory-model.md](https://github.com/dotnet/runtime/blob/9835d335c987e335f31e3c6f12a4be79781b64c7/docs/design/specs/Memory-model.md)).
  It may leave reads out and change their order. The theorem covers both, because the states can come in any order.
- **It is no statement about races in general.** Nothing is said about what another method does with the object, about a check in the caller that is out of date when the method runs, or about methods that write.

What does not change needs no care: the class of an object, the length of an array, the content of a string, a `static readonly` field, and the fields of a struct that a variable has for itself. The last one does not hold for `this`
in a method of a struct with a rule, because a caller can hand over the address of a field.

## Limits

- **"Needs A14" can only mean that it is not shown.** This is so for methods that read an entry of an array or a list, compare with a string literal (the model makes the literal as an object), call a virtual method whose target
  depends on the object, have a loop or a handler and also read a field, or have an exception filter that names a type. It is also so for a `readonly` or `init` field that is read twice: a constructor that hands out `this`, or reflection, can change it (A14).
- Outside are methods that write, whether a `lock` is the right one or every access takes it, deadlocks, `async`, `Interlocked`, `volatile` and `System.Threading.Lock`.

## How it is checked

`ThreadTests` builds a class whose methods get each verdict, with Lean and the second kernel, and asks for the line of the second read. It also changes the verdict in the evidence, which is refused. `ThreadReadsTests` runs the criterion
in C# over compiled methods, each kind of read and each reason against it. In the acceptance run of the samples Lean checks the theorem for every rule for which C# puts it into the proof file.
