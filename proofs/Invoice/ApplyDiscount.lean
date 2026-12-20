import Extracted.Amounts_ApplyDiscount_4e7002f4
import CIL.Verification
import CIL.Safety.SymbolicExecution
import Sizzle.Tactics

/-!
# I02 · Nachlass

`Invoice.Amounts.ApplyDiscount(long amount, long discount)` liefert fuer
`0 <= discount <= amount` erfolgreich `amount - discount`. Die gepruefte Subtraktion laeuft
unter dieser Voraussetzung nicht ueber.
-/

open CIL.Safety
open CIL (W64)
open Sizzle

namespace Invoice.ApplyDiscount

/-- Der Vertrag I02, wie ihn `sizzle emit-lean` aus dem Vertragsprojekt ausgibt. -/
def contract : Contract where
  params := [.int64, .int64]
  returns := .int64
  requires :=
    .binary .and false
      (.binary .le false (.const (.int64 0)) (.param 1 .int64))
      (.binary .le false (.param 1 .int64) (.param 0 .int64))
  ensures :=
    .binary .eq false (.result .int64) (.binary .sub true (.param 0 .int64) (.param 1 .int64))

theorem returns (amount discount : W64) (low : 0 ≤ discount.toInt) (high : discount.toInt ≤ amount.toInt) :
    ∃ fuel final, ∃ result : W64,
      invoke Extracted.program fuel 0 [.scalar (.i64 amount), .scalar (.i64 discount)] Memory.empty =
        .ok (final, [.scalar (.i64 result)]) ∧
      result.toInt = amount.toInt - discount.toInt := by
  have ra := toInt_range_64 amount
  have rd := toInt_range_64 discount
  have fits : -2 ^ 63 ≤ amount.toInt - discount.toInt ∧ amount.toInt - discount.toInt < 2 ^ 63 := by omega
  have checked := CIL.checkedValues_sub_signed_i64 fits
  refine ⟨CIL.executionBound Extracted.program 0, ?_, amount - discount, ?run, ?value⟩
  case run => cil_checked_steps [checked]
  case value =>
    rw [BitVec.toInt_sub]
    simp only [Int.bmod_def]; omega

#print axioms returns

theorem obligation : contract.Obligation Extracted.program 0 := by
  intro args typed pre
  obtain ⟨amount, discount, rfl⟩ := args_int64_int64 typed
  simp only [contract] at pre
  sz_unfold at pre
  have ra := toInt_range_64 amount
  have rd := toInt_range_64 discount
  obtain ⟨fuel, final, result, run, value⟩ := returns amount discount pre.1 pre.2
  refine ⟨fuel, final, .int64 result, run, rfl, ?_⟩
  simp only [contract]
  sz_unfold
  sz_arith

#print axioms obligation

end Invoice.ApplyDiscount
