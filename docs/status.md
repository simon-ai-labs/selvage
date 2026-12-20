# Stand des Piloten gegen den Umsetzungsplan

Stand: 2026-12-20, Branch `feat/pilot-g01-g12`. Diese Seite nennt, was gebaut und geprueft ist und
was fehlt.

**Abweichung vom Plan:** Regeln stehen als Attribute an der Methode und werden im Build geprueft;
das getrennte Vertragsprojekt und der von Hand gepflegte Katalog des Plans entfallen
([ADR-01](adr/ADR-01-vertragssprache.md)). Zeitplan, Personentage und Freigaben des Plans sind hier nicht abgebildet.

## Geprueft

| Etappe | Ergebnis | Wie geprueft |
|---|---|---|
| G01 Werkzeugstand | LeanCIL an fester Revision gebaut, Add-Beispiel von LeanCIL verifiziert, `eng/toolchain.lock.json` | `leancil verify`, `sizzle doctor` |
| G02 Machbarkeit | `Invoice.Amounts.Outstanding` mit CIL-Satz ueber alle Eingaben | `sizzle verify`, Regel I01 |
| G03 Vertraege | Attribute an der Methode, Binder, IR v1, Analyzer SZ1001 bis SZ1010 mit zeichengenauer Fundstelle | 34 Tests |
| G04 Satzbindung | Erzeugter Solltyp, Huelle, vier Gegenproben | `tests/adversarial/Statement/run.sh` |
| G05 Nachweis und Freigabe | Sollmenge aus dem Quelltext, Nachweisformat, Soll-Ist-Abgleich, Berichte, CLI | 106 Tests |
| Pruefung im Build | `dotnet build -p:SizzleVerifyOnBuild=true` prueft die gebaute DLL; Fehler erscheinen an der Methode; `SizzleUnproved` macht offene Beweise zu Warnungen | `samples/Invoice/Acceptance/run.sh` |
| Nativ unter Windows | `dotnet build -c Release -p:SizzleVerifyOnBuild=true` beweist I01 bis I03 ohne WSL; die Fehlervariante I01 bricht den Build ab | erster Lauf 17 Minuten (einmaliger Bau der LeanCIL-Bibliothek), danach 10 Sekunden |
| SDK-Paket | `<Project Sdk="Sizzle.Sdk" />` baut und prueft `samples/Starter`: legt das Lean-Paket an, beweist S01; der Analyzer meldet einen Tippfehler im Vertrag an der Stelle im Attribut | im Container und nativ unter Windows (erster Build 6 Minuten, danach 5 Sekunden) |
| Kompilierungscontainer | `sizzle-build` uebersetzt in fuenf Stufen; Invoice freigegeben, Fehlervariante mit Code 2 abgelehnt | `eng/docker/Dockerfile.build`, Image 14,1 GB |
| G06 Rechnungspilot | I01 bis I03 `Proven`, drei Fehlervarianten brechen den Build, acht Manipulationsfaelle abgelehnt | `samples/Invoice/Acceptance/run.sh` |
| G07 Fachmodell | Lean-Modell, F01 bis F07 am Modell, Spursaetze, Python-Referenzmodell | `lake build Filing`, `reference/check_workflow.py --check` |
| G08 Uebergangssatz | `Filing.Core.Decide` stimmt fuer alle 2^64 Eingaben mit dem Modell ueberein; F01 bis F07 `Proven` auf Ebene CilRefinement | `sizzle verify`, 37 Tests, `samples/Filing/Acceptance/run.sh` |

## Stand gegen die 15 Abnahmekriterien (Plan vom 20.12.2026)

Geprueft heisst: an `samples/Starter` oder `samples/Native` unter Windows ausgefuehrt.

Stand der Beispiele aus Paket 2.1 (`samples/Native`, ein Build, keine Lean-Datei im Projekt): `Outstanding`, `ApplyDiscount`, `Gross`, `MaySend` und `Decide` sind Proven. Die zwei getrennten Frischlaeufe, das Ergebnisschema 2, die Codes `SIZ...` und das Entfernen des handgeschriebenen Wegs stehen aus.

