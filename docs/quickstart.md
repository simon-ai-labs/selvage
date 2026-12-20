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

## 2. Neues Projekt

```powershell
dotnet new install artifacts\packages\Sizzle.Templates.0.1.0-pilot.1.nupkg
dotnet new sizzle -n MeinProjekt
```

Die Vorlage legt `MeinProjekt.csproj` (`<Project Sdk="Sizzle.Sdk" />`), `global.json` und eine
bewiesene Beispielmethode an. Solange das Paket `Sizzle.Sdk` nicht auf einem Feed liegt, braucht
das Projekt eine `nuget.config`, die auf `artifacts/packages` zeigt (siehe
[samples/Starter](../samples/Starter)).

**Bestehendes Projekt:** in der Projektdatei `Sdk="Microsoft.NET.Sdk"` durch `Sdk="Sizzle.Sdk"`
ersetzen und `Sizzle.Sdk` in `global.json` unter `msbuild-sdks` eintragen. Fuer Web-Projekte
(`Microsoft.NET.Sdk.Web`) ist das noch nicht erprobt.

## 3. Regel in die Methode schreiben

```csharp
using Sizzle;

[Verify]
public static long ApplyDiscount(long amount, long discount)
{
    Spec.Requires(0L <= discount && discount <= amount);
    Spec.Ensures((long result) => result == checked(amount - discount));

    return checked(amount - discount);
}
```

Keine Registrierung, kein Zusatzprojekt, keine Lean-Datei. Der Analyzer meldet Tippfehler und nicht
unterstuetzte Konstrukte im Vertrag ([diagnostics.md](diagnostics.md)).

## 4. Bauen

```bash
dotnet build -c Release
```

Sizzle erzeugt den Beweis, Lean prueft ihn gegen die gebaute DLL. Ergebnisse liegen unter
`obj/sizzle/net11-release/` (`result.json` im Schema 2, `report.md`, je Regel der Nachweis).
Debug-Builds pruefen nicht.

## 5. Freigabe

```bash
sizzle approve --project <Projekt.csproj> --lock <toolchain.lock.json> --proofs proofs --out obj/sizzle --required sizzle.required.json
sizzle accept  --project <Projekt.csproj> --lock <toolchain.lock.json> --proofs proofs --out obj/sizzle-accept --required sizzle.required.json
sizzle check   --project <Projekt.csproj> ... --assembly <Name>=<gebaute.dll> --delivered <Name>=<ausgelieferte.dll>
```

- `approve` haelt die Pflichtregeln in `sizzle.required.json` fest. Liegt die Datei im Projekt,
  meldet jeder Build `SIZ4003`, sobald eine dieser Regeln verschwindet.
- `accept` fuehrt zwei getrennte Frischlaeufe aus und schreibt `acceptance.json`.
- `check` wiederholt nur die Entscheidung und vergleicht die Auslieferungsbytes (`SIZ4002`).

## Erster Lauf

Der erste Pruefauftrag auf einem Rechner baut einmalig die gepruefte LeanCIL-Bibliothek. Sizzle
meldet das und hebt dafuer das Zeitlimit an. Der Vorrat liegt unter `~/.sizzle/cache`.
