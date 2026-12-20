import CIL.Verification
import Filing.Encoding

/-!
# Geschuetzte Sollaussagen des Prozesspiloten (LS-39, LS-40)

Der Katalog verweist fuer F01 bis F07 auf die Definitionen dieses Moduls. Jede Aussage verbindet
drei Dinge: das Verhalten der kompilierten Methode fuer alle Eingaben, die Uebereinstimmung der
Ganzzahlfunktion mit dem Fachmodell und die jeweilige Regel des Modells. Die Ebene ist deshalb
`CilRefinement`. Aenderungen an dieser Datei aendern die Bedeutung der Pflichtregeln und
brauchen eine fachliche Freigabe.
-/

namespace Spec.Filing

open CIL.Safety
open _root_.Filing

/-- Die Methode `method` von `program` liefert fuer **alle** Paare von 32-Bit-Eingaben
    erfolgreich genau den Wert der Ganzzahlfunktion `decideInt`. Sie wirft nie und laeuft immer
    zu Ende; ungueltige Eingaben sind eingeschlossen. -/
def Implements (program : CIL.Program) (method : Nat) : Prop :=
  ∀ state action : BitVec 32, ∃ fuel final, ∃ result : BitVec 32,
    invoke program fuel method [.scalar (.i32 state), .scalar (.i32 action)] Memory.empty =
      .ok (final, [.scalar (.i32 result)]) ∧
    result.toInt = decideInt state.toInt action.toInt

/-- Einzelschritt und Bereichsaussage: Auf jeder zulaessigen Kodierung stimmt die
    Ganzzahlfunktion mit dem Modell ueberein, und jede andere Eingabe ergibt den Fehlerwert. -/
def Agrees : Prop :=
  (∀ s a, Valid s → decideInt (encState s) (encAction a) = encOutput (step s a)) ∧
  (∀ x y, decState x = none ∨ decAction y = none → decideInt x y = -1)

/-- Der Uebergangssatz: die kompilierte Methode setzt das Fachmodell um. -/
def Refines (program : CIL.Program) (method : Nat) : Prop := Implements program method ∧ Agrees

def F01 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F01
def F02 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F02
def F03 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F03
def F04 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F04
def F05 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F05
def F06 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F06
def F07 (program : CIL.Program) (method : Nat) : Prop := Refines program method ∧ Rules.F07

/-- Der modellseitige Teil des Uebergangssatzes ist unabhaengig vom Programm bewiesen. -/
theorem agrees : Agrees := ⟨decideInt_step, decideInt_invalid⟩

end Spec.Filing
