-- Research note, not part of the product: Selvage neither ships nor reads this file. See ../dotnet-sources.de.md.
import Std.Tactic.BVDecide
/-!
A SAT solver as a source of counterexamples (never as a proof). Both `example`s fail on purpose and print the
input: the constant hidden in an IL body, and the overflow of `RecordManager.NewCapacity`
(src/libraries/System.Data.Common/src/System/Data/RecordManager.cs:78). The last theorem shows why
`bv_decide` cannot carry a proof here: it depends on an axiom of its own.
-/
example (x : BitVec 64) : (if x = 123456789012#64 then 0#64 else x) = x := by bv_decide
example (c : BitVec 32) : c.sle (if c.slt 128#32 then 128#32 else c + c) := by bv_decide
theorem axiomatic (x y : BitVec 32) : x &&& y ≤ x := by bv_decide
#print axioms axiomatic
