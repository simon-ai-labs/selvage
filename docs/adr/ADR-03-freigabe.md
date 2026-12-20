# ADR-03 · Freigabe als reiner Soll-Ist-Abgleich

**Status:** angenommen (Pilot)

**Entscheidung.** Ob freigegeben wird, entscheidet eine reine Funktion
(`ReleaseEvaluator.Evaluate`) aus Sollmenge, Profil, Erwartungen und den abgelegten Nachweisen. Sie
ruft kein Werkzeug auf. `sizzle check` wiederholt genau diese Entscheidung auf vorhandenen
Nachweisen, zum Beispiel vor der Auslieferung mit `--delivered`.

**Regeln des Abgleichs.**
- Die Sollmenge kommt aus dem Quelltext (jede Methode mit `[Rule]`), nie aus den vorhandenen Ergebnissen. Fehlt ein Ergebnis, ist
  das ein Fehler (SZ4001); eine leere Sollmenge ebenfalls (SZ4003).
- Jeder Nachweis muss zu Katalogversion, Vertragsversion, Vertrags-Hash, Solltyp, Beweislemma,
  DLL-Hash, Profil, Werkzeugstand und Beweisbaum passen.
- Der Originalbericht von LeanCIL wird mit seinem Hash abgelegt und beim Abgleich erneut dekodiert.
  Normalisierte Felder, die der Originalbericht nicht traegt, zaehlen nicht (SZ4017).
- Beobachtungen an der DLL koennen widerlegen, nie beweisen. Mindestens ein Fachfall aus dem Katalog
  muss an der DLL bestaetigt sein (SZ4014).
- Vorrang der Rueckgabecodes: 4 vor 2 vor 3 vor 0.

**Grund.** Ein gruenes Ergebnis darf nicht davon abhaengen, was zufaellig im Ausgabeverzeichnis
liegt. Die Abnahmeskripte pruefen acht Manipulationsfaelle; alle enden mit Code 4.
