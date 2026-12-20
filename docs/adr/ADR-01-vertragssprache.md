# ADR-01 · Vertrag an der Methode, Pruefung im Build

**Status:** angenommen; ersetzt die erste Fassung (getrenntes Vertragsprojekt mit Katalogdatei)

**Entscheidung.** Eine Regel steht als Attribut an der Methode, die sie betrifft: `[Rule]`,
`[Requires]`, `[Ensures]`, `[Example]`. `dotnet build` prueft sie gegen die gerade gebaute DLL.
Ein gescheiterter Nachweis ist ein Build-Fehler an der Methode. Vorbild ist Anthropics Sprache
Rattle, in der Code und Beweis gemeinsam gebaut werden.

**Was sich gegenueber dem Umsetzungsplan aendert.**
- Der Plan sah ein separates Vertragsprojekt und einen von Hand gepflegten, geschuetzten Katalog
  vor. Das trennt Regel und Code und macht die Pruefung zu einem Schritt neben der Entwicklung.
- Jetzt ist der Quelltext die einzige Quelle. Die Sollmenge (jede Methode mit `[Rule]`) wird bei
  jedem Lauf abgeleitet; ihre Version ist ein Hash ueber alle Regeln.
- Die Schreibweise `Verify.For(...).Rule(...)` in einem eigenen Projekt bleibt als zweite Form
  erhalten (`tests/fixtures/Invoice.Contracts`) und ergibt dieselbe Vertragsdarstellung.

**Was dabei verloren geht, und der Ersatz.** Der geschuetzte Katalog verhinderte, dass jemand
Code und Regel gemeinsam abschwaecht. Mit dem Vertrag im Quelltext leistet das nur noch das
Review der Aenderung: Eine geaenderte Regel ist im Diff sichtbar, und der alte Nachweis wird
ungueltig (SZ4017, SZ3001). `sizzle catalog` schreibt die abgeleitete Sollmenge als Datei, wenn
ein Review sie getrennt sehen will.

**Unveraendert.** Der Beweis kann nicht waehlen, was er zeigt: Sizzle erzeugt den Solltyp aus
dem Vertrag ([spec/contract-ir-v1.md](../../spec/contract-ir-v1.md)), und das Beweislemma muss
genau diesen Typ haben. Regeln ueber Zustandsautomaten verweisen mit
`[Rule(..., Statement = "Spec....")]` auf eine geschuetzte Lean-Definition unter `proofs/Spec/`.

**Technik.** Der Binder senkt die Attribute in dieselbe Aufrufkette ab, die er fuer die zweite
Schreibweise schon versteht, und bildet jede Meldung zeichengenau auf das Attribut zurueck. Der
Build uebergibt der Pruefung ausdruecklich die DLL, die er selbst erzeugt hat.

**Gegenproben.** `samples/Invoice/Acceptance/run.sh` (Fehlervarianten brechen den Build an der
Methode ab; geaenderter Vertrag macht den Nachweis ungueltig), `tests/adversarial/Statement/run.sh`
(fremder oder schwaecherer Satz ergibt nie `Proven`).
