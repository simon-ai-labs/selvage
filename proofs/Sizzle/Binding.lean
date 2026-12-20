import Sizzle.Expr
import CIL.Verification

/-!
# Satzbindung (LS-20)

`Contract.Obligation` ist der Solltyp einer Vertragsregel ueber einer extrahierten
CIL-Methode. Die Pipeline erzeugt aus geprueften Vertragsdaten und dem extrahierten Einstieg
einen Huellsatz genau dieses Typs und laesst ihn durch `leancil verify` pruefen. Ein
Kandidatenlemma schliesst den Huellsatz nur, wenn sein eigener Typ mit dem Solltyp
uebereinstimmt; ein Beweis von `True`, ein Satz ueber eine einzelne Eingabe, eine staerkere
Vorbedingung oder eine andere Methode scheitern an der Typpruefung des Kernels.

Die Verpflichtung lautet (Abschnitt 17 des Umsetzungsplans):

    Fuer jede zulaessige Eingabe x im festgelegten Profil gilt
      Vorbedingung(x)  =>  es gibt genuegend Schritte und ein Ergebnis y,
      sodass die extrahierte Methode erfolgreich y liefert und Nachbedingung(x, y) gilt.

Eine Aussage nur fuer den Fall einer normalen Rueckgabe liesse immer werfende Programme zu;
deshalb fordert die Verpflichtung die erfolgreiche Ausfuehrung selbst.
-/

namespace Sizzle

open CIL.Safety

/-- Kodierung eines Vertragswertes als CIL-Stapelwert. `bool` ist auf dem Auswertungsstapel
    ein `int32` mit 0 oder 1. -/
def Val.toCil : Val → Value
  | .bool b => .scalar (.i32 (if b then 1 else 0))
  | .int32 bits => .scalar (.i32 bits)
  | .int64 bits => .scalar (.i64 bits)

/-- Der Solltyp einer Regel: totale Korrektheit der Methode `method` von `program`
    bezueglich des Vertrags, fuer alle typgerechten Eingaben und mit leerem Aufruferspeicher. -/
def Contract.Obligation (contract : Contract) (program : CIL.Program) (method : Nat) : Prop :=
  ∀ args : List Val, args.map Val.ty = contract.params →
    Holds args none contract.requires →
    ∃ fuel final result,
      invoke program fuel method (args.map Val.toCil) Memory.empty = .ok (final, [result.toCil]) ∧
      result.ty = contract.returns ∧
      Holds args (some result) contract.ensures

/-- Die Vorbedingung ist erfuellbar: mindestens ein typgerechter Eingang liegt im Vertrag
    (LS-25). Ohne diesen Nachweis waere eine Regel mit widerspruechlicher Vorbedingung leer
    wahr. -/
def Contract.Satisfiable (contract : Contract) : Prop :=
  ∃ args : List Val, args.map Val.ty = contract.params ∧ Holds args none contract.requires

end Sizzle
