# Diagnosen

Jede Meldung blockiert den Build. Einen Schalter, der offene Beweise durchlaesst, gibt es nicht.

## Vertrag (Analyzer im Editor und Build)

| Code | Bedeutung |
|---|---|
| SIZ1001 | Nicht unterstuetztes Konstrukt oder nicht unterstuetzter Typ im Vertrag |
| SIZ1002 | Unbekannter oder nicht zugelassener Aufruf im Vertrag |
| SIZ1003 | Keine gepruefte Eingabe erfuellt die Vorbedingung (widerspruechliche `Spec.Requires`) |
| SIZ1004 | Zugriff auf Daten ausserhalb des Vertrags (Felder, erfasste Variablen) |
| SIZ1005 | Unvollstaendige Regel (zum Beispiel `[Verify]` ohne `Spec.Ensures`) |
| SIZ1006 | Nicht unterstuetzte Konversion im Vertrag |
| SIZ1007 | Ungueltige Regel-ID |
| SIZ1008 | Doppelte Regel-ID |
| SIZ1009 | Zielmethode ausserhalb des Profils |
| SIZ1010 | Ueberladener Operator im Vertrag |
| SIZ1011 | `dynamic` im Vertrag |
| SIZ1101 | LeanCIL kann die Methode nicht extrahieren |

## Ergebnis der Pruefung

| Code | Status | Bedeutung |
|---|---|---|
| SIZ2001 | Refuted | Gegenfall. Die Meldung steht an der erreichten `return`-Zeile und nennt die Eingaben mit Parameternamen, den Istwert, bei eindeutigem Soll den erwarteten Wert, die verletzte Nachbedingung mit Fundstelle und bei `[Transition]` die kuerzeste Ereignisfolge vom Startzustand |
| SIZ2002 | Refuted | Ein hinterlegter Fachfall liefert an der DLL einen anderen Wert |
| SIZ3001 | Unknown | Beweis offen: die Automatik deckt die Methode nicht ab, Lean akzeptiert den erzeugten Beweis nicht, oder das Zeitbudget ist erreicht. Es wird kein Gegenfall erfunden |
| SIZ3002 | Unknown | Ressourcengrenze von Lean erreicht |

## Technische Fehler (Code 4)

| Code | Bedeutung |
|---|---|
| SIZ4001 | Eine Pruefkomponente fehlt (Lean, LeanCIL, .NET SDK) |
| SIZ4002 | Nachweis gehoert zu einer anderen DLL (Hash, auch bei `--delivered`) |
| SIZ4003 | Eine Pflichtregel aus `sizzle.required.json` ist im Projekt nicht mehr markiert |
| SIZ4004 | Vertrag weicht vom gebundenen Hash ab |
| SIZ4005 | Zielmethode nicht gefunden |
| SIZ4006 | Zielmethode mehrdeutig |
| SIZ4007 | Originalbericht hat ein unbekanntes Format |
| SIZ4008 | Beweis verwendet ein nicht erlaubtes Axiom |
| SIZ4009 | Werkzeugstand weicht von `toolchain.lock.json` ab |
| SIZ4010 | Ein Werkzeug oder der Probeprozess ist gescheitert |
| SIZ4011 | Im Beweisverzeichnis liegt eine anwendungsspezifische Lean-Datei oder eine Datei verletzt die Quelltextregel |
| SIZ4012 | Geprueft wurde ein anderer Satz als verlangt |
| SIZ4013 | Nachweisebene reicht nicht |
| SIZ4014 | Beobachtungen an der DLL widersprechen dem Vertrag |
| SIZ4015 | Zur Regel gibt es keinen Vertrag |
| SIZ4016 | Nachweis gehoert zu einem anderen Profil |
| SIZ4017 | Nachweis wurde veraendert |
| SIZ4018 | Fuer eine Pflichtregel fehlt das Ergebnis |
| SIZ4019 | Sollmenge ungueltig oder leer (keine Methode mit `[Verify]`) |

Die Sammelmeldungen `SIZ2000`, `SIZ3000` und `SIZ4000` des Build-Ziels fassen das Ergebnis zusammen.
