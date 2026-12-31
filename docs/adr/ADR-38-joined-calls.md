# ADR-38 - The paths of a question meet again after the call

**Status:** accepted and implemented (2026-12-24). Extends [ADR-05](ADR-05-objects-enums-lambdas.md) and [ADR-15](ADR-15-build-time.md). The trusted model, the statements, the axioms and the lock are unchanged. The digest of the proof library changes,
so evidence of an earlier version is not kept.

## Context

A method that compares a name with a few texts, `name == "a" || name == "b" || ...`, was refused because it has more than 512 paths ([issue 110](https://github.com/simon-ai-labs/selvage/issues/110)). `==` of two strings is a called method with five paths ([ADR-21](ADR-21-strings-by-content.md)),
and the symbolic run went on after the call once for each of them. So every question multiplied the paths by five, although four of the five ways give the same answer and none of them changes anything.

## Decision

1. **After a question the run goes on once.** A question is a call of a method that is not virtual, returns `bool`, branches, and is *quiet*: it, and what it calls up to three calls deep, stores nothing, makes no object and holds no instruction that
   can throw because of a number, an index or a cast, and it handles no exception. The conditions of such a method are computed twice, once for the answer and once for its opposite, and folded into one term that is true exactly where the method answers yes. The caller goes on with
   this term as the result, in the state it had before the call.
2. **A question that may not return is joined as well.** A path of it can end in a `NullReferenceException` or leave something to show. All of that is folded into a second term that says when the call returns. The caller goes on once
   where it holds, and knows it from there on. The rule has to exclude that it does not hold; or, if the rule names that exception or the caller handles it, the question is followed to the exception, and no path of it returns.
3. **The path limit adds up where the proof joins.** One path goes on after a joined call, so `ProgramPaths.cs` adds the other paths of the called method instead of multiplying. They end inside the call or in its exception, and a handler the
   exception can come to counts for each of them. The limit stays 512, and a method above it gets the same message. A call that the C# side counts as joined is joined by the proof; some calls, for example of a method of a sealed class that
   overrides another or of a lambda, are joined and still counted as before.
4. **A path no longer repeats itself.** It says what the type of a field allows only where it reads the field first, and a comparison with one constant decides the one with another.
5. **A path that the precondition excludes ends where the precondition is assumed.** Before, the method was followed there as well, once for each way in which one of the references the rule names could be `null`.
6. **The library looks up what a path knows** before it calls `omega`, which would go through every way in which each of the answers can be no. First it looks up single comparisons (`sel_compared`), then the answers of joined calls, also where the rule
   writes them in another way (`sel_answered`, [ADR-28](ADR-28-length-and-characters.md)). What the path knows is put in as true or false, and an equation never replaces one side by the other: on a path that cannot be taken a fact can be `x = x + 1`, and rewriting with it
   does not end. Lean then gives up on the whole proof, also inside `try`. `sel_or_fail` around these steps makes that a step that failed.

`joinVC_sound` in `Correct.lean` proves the first two points, whatever is counted, `given_sound` and `prune_sound` in `Values.lean` the fifth, and `conditions_sound` still ends in the same statement, so nothing here is trusted. If the C# side counted wrongly, a method would be refused or its proof would take too long.

## Limits

- Branches of the method itself (except those of [ADR-56](ADR-56-branches-that-meet.md)), and those in a called method that returns a number or an object, stores something or can throw, still multiply the paths.
- A string literal is an object that the method makes. So the comparison with a literal is joined, but a method that contains literals is not: each of its answers adds a path to the caller, and calling several such methods one after the other multiplies them.
- A question four calls deep is not joined, and neither is one that handles an exception itself.
- The ways in which the references of a precondition can be `null` are not paths of the method and not counted. They end early, but `b.F1 != null && ... && b.F10 != null` still has 1024 of them, and Lean goes through each.
- As before, a path that ends at a null reference is not counted as one more path of the method that reads the reference.

## How it is checked

- Unit tests of the count: a question asked ten times is covered, and the same caller is refused if the called method returns a number, stores, makes an object, can throw because of a number, handles an exception, is virtual or goes four calls deep. Branches of the caller stay apart if their sides do more than compute, and so do the paths of a handler for each question in its `try`.
- `ConformanceExamples.lean` folds a path that fails and one that leaves something to show.
- `ProgramRuleTests` proves a chain of eight texts, three of them in a called method, as the answer and as the condition of an exception, and a chain of numbers in a loop, and finds the missing text. It proves six questions about objects that could be `null`, and questions whose `NullReferenceException` the rule names or the method handles, and refutes a rule that does not name it.
- `samples/Programs/Deliveries.cs` has such a chain, proven, and refuted if one text is missing.
