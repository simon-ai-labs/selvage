import Extracted.Amounts_Outstanding_e41b3435
import CIL.Verification
import CIL.Safety.SymbolicExecution
import CIL.Safety.LoopObligations
import Sizzle.Tactics

/-!
# I01 · Restbetrag (LS-07)

`Invoice.Amounts.Outstanding(long total, long paid)` liefert fuer `total, paid >= 0`
erfolgreich `max(0, total - paid)`.

Der Beweis hat zwei Schichten:

* `returns` fuehrt die extrahierten Instruktionen symbolisch aus, fuer beide Zweige, und
  schliesst den Ueberlauf der geprueften Subtraktion unter den Voraussetzungen aus;
* `obligation` verbindet dieses Ergebnis mit dem Vertrag in Vertragsdarstellung.

Der Katalog ordnet der Regel I01 das Lemma `Invoice.Outstanding.obligation` zu. Die Pipeline
erzeugt den Solltyp unabhaengig aus `contract.ir.json`; `contract` unten ist nur die Kopie,
gegen die dieser Beweis gefuehrt wurde. Weicht sie ab, scheitert der Huellsatz.
-/

open CIL.Safety
open CIL (W64)
open Sizzle

namespace Invoice.Outstanding

/-- Der Vertrag I01, wie ihn `sizzle emit-lean` aus dem Vertragsprojekt ausgibt. -/
def contract : Contract where
  params := [.int64, .int64]
  returns := .int64
  requires :=
    .binary .and false
      (.binary .ge false (.param 0 .int64) (.const (.int64 0)))
      (.binary .ge false (.param 1 .int64) (.const (.int64 0)))
  ensures :=
    .binary .and false
      (.binary .ge false (.result .int64) (.const (.int64 0)))
      (.cond (.binary .ge false (.param 0 .int64) (.param 1 .int64))
        (.binary .eq false (.result .int64) (.binary .sub true (.param 0 .int64) (.param 1 .int64)))
        (.binary .eq false (.result .int64) (.const (.int64 0))))

/-- Die extrahierte Methode kehrt fuer nicht negative Eingaben erfolgreich zurueck und liefert
    den exakten Restbetrag auf mathematischen ganzen Zahlen. -/
theorem returns (total paid : W64) (ht : 0 ≤ total.toInt) (hp : 0 ≤ paid.toInt) :
    ∃ fuel final, ∃ result : W64,
      invoke Extracted.program fuel 0 [.scalar (.i64 total), .scalar (.i64 paid)] Memory.empty =
        .ok (final, [.scalar (.i64 result)]) ∧
      result.toInt = if paid.toInt < total.toInt then total.toInt - paid.toInt else 0 := by
  have rt := toInt_range_64 total
  have rp := toInt_range_64 paid
  by_cases branch : paid.toInt < total.toInt
  · have fits : -2 ^ 63 ≤ total.toInt - paid.toInt ∧ total.toInt - paid.toInt < 2 ^ 63 := by omega
    have checked := CIL.checkedValues_sub_signed_i64 fits
    refine ⟨CIL.executionBound Extracted.program 0, ?_, total - paid, ?run, ?value⟩
    case run => cil_checked_steps [branch, checked]
    case value =>
      rw [BitVec.toInt_sub, if_pos branch]
      simp only [Int.bmod_def]; omega
  · refine ⟨CIL.executionBound Extracted.program 0, ?_, 0, ?run, ?value⟩
    case run => cil_checked_steps [branch]
    case value => simp [branch]

#print axioms returns

/-- Der Vertrag I01 gilt fuer die extrahierte Methode. -/
theorem obligation : contract.Obligation Extracted.program 0 := by
  intro args typed pre
  obtain ⟨total, paid, rfl⟩ := args_int64_int64 typed
  simp only [contract] at pre
  sz_unfold at pre
  have rt := toInt_range_64 total
  have rp := toInt_range_64 paid
  have ht : 0 ≤ total.toInt := by sz_arith
  have hp : 0 ≤ paid.toInt := by sz_arith
  obtain ⟨fuel, final, result, run, value⟩ := returns total paid ht hp
  refine ⟨fuel, final, .int64 result, run, rfl, ?_⟩
  simp only [contract]
  sz_unfold
  sz_arith

#print axioms obligation

end Invoice.Outstanding
