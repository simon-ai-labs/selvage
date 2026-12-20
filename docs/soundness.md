# Vertrauensbasis und Restrisiken

## Worauf sich ein `Proven` stuetzt

1. Lean 4 (`v4.35.0`) und sein Kern.
2. LeanCIL an der festgelegten Revision: Dekodierung, Semantik der Instruktionen, Bindung der
   Rumpf-Bytes. Dessen eigene Annahmen stehen in seinem `docs/SOUNDNESS.md`.
3. Die begutachtete Lean-Bibliothek `proofs/Sizzle/` (Ausdruckssemantik, `Obligation`).
4. Der Sizzle-Code, der Huellen erzeugt, Hashes bildet und abgleicht.
5. Die Regeln an den Methoden und die Solldefinitionen unter `proofs/Spec/`.

## Abwehr gegen falsche Beweise

Beweisdateien ausserhalb von `proofs/Sizzle/` unterliegen einer Quelltextregel (SZ4011): kein
`axiom`, `sorry`, `native_decide`, `macro`, `syntax`, `notation`, `elab`, `unsafe`,
`implemented_by`, `extern`, `#eval`, keine neuen `OfNat`- oder Koerzionsinstanzen. `set_option`
ist erlaubt (der Filing-Beweis hebt `maxHeartbeats` an). Zusaetzlich prueft der Abgleich die von Lean gemeldeten Axiome (SZ4008).

## Bekannte Restrisiken

- **Quelltextregel ist ein Textfilter.** Sie erkennt Muster, keine Semantik. Ein Beweisautor mit
  boeser Absicht koennte Lean-Mechanismen finden, die der Filter nicht kennt (zum Beispiel lokale
  Instanzen, die Literale umdeuten). Gegenmittel: Review der Beweisdateien und der Abgleich des
  von LeanCIL gemeldeten Satztyps mit dem erwarteten Text.
- **Namensbindung des Solltyps.** Die Huelle nennt Definitionen voll qualifiziert. Wer
  `proofs/Sizzle/` oder `proofs/Spec/` aendert, aendert die Bedeutung aller Regeln. Der Hash des
  Beweisbaums steht im Nachweis; eine fachliche Freigabe dieser Verzeichnisse ist Pflicht.
- **Kein unabhaengiger Zweitpruefer.** Der Plan verlangt eine erneute Pruefung durch eine zweite
  Person (LS-52). Das ist offen.
- **Entwicklungsstand von LeanCIL.** Keine stabile Version, keine Sicherheitszusagen des Herstellers.
- **Probeprozess fuehrt die DLL aus.** Fachfaelle und Gegenfallsuche laden die zu pruefende DLL in
  einem Kindprozess. Fremde DLLs nur in einer isolierten Umgebung pruefen (`eng/docker/`).
- **Abdeckung.** LeanCIL unterstuetzt nur einen Teil von CIL. Schleifen, Objekte, Aufrufe und
  Gleitkommazahlen sind im Piloten nicht erprobt; erprobt sind Ganzzahlarithmetik und Verzweigungen.
