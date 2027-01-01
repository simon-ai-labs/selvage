# ADR-62 - Questions for a key: sets and dictionaries

**Status:** accepted and implemented (2026-12-31). Extends [ADR-61](ADR-61-lists-in-fields-and-interfaces.md). **The trusted model changes:** `Model.lean` has an unknown function for the answers of a collection and two calls that ask it, `Decode.lean` reads the call that also writes a local variable, `Paths.lean` knows
the new instruction, and in `Rule.lean` a clause can ask a collection for a key. No axiom and not the lock changes. There is a new assumption, A45.

## Context

"Is the name in the set", "what is the price of this country": such questions decide much in everyday code, and every one of them was `SEL1101` ([issue 117](https://github.com/simon-ai-labs/selvage/issues/117)). A model of the content of a hash table would be large, and rules that only ask do not need it.

## Decision

1. **The model knows the answers, not the content.** For each collection there is a function from keys to answers. The proof holds for every such function, so it holds for the one that the collection really has. Asking twice for the same key gives the same answer, in the method and in the rule; that is all a rule about questions needs.
2. **Described are the questions that change nothing:** `Contains` of `HashSet<T>`, `IReadOnlySet<T>` and `List<T>`; `ContainsKey`, the indexer and `TryGetValue` of `Dictionary<K, V>` and `IReadOnlyDictionary<K, V>`. In a clause all but `TryGetValue`, which C# does not allow there in this form. The collection is a parameter or stands in a field.
3. **Keys** are integers, `bool`, `char`, enums and strings, because there the number of the key in the model says when two keys are equal. Strings are compared by content ([ADR-21](ADR-21-strings-by-content.md)). With another comparer, such as one that ignores case, more keys have the same answer; the proof holds there too, because it never says
   that two different keys have different answers. In a clause a key is a constant, a parameter, a field or the result, and not of the type `uint` or `ulong`.
4. **Values** of a dictionary are `int`, `long` or an enum over them. A dictionary with other values can be asked with `ContainsKey` only.
5. **`TryGetValue` writes the value into a local variable, and 0 if the key is missing.** The local must not be read through its address elsewhere; otherwise the method stays `SEL1101`.
6. **Exceptions.** A null reference to the collection ends in `NullReferenceException`. A null key ends in `ArgumentNullException` for a dictionary; what a set or a list says about null is not described, and the rule stays open. A missing key at the indexer ends in an exception without a name in the model: that it does not happen is proven, which one it is is not.
7. **Behind the two interfaces the model takes a collection of .NET for granted** (A45). If a type of the verified assembly implements the interface, the question is refused, as in ADR-61: `SEL1101` in the code, `SEL1001` in a clause.

8. **`GetValueOrDefault` of `CollectionExtensions`** (2027-01-01, [issue 565](https://github.com/simon-ai-labs/selvage/issues/565)), with and without a value for a missing key, is written down as IL around the two questions, as `ContainsKey` is. For a null dictionary it ends in `ArgumentNullException`, not in `NullReferenceException`,
   because the method is static and checks its parameter (source of the runtime: CollectionExtensions.cs). **What is trusted grows by these two descriptions in the extractor;** the proof library, the axioms and the lock do not change. Keys and values are those of points 3 and 4, and point 7 holds. In a clause it stays outside: `map.ContainsKey(k) ? r == map[k] : r == 0` says the same.
9. **Since [ADR-81](ADR-81-lists-a-method-makes.md) a method can change a list.** One answer for the whole run is then wrong for `List<T>.Contains`, so a program that asks a `List<T>` and changes one with the same entries is refused (`SEL1101`).

## Considered

- **A model of the entries.** It would allow rules about `Add` and `Count`, and needs a theory of finite maps, equality of keys by a comparer and changes seen through every reference to the collection. Not now.
- **`List<T>.Contains` as a search through the entries.** It would connect the answer with `Count` and `list[0]`. It needs a loop over an unknown number of entries for every question. Not now; see the limits.

## Limits

- **Changing a collection stays outside:** `Add`, `Remove`, `d[key] = value`. So do `Count` of a set or a dictionary, `foreach`, `ContainsValue`, `Keys` and `Values`, and a set or a dictionary as a result.
- `ISet<T>`, `IDictionary<K, V>`, `SortedSet<T>`, `FrozenSet<T>` and the immutable collections stay outside, as do keys of `Nullable<T>`, floating point, `object` or a class.
- A list does not know its own entries: that `list.Contains(list[0])` is true is not proven.
- `Spec.Old(set.Contains(x))` asks the set that stood in the place at the start. The model has no changes of a content, so the answers are those of the whole call.
- The search for counterexamples makes a `HashSet<T>`, `List<T>` or `Dictionary<K, V>` with the keys the rule and the inputs name, up to six.

## How it is checked

- `ProgramModelTests.QuestionsForAKeyAreAnsweredInTheModelAsOnTheRuntime` runs methods over sets, lists and dictionaries in the model and on the .NET runtime, compiled with and without optimization, also with null, a missing key and a null key.
- `ProgramRuleTests.QuestionsForAKeyAreProvenAndRefuted` proves and refutes rules with the real prover, and shows what stays open.
- Unit tests: how a clause is bound and what is refused where, which calls are described, and the neighbours: a class of the assembly behind the interface, other keys and values, calls that change something.
- `samples/Programs/Tariffs.cs`: a set and a dictionary in fields and a set behind an interface, proven, and refuted where one question is missing.
