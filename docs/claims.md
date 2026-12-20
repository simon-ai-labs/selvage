# Was Sizzle behauptet

## Die Behauptung

Erscheint eine Regel als `Proven`, dann hat Lean auf dem Pruefer einen Satz akzeptiert, der

1. ueber **alle** Eingaben quantifiziert, die die Vorbedingung erfuellen,
2. sich auf die Instruktionen der Methode in **genau der DLL** bezieht, deren SHA-256 im Nachweis
   steht (LeanCIL bindet Rumpf-Bytes und Metadaten an das extrahierte Programm),
3. als Aussage **genau den Solltyp** hat, den die Regel in der Methode verlangt: den aus
   `Spec.Requires` und `Spec.Ensures` erzeugten Typ `contract.Obligation`,
4. nur die Axiome `propext`, `Quot.sound` und `Classical.choice` verwendet,
5. von Sizzle selbst erzeugt wurde (`proofSource = SizzleGenerated`); im Beweisverzeichnis liegt
   keine anwendungsspezifische Lean-Datei.

Die Freigabe (`released = true`, Code 0) verlangt das fuer jede Pflichtregel des Profils und
zusaetzlich mindestens eine an der DLL bestaetigte zulaessige Eingabe je Regel.

## Die drei Ebenen

| Ebene | Bedeutung |
|---|---|
| `Model` | Satz ueber ein Lean-Modell. Sagt nichts ueber eine DLL. Reicht nie fuer eine Pflichtregel mit hoeherer Ebene. |
| `Cil` | Satz ueber die extrahierten Instruktionen einer Methode. Alle `[Verify]`-Methoden liegen auf dieser Ebene. |
| `CilRefinement` | Satz ueber die Instruktionen **und** die Uebereinstimmung mit einem Fachmodell. Wird von der Automatik derzeit nicht erzeugt. |

## Was nicht behauptet wird

- Nichts ueber Code ausserhalb der genannten Methode: Aufrufer, Adapter, Kodierung, Datenbank,
  Netzwerk, Identitaetspruefung. Siehe [assumptions.md](assumptions.md).
- Nichts ueber andere Builds. Eine neu gebaute DLL hat einen anderen Hash und braucht einen neuen
  Lauf. `sizzle check --delivered` vergleicht die Auslieferungsbytes.
- Nichts ueber das Profil `net10.0`. LeanCIL nimmt am festgelegten Stand nur Release-Assemblies fuer
  .NET 11 an ([ADR-02](adr/ADR-02-cil-bindung.md)).
- Nichts ueber JIT, Runtime, Hardware oder die Korrektheit von Lean und LeanCIL selbst
  ([soundness.md](soundness.md)).
- Beobachtungen (Fachfaelle, Gegenfallsuche) koennen eine Regel widerlegen, aber nie beweisen.
- Bei `[Transition]` gilt der Satz fuer jeden einzelnen Uebergang (jedes Paar aus Zustand und
  Aktion), nicht als Satz ueber ganze Ereignisfolgen.
- Die Fachregeln selbst sind so gut wie ihre Formulierung. Ob `r = max(0, t - p)` die richtige
  Regel ist, entscheidet der Fachbereich, nicht Lean.

## Status einer Regel

| Status | Bedeutung | Code |
|---|---|---|
| `Proven` | Satz geprueft, alle Bindungen stimmen | 0 |
| `Refuted` | Ein konkreter Gegenfall an der DLL liegt vor (SIZ2001, SIZ2002) | 2 |
| `Unknown` | Beweis offen, Zeit- oder Ressourcengrenze (SIZ3001, SIZ3002) | 3 |
| `Unsupported` | Methode liegt ausserhalb dessen, was LeanCIL extrahiert (SIZ1101) | 3 |
| `Error` | Nachweis fehlt, passt nicht oder wurde veraendert (SIZ40xx) | 4 |