| Nr. | Kriterium | Stand |
|---|---|---|
| 1 | Neuprojekt | teilweise: `<Project Sdk="Sizzle.Sdk" />` baut und beweist; eine `dotnet new`-Vorlage fehlt, die Werkzeuge kommen aus `eng/setup/install.ps1` |
| 2 | Bestandsprojekt | geprueft: neue `[Verify]`-Methode wird ohne Registrierung erkannt und bewiesen |
| 3 | Falsche Version | geprueft an `samples/Native`: `MaySend` ohne Versionsvergleich ergibt `SZ2001 ... Eingabe (true, true, true, false, true): ... die DLL liefert true` an der Methode; Parameternamen und die genaue Zeile fehlen in der Meldung |
| 4 | Korrektur | geprueft: nach der Korrektur beweist der naechste Build; alte Nachweise werden selbst entfernt |
| 5 | Falscher Typ | nicht geprueft |
| 6 | Unzulaessiger Aufruf | geprueft: `SZ1006` an Zeile und Spalte im Build; im Editor von VS Code nicht bestaetigt |
| 7 | Widerspruechliche Regeln | teilweise: `SZ4014`, wenn unter den geprueften Eingaben keine die Vorbedingung erfuellt (Suche, kein Beweis der Unerfuellbarkeit) |
| 8 | Zeitueberschreitung | vorhanden (`SZ3003`), in dieser Fassung nicht erneut ausgeloest |
| 9 | Fehlender Pruefer | vorhanden (`SZ40xx`), nicht erneut ausgeloest |
| 10 | Entfernte Pflichtregel | offen: ohne geschuetzten Katalog faellt eine entfernte `[Verify]`-Methode nicht auf |
| 11 | Ausgetauschte DLL | fuer Katalogprojekte geprueft (Invoice-Abnahme), fuer `[Verify]` nicht |
| 12 | Laufzeit | teilweise: keine Spec-Aufrufe in der DLL (Test), aber Verweis auf `Sizzle.Contracts.dll` wegen des Attributs |
| 13 | Fehlender Nachweis | nicht geprueft |
| 14 | Doppelversand | teilweise: `[Transition]`, `Spec.State`, `Spec.Step` vorhanden; ein zweiter Versand aus Zustand 6 ergibt `SZ2001 Methode Decide ist widerlegt. Eingabe (6, 4): ... die DLL liefert 22`. Gezeigt wird der einzelne Schritt, keine Ereignisfolge |
| 15 | Offline-Build | nicht geprueft |

## Nicht umgesetzt

| Paket | Inhalt | Grund |
|---|---|---|
| LS-41, LS-43, LS-44 (G09) | Adapter mit Datenbank und Outbox, Ausfall- und Nebenlaeufigkeitstests | bewusst weggelassen, siehe [assumptions.md](assumptions.md) |
| G10 Paketkonsumenten | `samples/Consumers/`, `tests/ConsumerSmoke/`, `pack/compatibility/` | offen; das Paket `Sizzle.Build` wird gebaut, aber von keinem zweiten Projekt installiert und erprobt |
| G10 Messungen | `eng/bench/`, Laufzeitbudgets | offen; beobachtet: rund eine Minute fuer zehn Regeln bei aufgebauter Lean-Bibliothek |
| G11 Betrieb | Runbook, Rueckfallprobe, Wiederherstellung des Werkzeugstands aus einem Archiv | offen |
| G12 Release | Signierte Pakete, Release-Entscheidung, `eng/release/` | offen |
| Manifestschema | `spec/manifest-v1.schema.json` | offen; die Formate sind nur im Code definiert |
| G01 Reste | Negativvariante des Add-Beispiels, `tests/fixtures/Add/` | offen |

## Braucht Menschen

- Fachliche Freigabe der Regeln an den Methoden und der Solldefinitionen in `proofs/Spec/` (Annahme A9).
- Erneute Pruefung durch eine zweite, unabhaengige Person (LS-52).
- Erprobung der Anleitung durch ein zweites Team ohne Vorwissen.
- Entscheidung, ob die Beschraenkung auf .NET 11 ([ADR-02](adr/ADR-02-cil-bindung.md)) fuer echten
  Produktcode tragbar ist.

## Noch nie ausgefuehrt

- Das Image `eng/docker/Dockerfile.verifier` und der Ablauf `.github/workflows/verify.yml`.
- `eng/setup/install.ps1` in der Fassung im Repository. Erprobt ist eine Vorfassung desselben
  Skripts auf einem Rechner; die Schritte sind dieselben.
- Der Skill `.claude/skills/sizzle-proof`: geschrieben, aber noch mit keinem Modell an einer neuen Regel erprobt.
- Die Abnahmeskripte (`samples/*/Acceptance/run.sh`, Gegenproben) unter dem Namen Sizzle. Ihr
  letzter vollstaendiger Lauf (alle bestanden) war unmittelbar vor der rein mechanischen
  Umbenennung von DoubtNet in Sizzle.
