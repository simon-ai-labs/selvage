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
