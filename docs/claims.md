# Was Sizzle behauptet

## Die Behauptung

Erscheint eine Regel als `Proven`, dann hat Lean auf dem Pruefer einen Satz akzeptiert, der

1. ueber **alle** Eingaben quantifiziert, die die Vorbedingung erfuellen,
2. sich auf die Instruktionen der Methode in **genau der DLL** bezieht, deren SHA-256 im Nachweis
   steht (LeanCIL bindet Rumpf-Bytes und Metadaten an das extrahierte Programm),
3. als Aussage **genau den Solltyp** hat, den die Regel an der Methode verlangt: den aus
   `[Requires]` und `[Ensures]` erzeugten Typ `contract.Obligation`, oder bei
   `[Rule(..., Statement = ...)]` die geschuetzte Definition aus `proofs/Spec/`,
4. nur die Axiome `propext`, `Quot.sound` und `Classical.choice` verwendet.

Die Freigabe (`released = true`, Code 0) verlangt das fuer jede Pflichtregel des Profils und
zusaetzlich mindestens einen an der DLL bestaetigten Fachfall je Regel.

## Die drei Ebenen

| Ebene | Bedeutung |
|---|---|
| `Model` | Satz ueber ein Lean-Modell. Sagt nichts ueber eine DLL. Reicht nie fuer eine Pflichtregel mit hoeherer Ebene. |
| `Cil` | Satz ueber die extrahierten Instruktionen einer Methode (Invoice I01 bis I03). |
| `CilRefinement` | Satz ueber die Instruktionen **und** die Uebereinstimmung mit einem Fachmodell samt dessen Regel (Filing F01 bis F07). |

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
- Nichts ueber einen Build mit `SizzleUnproved`: er laeuft durch, ist aber nie freigegeben.
- Die Fachregeln selbst sind so gut wie ihre Formulierung. Ob `r = max(0, t - p)` die richtige
  Regel ist, entscheidet der Fachbereich, nicht Lean.

## Status einer Regel

| Status | Bedeutung | Code |
|---|---|---|
| `Proven` | Satz geprueft, alle Bindungen stimmen | 0 |
| `Refuted` | Ein konkreter Gegenfall an der DLL liegt vor (SZ2001, SZ2002) | 2 |
| `Unknown` | Beweis offen, Zeit- oder Ressourcengrenze (SZ3001 bis SZ3003) | 3 |
| `Unsupported` | Methode liegt ausserhalb dessen, was LeanCIL extrahiert (SZ1101) | 3 |
| `Error` | Nachweis fehlt, passt nicht oder wurde veraendert (SZ40xx) | 4 |
