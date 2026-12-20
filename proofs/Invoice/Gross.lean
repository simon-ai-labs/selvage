import Extracted.Amounts_Gross_34c86f73
import CIL.Verification
import CIL.Safety.SymbolicExecution
import Sizzle.Tactics

/-!
# I03 · Bruttosumme

`Invoice.Amounts.Gross(long net, long vat)` liefert fuer `net, vat >= 0` und
`net <= MaxInt64 - vat` erfolgreich `net + vat`. Die Vorbedingung prueft zuerst `vat >= 0`;
danach kann `MaxInt64 - vat` nicht ueberlaufen, und die gepruefte Addition bleibt darstellbar.
-/

open CIL.Safety
open CIL (W64)
open Sizzle

namespace Invoice.Gross

/-- Der Vertrag I03, wie ihn `sizzle emit-lean` aus dem Vertragsprojekt ausgibt. -/
def contract : Contract where
  params := [.int64, .int64]
  returns := .int64
  requires :=
    .binary .and false
      (.binary .and false
        (.binary .ge false (.param 0 .int64) (.const (.int64 0)))
        (.binary .ge false (.param 1 .int64) (.const (.int64 0))))
      (.binary .le false (.param 0 .int64)
        (.binary .sub false (.const (.int64 9223372036854775807)) (.param 1 .int64)))
  ensures :=
    .binary .eq false (.result .int64) (.binary .add true (.param 0 .int64) (.param 1 .int64))

theorem returns (net vat : W64) (hn : 0 ≤ net.toInt) (hv : 0 ≤ vat.toInt)
    (bound : net.toInt + vat.toInt ≤ 9223372036854775807) :
    ∃ fuel final, ∃ result : W64,
      invoke Extracted.program fuel 0 [.scalar (.i64 net), .scalar (.i64 vat)] Memory.empty =
        .ok (final, [.scalar (.i64 result)]) ∧
      result.toInt = net.toInt + vat.toInt := by
  have fits : -2 ^ 63 ≤ net.toInt + vat.toInt ∧ net.toInt + vat.toInt < 2 ^ 63 := by omega
  have checked := CIL.checkedValues_add_signed_i64 fits
  refine ⟨CIL.executionBound Extracted.program 0, ?_, net + vat, ?run, ?value⟩
  case run => cil_checked_steps [checked]
  case value =>
    rw [BitVec.toInt_add]
    simp only [Int.bmod_def]; omega

#print axioms returns

theorem obligation : contract.Obligation Extracted.program 0 := by
  intro args typed pre
  obtain ⟨net, vat, rfl⟩ := args_int64_int64 typed
  have rn := toInt_range_64 net
  have rv := toInt_range_64 vat
  simp only [contract] at pre
  sz_unfold at pre
  obtain ⟨⟨hn, hv⟩, bound⟩ := pre
  have exact : (BitVec.ofInt 64 (9223372036854775807 - vat.toInt)).toInt = 9223372036854775807 - vat.toInt :=
    toInt_ofInt_64 (by omega)
  have sum : net.toInt + vat.toInt ≤ 9223372036854775807 := by
    simp (disch := omega) only [ite_eq_left, Except.ok.injEq, Val.bool.injEq, decide_eq_true_eq, exact] at bound
    omega
  obtain ⟨fuel, final, result, run, value⟩ := returns net vat hn hv sum
  refine ⟨fuel, final, .int64 result, run, rfl, ?_⟩
  simp only [contract]
  sz_unfold
  sz_arith

#print axioms obligation

end Invoice.Gross
