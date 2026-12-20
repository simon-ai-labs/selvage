# Vertragsdarstellung v1 (`sizzle.contract-ir/1`)

Die Vertragsdarstellung ist die einzige Bruecke zwischen C#-Vertrag und Lean-Solltyp. Sie entsteht
aus `[Requires]` und `[Ensures]` an der Methode. Ihr SHA-256 (ueber die kanonische JSON-Ausgabe einer
Regel) steht als `contractSha256` in der abgeleiteten Sollmenge und in jedem Nachweis.

## Dokument

```json
{ "schema": "sizzle.contract-ir/1", "rules": [ <Regel>, ... ] }
```

## Regel

| Feld | Bedeutung |
|---|---|
| `rule` | Regel-ID, zum Beispiel `I01` |
| `target.assembly` | Einfacher Assemblyname |
| `target.type`, `target.method` | Deklarierender Typ und Methodenname |
| `target.parameters`, `target.returns` | Typen aus `Bool`, `Int32`, `Int64` |
| `target.signature` | CLR-Signatur, zum Beispiel `System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)` |
| `requires` | Ausdruck vom Typ `Bool` ueber die Parameter |
| `ensures` | Ausdruck vom Typ `Bool` ueber Parameter und Ergebnis |

## Ausdruck

Jeder Knoten traegt `k` (Art) und `t` (Typ).

| `k` | Weitere Felder | Bedeutung |
|---|---|---|
| `const` | `v` (Text) | Literal; `true`/`false` oder Dezimalzahl |
| `param` | `i` | Parameter mit Index ab 0 |
| `result` | | Rueckgabewert, nur in `ensures` |
| `unary` | `op` = `not`, `neg`; `checked`; `a` (1) | Negation |
| `binary` | `op` = `add`, `sub`, `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `and`, `or`; `checked`; `a` (2) | |
| `cond` | `a` (3) | Bedingung, Dann-Zweig, Sonst-Zweig |
| `widen` | `a` (1) | Erweiterung Int32 nach Int64 |

## Bedeutung

Die Semantik ist in `proofs/Sizzle/Expr.lean` definiert und in `IrEvaluator.cs` fuer die
Gegenfallsuche nachgebildet.

- Auswertung liefert einen Wert oder einen Fehler. `checked`-Arithmetik, die den Wertebereich
  verlaesst, ist ein Fehler; ohne `checked` wird im Zweierkomplement gerechnet.
- `and`, `or` und `cond` werten wie in C# verkuerzt aus.
- `Obligation`: Fuer alle Argumente, fuer die `requires` zu `true` auswertet, kehrt die Methode
  erfolgreich zurueck, und `ensures` wertet fuer das Ergebnis zu `true` aus. Wertet `ensures` zu
  einem Fehler aus, gilt die Regel fuer diese Eingabe als verletzt.

## Nicht enthalten

Schleifen, Aufrufe, Objekte, Zeichenketten, Gleitkommazahlen, Multiplikation und Division. Regeln
darueber verwenden `statement.kind = named` mit einer geschuetzten Lean-Definition.
