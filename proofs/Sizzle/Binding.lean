import Sizzle.Expr
import CIL.Verification

/-!
# Theorem binding (LS-20)

`Contract.Obligation` is the required type of a contract rule over an extracted
CIL method. From checked contract data and the extracted entry point the pipeline generates
a hull theorem of exactly this type and has it checked by `leancil verify`. A
candidate lemma closes the hull theorem only if its own type matches the required
type; a proof of `True`, a theorem about a single input, a stronger
precondition or a different method fail the kernel's type check.

The obligation reads (section 17 of the implementation plan):

    For every admissible input x in the fixed profile,
      precondition(x)  =>  there are enough steps and a result y
      such that the extracted method successfully returns y and postcondition(x, y) holds.

A statement only for the case of a normal return would admit programs that always throw;
therefore the obligation demands the successful execution itself.
-/

namespace Sizzle

open CIL.Safety

/-- Encoding of a contract value as a CIL stack value. On the evaluation stack `bool` is
    an `int32` with 0 or 1. -/
def Val.toCil : Val → Value
  | .bool b => .scalar (.i32 (if b then 1 else 0))
  | .int32 bits => .scalar (.i32 bits)
  | .int64 bits => .scalar (.i64 bits)

/-- The required type of a rule: total correctness of the method `method` of `program`
    with respect to the contract, for all well-typed inputs and with empty caller memory. -/
def Contract.Obligation (contract : Contract) (program : CIL.Program) (method : Nat) : Prop :=
  ∀ args : List Val, args.map Val.ty = contract.params →
    Holds args none contract.requires →
    ∃ fuel final result,
      invoke program fuel method (args.map Val.toCil) Memory.empty = .ok (final, [result.toCil]) ∧
      result.ty = contract.returns ∧
      Holds args (some result) contract.ensures

/-- The precondition is satisfiable: at least one well-typed input lies within the contract
    (LS-25). Without this evidence a rule with a contradictory precondition would be vacuously
    true. -/
def Contract.Satisfiable (contract : Contract) : Prop :=
  ∃ args : List Val, args.map Val.ty = contract.params ∧ Holds args none contract.requires

end Sizzle
