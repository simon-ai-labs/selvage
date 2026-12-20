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

Die Regel steht in der Methode, in gewoehnlichem C#. Der Build beweist sie. Im Projekt liegt
keine Lean-Datei; Sizzle erzeugt den Beweis selbst und laesst ihn von Lean pruefen.

```csharp
using Sizzle;

public static class Amounts
{
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L &&
            (total >= paid ? result == checked(total - paid) : result == 0L));

        return total > paid ? checked(total - paid) : 0L;
    }
}
```

`Spec.Requires` und `Spec.Ensures` sind bedingte Aufrufe: der Compiler prueft Namen und Typen,
uebersetzt sie aber nicht. Die DLL enthaelt davon nichts.

Was der Build meldet (alle vier Faelle am Beispiel `samples/Starter` ausgefuehrt):

| Fall | Meldung |
|---|---|
| Code verletzt die Regel | `SZ2001 Methode Outstanding ist widerlegt. Eingabe (0, 1): ... die DLL liefert 1.` |
| Unzulaessiger Aufruf im Vertrag | `SZ1006` an der Stelle im Ausdruck |
| Keine Eingabe erfuellt die Vorbedingung | `SZ4014` |
| Methode ausserhalb der Automatik | `SZ3001 Beweis offen: die Automatik deckt diese Methode noch nicht ab (...)` |

**Drei allgemeine Beweisverfahren (Stand heute).** Sizzle waehlt nach der Signatur, nie nach dem
Methodennamen:

| Verfahren | Fuer | Wie |
|---|---|---|
| `long-pfade` | ein bis sechs `long`-Parameter, `long`-Rueckgabe | folgt den Verzweigungen des Rumpfs (Vergleiche von Parametern, `if`/`?:`, je Rueckgabe hoechstens eine gepruefte Addition oder Subtraktion zweier Parameter) |
| `bool-faelle` | ein bis sechs `bool`-Parameter, `bool`-Rueckgabe | fuehrt die kompilierte Methode fuer jede Belegung aus und entscheidet die Nachbedingung; der Rumpf ist beliebig |
| `transition-faelle` | `[Transition]` an `int Decide(int state, int action)` | ein Hilfssatz je Paar aus Zustand und Aktion (hoechstens 64 x 64); der Rumpf ist beliebig |

Alle fuenf Beispiele des Pakets 2.1 liegen unter `samples/Native` und werden so bewiesen, ohne eine
Lean-Datei im Projekt: `Outstanding`, `ApplyDiscount`, `Gross`, `MaySend` (fuenf `bool`) und `Decide`
(12 Zustaende, 6 Aktionen, `Spec.State`, `Spec.Step` und sieben `Spec.Ensures`).

Ausserhalb der Automatik liegen weiterhin: `long`-Methoden mit Konstanten als Operanden, `&&`/`||`
in Bedingungen oder Multiplikation, gemischte Parametertypen und Aussagen ueber ganze Ereignisfolgen
(bewiesen wird jeder einzelne Schritt). Dafuer meldet der Build `SZ3001 Beweis offen`. Der alte Weg
ueber `[Rule]`, `[Requires]`, `[Ensures]` mit handgeschriebenem Beweis (`samples/Invoice`) besteht
noch und soll nach Paket 2.1 entfallen.

## Wichtigste Einschraenkungen

- Fuer `[Verify]`-Methoden erzeugt Sizzle den Beweis selbst; was ausserhalb der drei Verfahren liegt,
  bleibt offen und blockiert den Build.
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

## Lizenz

MIT, siehe [LICENSE](LICENSE): frei nutzbar, veraenderbar und weitergebbar, auch kommerziell. LeanCIL und Lean sind eigene Projekte mit eigenen Lizenzen (LeanCIL: MIT oder Apache 2.0, Lean: Apache 2.0).
