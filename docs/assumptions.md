# Umgebungsannahmen (LS-42)

Der Beweis deckt eine Methode ab. Alles darum herum ist eine Annahme. Diese Liste nennt jede Annahme,
ihren Geltungsbereich und wie sie abgesichert ist.

| Nr. | Annahme | Abgesichert durch | Wenn sie nicht gilt |
|---|---|---|---|
| A1 | Lean-Kern und die drei erlaubten Axiome sind korrekt | nicht geprueft; Stand festgelegt | alle Nachweise hinfaellig |
| A2 | LeanCIL bildet CIL an der festgelegten Revision richtig ab und bindet Bytes richtig an das extrahierte Programm | nicht geprueft; LeanCIL-eigene Bindungsangaben stehen im Originalbericht | CIL-Nachweise hinfaellig |
| A3 | Die .NET-Runtime fuehrt die Instruktionen so aus, wie ECMA-335 sie beschreibt | Laufzeitgegenproben (Fachfaelle, `tests/Filing`) als Stichprobe | Verhalten kann abweichen |
| A4 | Die ausgelieferte DLL ist bytegleich mit der geprueften | `sizzle check --delivered` (SZ4002) | Freigabe wird abgelehnt |
| A5 | Aufrufer von `Invoice.Amounts` erfuellen die Vorbedingungen (keine negativen Betraege, kein Ueberlauf bei I03) | nicht geprueft; Aufgabe des Adapters | Regel sagt fuer diesen Aufruf nichts |
| A6 | Aufrufer von `Filing.Core.Decide` kodieren Zustand und Ereignis richtig und pruefen den Fehlerwert -1 | `Sizzle.Filing` (getestet, nicht bewiesen), Rundreisesaetze in `proofs/Filing/Encoding.lean` fuer die Lean-Seite | falscher Zustand wird entschieden |
| A7 | "Wer B ist", "welcher Mandant" und "welche Revision aktuell ist" werden ausserhalb des Kerns richtig festgestellt | nicht umgesetzt | F02 und F03 gelten nur fuer die uebergebenen Werte |
| A8 | Zustandswechsel und Ausgabe der Versandabsicht werden atomar gespeichert; Wiederholungen erzeugen keinen zweiten Eintrag | nicht umgesetzt (siehe unten) | Doppelte Ausgabe trotz bewiesenem Kern moeglich |
| A9 | Die Regeln an den Methoden und die Solldefinitionen in `proofs/Spec/` sagen, was der Fachbereich meint | fachliche Freigabe durch einen Menschen, offen | bewiesen wird das Falsche |
| A10 | Niemand schwaecht Code und Regel gemeinsam ab | Review jeder Aenderung an `[Requires]`, `[Ensures]`, `[Example]`; es gibt keinen getrennt geschuetzten Katalog mehr ([ADR-01](adr/ADR-01-vertragssprache.md)) | eine falsche Regel wird bewiesen |

## Nicht umgesetzt: Adapter mit Datenbank (LS-41, LS-43, LS-44)

Der Umsetzungsplan sieht fuer Etappe G09 einen transaktionalen Beispieladapter mit Outbox und
Ausfalltests vor. Das wurde auf Wunsch des Auftraggebers nicht gebaut: Sizzle ist ein
Pruefwerkzeug und braucht selbst keine Datenbank. Die Annahmen A7 und A8 sind deshalb nur
beschrieben, nicht getestet. Aus dem Kernbeweis folgt keine Zustellgarantie und keine Aussage ueber
Nebenlaeufigkeit.
