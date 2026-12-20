# ADR-01 · Vertrag an der Methode, Pruefung im Build

**Status:** angenommen; ersetzt die erste Fassung (getrenntes Vertragsprojekt mit Katalogdatei)

**Entscheidung.** Eine Regel steht in der Methode, die sie betrifft: `[Verify]` markiert sie,
`Spec.Requires` und `Spec.Ensures` am Anfang des Rumpfs sind der Vertrag (zweite Fassung nach
Paket 2.1; die erste nutzte Attribute mit Zeichenketten und handgeschriebene Beweise, beides ist
entfernt). `dotnet build` erzeugt den Beweis und prueft ihn gegen die gerade gebaute DLL.
Ein gescheiterter Nachweis ist ein Build-Fehler an der Methode. Vorbild ist Anthropics Sprache
Rattle, in der Code und Beweis gemeinsam gebaut werden.

**Was sich gegenueber dem Umsetzungsplan aendert.**
- Der Plan sah ein separates Vertragsprojekt und einen von Hand gepflegten, geschuetzten Katalog
  vor. Das trennt Regel und Code und macht die Pruefung zu einem Schritt neben der Entwicklung.
- Jetzt ist der Quelltext die einzige Quelle. Die Sollmenge (jede Methode mit `[Verify]`) wird bei
  jedem Lauf abgeleitet; ihre Version ist ein Hash ueber alle Regeln.
- Die Schreibweise `Verify.For(...).Rule(...)` in einem eigenen Projekt bleibt als zweite Form
  erhalten (`tests/fixtures/Invoice.Contracts`) und ergibt dieselbe Vertragsdarstellung.

**Was dabei verloren geht, und der Ersatz.** Der geschuetzte Katalog verhinderte, dass jemand
Code und Regel gemeinsam abschwaecht. Mit dem Vertrag im Quelltext leistet das nur noch das
Review der Aenderung: Eine geaenderte Regel ist im Diff sichtbar, und der alte Nachweis wird
ungueltig (SIZ4017, SIZ3001). `sizzle catalog` schreibt die abgeleitete Sollmenge als Datei, wenn
ein Review sie getrennt sehen will. `sizzle approve` haelt die Pflichtregeln in
`sizzle.required.json` fest; verschwindet eine davon, sperrt `SIZ4003`.

**Unveraendert.** Der Beweis kann nicht waehlen, was er zeigt: Sizzle erzeugt den Solltyp aus
dem Vertrag ([spec/contract-ir-v1.md](../../spec/contract-ir-v1.md)), und das Beweislemma muss
genau diesen Typ haben. Regeln ueber Zustandsautomaten stehen als `[Transition]` mit `Spec.State`
und `Spec.Step` ebenfalls in der Methode.

**Technik.** Der Binder senkt die Spec-Aufrufe in dieselbe Aufrufkette ab, die er fuer die zweite
Schreibweise schon versteht, und bildet jede Meldung auf die Stelle im Ausdruck zurueck. Der
Build uebergibt der Pruefung ausdruecklich die DLL, die er selbst erzeugt hat.

**Gegenproben.** `samples/Invoice/Acceptance/run.sh` (jede Fehlervariante bricht den Build mit einem
Gegenfall ab), `tests/Sizzle.Tests/EvaluatorTests.cs`
(ein Nachweis fuer einen fremden Satz wird mit `SIZ4012` abgelehnt).
