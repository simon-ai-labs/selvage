---
name: sizzle-proof
description: Schreibt oder repariert den Lean-Beweis zu einer Sizzle-Regel an einer C#-Methode ([Rule], [Requires], [Ensures]) und laesst ihn gegen die gebaute DLL pruefen, bis die Regel Proven ist oder ehrlich als offen gemeldet wird. Verwenden, wenn der Build SZ3001 "nicht bewiesen" meldet, wenn eine neue Regel einen Beweis braucht oder wenn ein Vertrag geaendert wurde.
---

# Beweis fuer eine Sizzle-Regel

Ziel: Die Regel an der Methode erscheint im Build als bewiesen. Du schreibst nur Lean unter
`proofs/`; den Vertrag an der Methode aenderst du nicht, um einen Beweis zu erleichtern.

## Harte Regeln

- Kein `sorry`, `axiom`, `native_decide`, `macro`, `syntax`, `notation`, `unsafe`. Die
  Quelltextregel (SZ4011) lehnt das ab, und es waere kein Beweis.
- Den Vertrag ([Requires], [Ensures]), die Fachfaelle ([Example]) und `proofs/Sizzle/`,
  `proofs/Spec/` nicht anfassen. Wenn die Regel fuer den Code falsch ist, sag das, statt sie
  abzuschwaechen.
- Meldet der Build `widerlegt` (SZ2001, SZ2002), dann ist der Code oder die Regel falsch. Kein
  Beweis kann das beheben. Berichte den Gegenfall und hoere auf.
- Gelingt der Beweis nicht, lass die Regel offen und berichte den letzten Lean-Stand. Schalte
  nicht `SizzleUnproved` ein; das entscheidet der Mensch.

## Ablauf

1. **Regel und Ziel lesen.** Methode mit `[Rule("ID")]` oeffnen. Der Beweis heisst nach
   Konvention `<Assembly>.<Methode>.obligation` und liegt in `proofs/<Assembly>/<Methode>.lean`,
   ausser `[Rule(..., Proof = "...")]` nennt etwas anderes. Ein neues Verzeichnis unter `proofs/`
   braucht einen `[[lean_lib]]`-Eintrag in `proofs/lakefile.toml`.

2. **Solltyp holen.** Auf dem Pruefer (Linux, siehe `docs/quickstart.md`):

   ```bash
   sizzle emit-lean --contracts <Projekt.csproj> --framework net11.0 --rule <ID>
   ```

   Die Ausgabe ist die Definition `contract`. Kopiere sie unveraendert in die Beweisdatei. Der
   verlangte Satz ist `theorem obligation : contract.Obligation Extracted.program 0`. Weicht die
   Kopie vom Vertrag ab, scheitert die Pruefung mit "Type mismatch".

3. **Vorlage waehlen.** `proofs/Invoice/Outstanding.lean` zeigt das Muster fuer Arithmetik mit
   einer Verzweigung, `proofs/Invoice/Gross.lean` das fuer eine gepruefte Addition,
   `proofs/FilingCil/Decide.lean` das fuer viele Verzweigungen ueber einen endlichen Bereich.
   Zwei Schichten:
   - `returns`: fuehrt die extrahierten Instruktionen symbolisch aus. Je Verzweigung der Methode
     ein `by_cases` in der Reihenfolge der IL-Spruenge, dann
     `refine ⟨CIL.executionBound Extracted.program 0, ?_, <Ergebnis>, ?run, ?value⟩` und
     `case run => cil_checked_steps [<Fakten>]`. Fuer `checked`-Arithmetik zuerst mit `omega`
     zeigen, dass das Ergebnis im Wertebereich liegt (`CIL.checkedValues_sub_signed_i64` und
     Verwandte).
   - `obligation`: `intro args typed pre`, Argumente mit `args_int64_int64` (oder dem passenden
     Lemma aus `proofs/Sizzle/Tactics.lean`) zerlegen, `sz_unfold at pre`, Fakten mit
     `sz_arith` gewinnen, `returns` anwenden, am Ende `sz_unfold` und `sz_arith`.

4. **Pruefen und iterieren.** Der schnellste Kreis zeigt offene Ziele mit Kontext:

   ```bash
   leancil extract <Dll> '<Typ>::<Methode>(<Parameter>)' /tmp/x
   leancil verify /tmp/x --proof proofs/<Assembly>/<Methode>.lean --proof-root proofs \
     --theorem <Assembly>.<Methode>.obligation --goals
   ```

   Lies die Ziele, ergaenze den Beweis, wiederhole. Bleibt ein Ziel nach mehreren Versuchen
   stehen, pruefe, ob die Verzweigungsfakten in der Reihenfolge und Richtung der IL-Spruenge
   uebergeben werden (`leancil` nennt die Instruktion, an der es haengt).

5. **Im Build bestaetigen.**

   ```bash
   dotnet build <Projekt.csproj> -c Release -p:SizzleVerifyOnBuild=true
   ```

   Fertig ist die Aufgabe erst, wenn dieser Build ohne SZ-Meldung durchlaeuft und
   "alle Regeln von <Projekt> sind ... bewiesen" ausgibt.

## Bericht

Nenne die Regel, die Beweisdatei, das Ergebnis des Builds und die von Lean gemeldeten Axiome
(erlaubt sind nur `propext`, `Quot.sound`, `Classical.choice`). Wenn offen: welches Ziel fehlt
und was du versucht hast.
