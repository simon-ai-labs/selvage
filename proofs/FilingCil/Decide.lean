import Extracted
import CIL.Verification
import CIL.Safety.SymbolicExecution
import Sizzle.Tactics
import Spec.Filing
import Filing.Properties

/-!
# Uebergangssatz fuer `Filing.Core.Decide(int, int)` (LS-39)

`implements` zeigt fuer alle 2^64 Eingabepaare, dass die extrahierte Methode erfolgreich
zurueckkehrt und genau `Filing.decideInt` liefert:

* ausserhalb des Bereichs 0..11 und 0..5 fuehrt jeder der vier Bereichstests symbolisch zum
  Fehlerwert -1;
* innerhalb des Bereichs werden alle 72 Paare vollstaendig aufgezaehlt und die Instruktionen
  auf den konkreten Werten ausgefuehrt.

Zusammen mit `Spec.Filing.agrees` und den Modellsaetzen aus `Filing.Properties` entstehen die
sieben Sollaussagen F01 bis F07 des Katalogs.
-/

open CIL.Safety
open CIL (W32)
open Filing

namespace FilingCil.Decide

set_option maxHeartbeats 8000000 in
theorem implements : Spec.Filing.Implements Extracted.program 0 := by
  intro state action
  have rs := Sizzle.toInt_range_32 state
  have ra := Sizzle.toInt_range_32 action
  by_cases s0 : state.toInt < 0
  · refine ⟨CIL.executionBound Extracted.program 0, ?_, ?_, ?run, ?value⟩
    case run => cil_checked_steps [s0]
    case value => simp [decideInt, s0]
  by_cases s11 : state.toInt > 11
  · refine ⟨CIL.executionBound Extracted.program 0, ?_, ?_, ?run, ?value⟩
    case run => cil_checked_steps [s0, s11]
    case value => simp [decideInt, s11]
  by_cases a0 : action.toInt < 0
  · refine ⟨CIL.executionBound Extracted.program 0, ?_, ?_, ?run, ?value⟩
    case run => cil_checked_steps [s0, s11, a0]
    case value => simp [decideInt, a0]
  by_cases a5 : action.toInt ≤ 5
  case neg =>
    refine ⟨CIL.executionBound Extracted.program 0, ?_, ?_, ?run, ?value⟩
    case run => cil_checked_steps [s0, s11, a0, a5]
    case value => simp [decideInt, show action.toInt > 5 from by omega]
  have cs : state.toInt = 0 ∨ state.toInt = 1 ∨ state.toInt = 2 ∨ state.toInt = 3 ∨ state.toInt = 4 ∨
      state.toInt = 5 ∨ state.toInt = 6 ∨ state.toInt = 7 ∨ state.toInt = 8 ∨ state.toInt = 9 ∨
      state.toInt = 10 ∨ state.toInt = 11 := by omega
  have ca : action.toInt = 0 ∨ action.toInt = 1 ∨ action.toInt = 2 ∨ action.toInt = 3 ∨
      action.toInt = 4 ∨ action.toInt = 5 := by omega
  clear rs ra s0 s11 a0 a5
  rcases cs with h | h | h | h | h | h | h | h | h | h | h | h <;>
    rcases ca with g | g | g | g | g | g <;>
    (have es := Sizzle.eq_ofInt_32 h
     have ea := Sizzle.eq_ofInt_32 g
     clear h g
     subst es
     subst ea
     refine ⟨CIL.executionBound Extracted.program 0, ?_, ?_, ?run, ?value⟩
     case run => cil_checked_steps []
     case value => decide)

#print axioms implements

/-- Der Uebergangssatz: die kompilierte Methode setzt das Fachmodell um. -/
theorem refines : Spec.Filing.Refines Extracted.program 0 := ⟨implements, Spec.Filing.agrees⟩

theorem f01 : Spec.Filing.F01 Extracted.program 0 := ⟨refines, Filing.f01⟩
theorem f02 : Spec.Filing.F02 Extracted.program 0 := ⟨refines, Filing.f02⟩
theorem f03 : Spec.Filing.F03 Extracted.program 0 := ⟨refines, Filing.f03⟩
theorem f04 : Spec.Filing.F04 Extracted.program 0 := ⟨refines, Filing.f04⟩
theorem f05 : Spec.Filing.F05 Extracted.program 0 := ⟨refines, Filing.f05⟩
theorem f06 : Spec.Filing.F06 Extracted.program 0 := ⟨refines, Filing.f06⟩
theorem f07 : Spec.Filing.F07 Extracted.program 0 := ⟨refines, Filing.f07⟩

end FilingCil.Decide
