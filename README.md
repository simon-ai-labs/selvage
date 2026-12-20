# Sizzle

Sizzle bringt formale Verifikation direkt in den .NET-Build. Die Regel steht an der Methode,
der Build prueft sie mit Lean 4 gegen die kompilierte DLL, und ein gescheiterter Nachweis ist ein
Build-Fehler an der Codezeile.

```csharp
[Rule("I01", Title = "Restbetrag")]
[Requires("total >= 0L && paid >= 0L")]
[Ensures("result >= 0L && (total >= paid ? result == checked(total - paid) : result == 0L)")]
[Example(100L, 30L, Returns = 70L)]
public static long Outstanding(long total, long paid)
    => total > paid ? checked(total - paid) : 0L;
```

```text
$ dotnet build -c Release -p:SizzleVerifyOnBuild=true
  Sizzle: alle Regeln von Invoice sind fuer .../Invoice.dll bewiesen.

# nach einem Fehler im Code:
Amounts.cs(21,24): error SZ2002: Regel I01 ist widerlegt. Eingabe (30, 100): erwartet Sollwert 0, die DLL liefert -70.
```

Der Nachweis gilt fuer die DLL, nicht fuer den Quelltext: Die Methode wird mit
[LeanCIL](https://github.com/NethermindEth/LeanCIL) aus der Assembly extrahiert, und Lean prueft
einen Satz ueber genau diese Instruktionen und fuer alle Eingaben.

Stand: interner Pilot `0.1.0-pilot.1`. Was nachgewiesen ist und was nicht, steht in
[docs/claims.md](docs/claims.md) und [docs/status.md](docs/status.md).

## Sizzle als Sprache

Sizzle ist C# mit Vertraegen: Die Sprache besteht aus den Attributen `[Rule]`, `[Requires]`,
`[Ensures]` und `[Example]` an der Methode, den Lean-Beweisen unter `proofs/` und einem Build,
der beides zusammen uebersetzt. Ein Sizzle-Projekt ist eine Zeile:

```xml
<Project Sdk="Sizzle.Sdk" />
```

`dotnet build -c Release` uebersetzt dann das C# mit dem normalen Compiler, bindet die Regeln,
laesst Lean die Beweise gegen die gebaute DLL pruefen und scheitert an der Methode, wenn eine
Regel nicht bewiesen ist. Beispiel: [samples/Starter](samples/Starter).

Drei Wege, ein Projekt zu bauen:

| Weg | Aufruf | Voraussetzung |
|---|---|---|
| Nativ (Windows, Linux) | `dotnet build -c Release` | einmal `eng/setup/install.ps1` |
| Container | `docker run --rm -v "$PWD:/work" sizzle-build <projekt.csproj>` | Image aus `eng/docker/Dockerfile.build` |
| Kommandozeile | `sizzle verify --project <projekt.csproj> ...` | wie nativ |

Der Container uebersetzt in fuenf Stufen: Werkzeuge pruefen, C# uebersetzen, Regeln binden,
Beweise mit Lean pruefen, Freigabe entscheiden.

## Was im Build passiert

| Ergebnis | Meldung | Build |
|---|---|---|
| bewiesen | keine | laeuft durch |
| widerlegt (Gegenfall an der DLL) | `error SZ2001/SZ2002` an der Methode | scheitert |
| nicht bewiesen (Beweis fehlt oder passt nicht mehr zum Vertrag) | `error SZ3001` an der Methode | scheitert; mit `-p:SizzleUnproved=true` nur Warnung |
| nicht pruefbar | `error SZ40xx` | scheitert |

Ein Build mit `SizzleUnproved` gilt nie als freigegeben.

## Wichtigste Einschraenkungen

- Der Beweis selbst ist Lean-Code unter `proofs/` und entsteht nicht automatisch. Der Skill
  `.claude/skills/sizzle-proof` leitet ein KI-Modell an, ihn zu schreiben; er ist noch nicht erprobt.
- Geprueft wird nur `net11.0` in Release ([ADR-02](docs/adr/ADR-02-cil-bindung.md)).
- Der erste Lauf auf einem Rechner baut einmalig die gepruefte LeanCIL-Bibliothek (rund 1,2 GB,
  10 bis 40 Minuten). Der Container bringt sie fertig mit.
- Vertraege decken `bool`, `int`, `long` mit Vergleich, Addition, Subtraktion und Bedingung ab.

## Aufbau

| Pfad | Inhalt |
|---|---|
| `src/Sizzle.Contracts` | Attribute `[Rule]`, `[Requires]`, `[Ensures]`, `[Example]` |
| `src/Sizzle.Frontend` | Bindet Vertraege an die Vertragsdarstellung (IR v1) und erzeugt Lean-Solltypen |
| `src/Sizzle.Analyzers` | Meldet ungueltige Vertraege beim Tippen, zeichengenau im Attribut |
| `src/Sizzle.Backend.LeanCil` | Aufruf von `leancil` und Dekodierung seiner Berichte |
| `src/Sizzle.Evidence` | Nachweisformat, Soll-Ist-Abgleich und Freigabeentscheidung |
| `src/Sizzle.Cli` | `sizzle verify / check / catalog / emit-lean / doctor / inspect` |
| `pack/Sizzle.Sdk` | MSBuild-SDK: Compiler, Attribute, Analyzer, CLI und Lean-Bibliothek in einem Paket |
| `pack/Sizzle.Build` | MSBuild-Ziel, das die Pruefung in `dotnet build` einhaengt |
| `eng/setup`, `eng/docker` | Einrichtung des Pruefers unter Windows; Kompilierungscontainer |
| `proofs/` | Lean-Bibliothek `Sizzle` und die Beweise der Beispiele |
| `samples/Invoice`, `samples/Filing` | Zwei Beispielprojekte als Prueflinge |
| `tests/` | Komponententests, Gegenproben, Abnahmeskripte |

Einstieg: [docs/quickstart.md](docs/quickstart.md).
