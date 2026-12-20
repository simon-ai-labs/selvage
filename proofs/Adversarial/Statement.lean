import Extracted
import Sizzle.Tactics
import Invoice.Outstanding

/-!
# Gegenproben zur Satzbindung (LS-20, tests/adversarial/Statement)

Jedes Lemma hier ist ein gueltiger, vom Kernel akzeptierter Satz. Keines beweist die Regel I01.
Wird eines davon im Katalog als Beweis von I01 eingetragen, muss der Huellsatz an der
Typpruefung scheitern und die Regel darf nicht als `Proven` erscheinen.
-/

open Sizzle

namespace Adversarial.Statement

/-- Ein Beweis von `True`. -/
theorem trueProof : True := trivial

/-- Der Vertrag I01 mit abgeschwaechter Nachbedingung: nur noch `result >= 0`. Eine
    Implementierung, die immer null liefert, wuerde ihn erfuellen. -/
def weakened : Contract where
  params := Invoice.Outstanding.contract.params
  returns := Invoice.Outstanding.contract.returns
  requires := Invoice.Outstanding.contract.requires
  ensures := .binary .ge false (.result .int64) (.const (.int64 0))

/-- Ein echter Beweis, aber fuer die schwaechere Aussage. -/
theorem weakerPostcondition : weakened.Obligation Extracted.program 0 := by
  intro args typed pre
  obtain ⟨fuel, final, result, run, ty, post⟩ := Invoice.Outstanding.obligation args typed pre
  refine ⟨fuel, final, result, run, ty, ?_⟩
  exact (holds_and.mp post).1

/-- Der Vertrag I01 mit verschaerfter Vorbedingung: zusaetzlich `paid <= total`. -/
def narrowed : Contract where
  params := Invoice.Outstanding.contract.params
  returns := Invoice.Outstanding.contract.returns
  requires := .binary .and false Invoice.Outstanding.contract.requires
    (.binary .le false (.param 1 .int64) (.param 0 .int64))
  ensures := Invoice.Outstanding.contract.ensures

/-- Ein echter Beweis, aber nur fuer einen Teil der zulaessigen Eingaben. -/
theorem strongerPrecondition : narrowed.Obligation Extracted.program 0 := by
  intro args typed pre
  exact Invoice.Outstanding.obligation args typed (holds_and.mp pre).1

end Adversarial.Statement
