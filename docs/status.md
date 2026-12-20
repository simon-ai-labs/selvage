# Stand des Piloten gegen den Umsetzungsplan

Stand: 2026-12-20, Branch `feat/pilot-g01-g12`. Diese Seite nennt, was gebaut und geprueft ist und
was fehlt.

**Grundsatz (Paket 2.1):** Die Regel steht als `[Verify]` mit `Spec`-Aufrufen in der Methode. Sizzle
erzeugt jeden Beweis selbst. Handgeschriebene Beweise, die Attribute `[Rule]`/`[Requires]`/`[Ensures]`
mit Zeichenketten, der Schalter `SizzleUnproved` und der Beweis-Skill sind entfernt; im Repository
liegt unter `proofs/` nur noch die allgemeine Bibliothek `Sizzle`.

## Geprueft

Alles unter Windows nativ ausgefuehrt, mit dem Paket `Sizzle.Sdk` aus diesem Stand.

| Was | Ergebnis |
|---|---|
| Komponententests | 179 von 179 bestanden (113 + 29 + 37) |
| `samples/Invoice/Acceptance/run.sh` | bestanden: `Outstanding`, `ApplyDiscount`, `Gross` bewiesen; die Fehlervarianten I01 bis I03 werden mit benannten Eingaben widerlegt |
| `samples/Filing/Acceptance/run.sh` | bestanden: `Decide` bewiesen; die Fehlervarianten M1 bis M6 werden mit Eingabe, Ist- und Sollwert widerlegt |
| `samples/Starter` | 4 von 4 Methoden bewiesen |
| `samples/Examples` | 10 von 10 Methoden bewiesen |
| `samples/Native` (Beispiele aus Paket 2.1) | 5 von 5 Methoden bewiesen |
| `sizzle accept` an `samples/Starter` | Freigabe ja: zwei frische Laeufe, je 4 von 4, gleiche Aussagen |
| Referenzmodell `reference/check_workflow.py --check` | bestanden (10 Zustaende, 60 Uebergaenge, 6 von 6 Fehlervarianten) |
| VS Code | ein unzulaessiger Aufruf im Vertrag wird im Editor rot markiert; die Build-Aufgabe wurde nicht ausgeloest |

## Stand gegen die 15 Abnahmekriterien

| Nr. | Kriterium | Stand |
|---|---|---|
| 1 | Neuprojekt | teilweise: `dotnet new sizzle -n Name` legt das Projekt an (ausgefuehrt). Lean, LeanCIL und das SDK 11 kommen weiter aus `eng/setup/install.ps1`, und das SDK-Paket braucht eine `nuget.config`, solange es auf keinem Feed liegt |
| 2 | Bestandsprojekt | geprueft: neue `[Verify]`-Methode wird ohne Registrierung erkannt und bewiesen |
| 3 | Falsche Version | geprueft: `SIZ2001` an der `return`-Zeile mit benannten Eingaben, Istwert, Sollwert und der verletzten Nachbedingung samt Fundstelle |
| 4 | Korrektur | geprueft: nach der Korrektur beweist der naechste Build; alte Nachweise werden selbst entfernt |
| 5 | Falscher Typ | nicht geprueft |
| 6 | Unzulaessiger Aufruf | geprueft: `SIZ1002` an Zeile und Spalte im Build und als rote Markierung im Editor von VS Code |
| 7 | Widerspruechliche Regeln | teilweise: `SIZ1003`, wenn unter den geprueften Eingaben keine die Vorbedingung erfuellt (Suche, kein Beweis der Unerfuellbarkeit) |
| 8 | Zeitueberschreitung | vorhanden (`SIZ3001`, kein Gegenfall), in dieser Fassung nicht ausgeloest |
| 9 | Fehlender Pruefer | vorhanden (`SIZ4001`), in dieser Fassung nicht ausgeloest |
| 10 | Entfernte Pflichtregel | geprueft: `SIZ4003`, sobald eine Regel aus `sizzle.required.json` nicht mehr markiert ist. Die Datei liegt im Projekt; eine davon unabhaengige Freigabestelle gibt es nicht |
| 11 | Ausgetauschte DLL | vorhanden (`sizzle check --delivered`, `SIZ4002`, per Komponententest); am gebauten Beispiel in dieser Fassung nicht ausgefuehrt |
| 12 | Laufzeit | geprueft per Test: die DLL enthaelt weder Spec-Aufrufe noch Attribute und verweist nicht auf `Sizzle.Contracts` |
| 13 | Fehlender Nachweis | vorhanden (jeder Release-Build prueft neu); das Loeschen eines Nachweises wurde in dieser Fassung nicht ausgefuehrt |
| 14 | Doppelversand | geprueft: `SIZ2001` mit `Ereignisfolge: Start in Zustand 0, ApproveB -> Zustand 2, Send -> Zustand 6, dann Send: liefert 22.` Bewiesen wird jeder einzelne Uebergang, nicht ein Satz ueber ganze Folgen |
| 15 | Offline-Build | nicht geprueft |

Weitere Punkte aus Paket 2.1:

- **Zwei getrennte Frischlaeufe:** `sizzle accept`; an `samples/Starter` ausgefuehrt (zweimal 4 von 4, gleiche Aussagen). Fuer die zehn Pilotregeln I01 bis I03 und F01 bis F07 als Paar nicht ausgefuehrt.
- **Ergebnisschema 2:** `result.json` traegt `proofSource`, `strategy`, `strategySha256`, `applicationProofFiles`, `openGoals`, `kernelReplayed`, `goalMatched`, `freshProof`. Gegen `spec/result.schema.json` aus dem Paket nicht maschinell validiert; die Regelkennungen sind bei Sizzle aus der Methode abgeleitet (zum Beispiel `OUTSTANDINGE681`), nicht `I01`.
- **Filing:** Sizzle beweist die sieben Nachbedingungen fuer jedes der 72 Paare aus Zustand und Aktion. Das Lean-Fachmodell mit Spursaetzen und der Verfeinerungssatz der frueheren Fassung sind mit den handgeschriebenen Beweisen entfallen; das im Paket verlangte Induktionslemma ueber Ereignislisten gibt es nicht.
- **Drei unbekannte Varianten durch eine zweite Person:** nicht durchgefuehrt.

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

- Fachliche Freigabe der Regeln an den Methoden (Annahme A9).
- Erneute Pruefung durch eine zweite, unabhaengige Person (LS-52).
- Erprobung der Anleitung durch ein zweites Team ohne Vorwissen.
- Entscheidung, ob die Beschraenkung auf .NET 11 ([ADR-02](adr/ADR-02-cil-bindung.md)) fuer echten
  Produktcode tragbar ist.

## Noch nie ausgefuehrt

- Das Image `eng/docker/Dockerfile.verifier` und der Ablauf `.github/workflows/verify.yml`.
- `eng/setup/install.ps1` in der Fassung im Repository. Erprobt ist eine Vorfassung desselben
  Skripts auf einem Rechner; die Schritte sind dieselben.
- Der Kompilierungscontainer `eng/docker/Dockerfile.build` in dieser Fassung; das fruehere Image wurde geloescht.
