# Diagnosen

## Waehrend der Entwicklung (Analyzer und `sizzle bind`)

| Code | Bedeutung |
|---|---|
| SZ1001 | Nicht unterstuetztes Konstrukt im Vertrag |
| SZ1002 | Nicht unterstuetzte Konversion im Vertrag |
| SZ1003 | `dynamic` im Vertrag |
| SZ1004 | Zugriff auf Daten ausserhalb des Vertrags (Felder, erfasste Variablen) |
| SZ1005 | Unvollstaendige Regel (fehlende ID, `Requires` oder `Ensures`) |
| SZ1006 | Unbekannter Aufruf im Vertrag |
| SZ1007 | Ungueltige Regel-ID |
| SZ1008 | Doppelte Regel-ID |
| SZ1009 | Zielmethode ausserhalb des Profils |
| SZ1010 | Ueberladener Operator im Vertrag |
| SZ1101 | LeanCIL kann die Methode nicht extrahieren (`Unsupported`) |

## Ergebnis der Pruefung

| Code | Status | Bedeutung | Naechster Schritt |
|---|---|---|---|
| SZ2001 | Refuted | Gegenfall: Eingabe erfuellt die Vorbedingung, Ergebnis verletzt die Nachbedingung | Implementierung oder Regel korrigieren |
| SZ2002 | Refuted | Ein Fachfall (`[Example]`) liefert an der DLL einen anderen Wert | wie oben |
| SZ3001 | Unknown | Lean akzeptiert das Beweislemma fuer diese DLL nicht als verlangten Satz | Beweis anpassen; Lean-Meldung im Bericht lesen |
| SZ3002 | Unknown | Ressourcengrenze von Lean erreicht | Beweis vereinfachen oder Grenze begruendet anheben |
| SZ3003 | Unknown | Zeitbudget erreicht | wie oben |

## Technische Fehler (Code 4)

| Code | Bedeutung |
|---|---|
| SZ4001 | Fuer eine Pflichtregel fehlt das Ergebnis |
| SZ4002 | Nachweis gehoert zu einer anderen DLL (Hash, auch bei `--delivered`) |
| SZ4003 | Sollmenge ungueltig oder leer (keine Methode mit `[Rule]`) |
| SZ4004 | Vertrag weicht vom gebundenen Hash ab |
| SZ4005 | Zielmethode nicht gefunden |
| SZ4006 | Zielmethode mehrdeutig |
| SZ4007 | Originalbericht hat ein unbekanntes Format |
| SZ4008 | Beweis verwendet ein nicht erlaubtes Axiom |
| SZ4009 | Werkzeugstand weicht von `eng/toolchain.lock.json` ab |
| SZ4010 | Ein Werkzeug oder der Probeprozess ist gescheitert |
| SZ4011 | Beweisdatei verletzt die Quelltextregel |
| SZ4012 | Geprueft wurde ein anderer Satz als verlangt |
| SZ4013 | Nachweisebene reicht nicht (zum Beispiel `Model` statt `Cil`) |
| SZ4014 | Kein bestaetigter Fachfall, oder Beobachtungen widersprechen sich |
| SZ4015 | Zur Regel gibt es keinen Vertrag |
| SZ4016 | Nachweis gehoert zu einem anderen Profil |
| SZ4017 | Nachweis wurde veraendert (Hash oder Felder passen nicht zum Originalbericht) |
