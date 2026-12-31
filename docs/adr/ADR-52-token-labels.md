# ADR-52. Number the tokens that no body names

Accepted (2026-12-30). Amends [ADR-19](ADR-19-reuse-per-method.md), which left open that moved tokens cost their proofs.

## Context

A metadata token is the number of a row. A new method moves the tokens of every method behind it, and the proof file of a rule about objects or calls names tokens. So a method that has nothing to do with a rule could cost its proof.

Most of these tokens occur only in the tables of the proof file and tie their entries together. ADR-19 did not number tokens anew because Lean would then check bytes that are not in the DLL. That does not hold for a token that is in no bytes.

## Decision

1. The set of tokens in bytes is every value that four bytes in a row form in a body of the program, headers and exception tables included. That is more than the operands on purpose: nothing has to be decoded, and one too many only costs a number.
2. Every other token gets the next number from `0x71000001` on, in the order in which the section `Extracted` names them. `0` stays, and so does everything from `0x70000000` on: these are numbers of the model, with which Lean computes ([`SyntheticTokens`](../../src/Selvage.Backend.Lean/SyntheticTokens.cs)).
3. If a body holds a number from `0x71000000` to `0x71FFFFFF`, all tokens of the file stay as they are in the DLL.
4. [`TokenLabels`](../../src/Selvage.Backend.Lean/TokenLabels.cs) is computed from the program alone, so that the run, the decision and `selvage check` write the same file. The tables, the contract, the admitted input and the questions for hints take every token from it. What works on the DLL keeps the real tokens.

## Why this is sound

Lean reads the bytes of the DLL as before. A token in these bytes is never renamed, so Lean finds the same entry for an operand. Different tokens get different numbers, and no number is a token of the DLL or of the model. What an entry says about the DLL was trusted before and is trusted now ([soundness.md](../soundness.md)). The proof library, the statement, the axioms and the lock are unchanged.

A forgotten place would be dangerous: an override with the token of the DLL next to a class with a new number would not be found, and the model would run the method of the base class. Therefore the writer of the tables gets one function and no other way to write a token, and the tests search every proof file they produce for a token that neither has a number nor is in the bytes, without asking `TokenLabels`.

## Consequences

- A rule whose IL names no token of the assembly keeps its proof when members are added anywhere. A rule whose IL calls a method, creates an object, reads a field or uses a type of the assembly keeps it as long as the tokens of these do not move, and so does one with local variables as long as the token of their signature in the header does not move. The rest is a matter for [issue 200](https://github.com/simon-ai-labs/selvage/issues/200).
- Every digest in `selvage.proofs.json` about a program changes once.
- The numbers in the tables are not those of `ildasm` any more. The comments in the proof file name every entry.
