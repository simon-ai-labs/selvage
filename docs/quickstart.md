# Schnellstart

## 1. Pruefer einrichten

**Windows (nativ, ohne Administratorrechte):**

```powershell
powershell -ExecutionPolicy Bypass -File eng\setup\install.ps1
```

Das Skript legt Lean (elan), das .NET SDK 11 und LeanCIL unter `%USERPROFILE%\.sizzle` und
`%USERPROFILE%\.elan` ab und aendert keinen Suchpfad. Die Sizzle-CLI findet die Werkzeuge selbst.
Fuer `dotnet build` muss das SDK 11 benutzt werden: `. eng\setup\env.ps1` stellt es fuer die
laufende Sitzung voran.

**Container (Linux x64):**

```bash
docker build -f eng/docker/Dockerfile.build -t sizzle-build .
docker run --rm -v "$PWD:/work" sizzle-build samples/Invoice/Invoice/Invoice.csproj
```

Der Bau des Images uebersetzt und beweist das Startprojekt; scheitert das, entsteht kein Image.

`sizzle doctor --lock eng/toolchain.lock.json` prueft, ob SDK, Lean und LeanCIL zum festgelegten
Stand passen.

## Neues Projekt

```xml
<!-- MeinProjekt.csproj -->
<Project Sdk="Sizzle.Sdk" />
```

```json
// global.json
{ "msbuild-sdks": { "Sizzle.Sdk": "0.1.0-pilot.1" } }
```

Der erste Release-Build legt `proofs/` an (Lean-Paket mit der Bibliothek `Sizzle`). Beweise
liegen unter `proofs/<Assembly>/<Methode>.lean`. Vorlage: [samples/Starter](../samples/Starter).

## 2. Regel an die Methode schreiben

Das Projekt referenziert `Sizzle.Contracts` und den Analyzer (siehe
`samples/Invoice/Invoice/Invoice.csproj`).

```csharp
using Sizzle.Contracts;

[Rule("I02", Title = "Nachlass")]
[Requires("0L <= discount && discount <= amount")]
[Ensures("result == checked(amount - discount)")]
[Example(100L, 30L, Returns = 70L)]
public static long ApplyDiscount(long amount, long discount) => checked(amount - discount);
```

- `[Requires]` und `[Ensures]` sind C#-Ausdruecke ueber die Parameter; `result` ist der Rueckgabewert.
- `[Example]` ist ein Fachfall. Mindestens einer je Regel ist Pflicht. Er wird an der gebauten DLL
  ausgefuehrt; ein abweichender Wert widerlegt die Regel.
- Der Analyzer meldet Tippfehler und nicht unterstuetzte Konstrukte sofort im Editor, an der
  Stelle im Attribut ([diagnostics.md](diagnostics.md)).

## 3. Beweis ablegen

Nach Konvention liegt der Beweis in `proofs/<Assembly>/<Methode>.lean` als Satz
`<Assembly>.<Methode>.obligation`. `[Rule(..., Proof = "...")]` nennt einen anderen Namen.
`sizzle emit-lean --contracts <Projekt> --framework net11.0 --rule I02` gibt den Solltyp aus.
Beispiele: `proofs/Invoice/*.lean`. Der Skill `.claude/skills/sizzle-proof` beschreibt das
Vorgehen Schritt fuer Schritt.

## 4. Bauen

```bash
dotnet build <Projekt.csproj> -c Release -p:SizzleVerifyOnBuild=true
```

Das Projekt setzt dafuer `SizzleLock` und `SizzleProofs` (siehe `eng/build/Product.props`).
Ohne Beweis oder nach einer Vertragsaenderung meldet der Build `error SZ3001` an der Methode.
Wer bewusst mit offenem Beweis weiterarbeiten will: `-p:SizzleUnproved=true`.

## 5. Freigabe pruefen

```bash
sizzle verify --project <Projekt.csproj> --lock eng/toolchain.lock.json --proofs proofs --out artifacts/sizzle
sizzle check  --project <Projekt.csproj> ... --assembly <Name>=<gebaute.dll> --delivered <Name>=<ausgelieferte.dll>
```

`verify` erzeugt je Regel den Nachweis samt Originalbericht von LeanCIL sowie `result.json`,
`report.md`, `report.sarif` und die abgeleitete Sollmenge `catalog.generated.json`. `check`
wiederholt nur die Entscheidung und vergleicht die Auslieferungsbytes.

## Erster Lauf

Der erste Pruefauftrag auf einem Rechner baut einmalig die gepruefte LeanCIL-Bibliothek. Sizzle
meldet das und hebt dafuer das Zeitlimit an. Der Vorrat liegt unter `~/.sizzle/cache`.
