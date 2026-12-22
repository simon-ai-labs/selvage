# Sizzle · Code-Review vom 22. Dezember 2026

**NO GO für den produktiven Einsatz von `1d8cdc8`.** Ein falscher Profilwert kann beim Aufräumen zur Löschung fremder Verzeichnisse führen. Ein Release-Build hat außerdem eine falsche markierte Methode übersehen. Ein weiterer Build hat allein nach Ausgabe der CLI-Hilfe alle Regeln für bewiesen erklärt. Die vorhandenen grünen Tests decken diese Fälle nicht ab. Die gesondert untersuchte lokale Korrektur des Paketbaus bestand die Gegenprobe Q2.

| Prüfstand | Abgrenzung |
|---|---|
| Revision | `ci/sast-sca` · `1d8cdc88a6623d8a7bda14ddf0b9689a4bbf31c5` · Tree `6386c8923567fbb7e5da28cafe302e062b46c5a7` · Pilot `0.1.0-pilot.1` |
| Auswahl | Bei Beginn stand der Arbeitsbaum auf `main` bei `60d77ac` mit lokalen Scan-Dateien. Während der Inventur wechselte er auf `1d8cdc8`. Alle 289 versionierten Dateien der ersten Prüfkopie wurden mit diesem Stand abgeglichen. Danach Arbeit in isolierten Kopien und lokalen Klonen mit abgetrenntem HEAD. |
| Fremde Änderungen | Die zuvor unversionierten Review-Notizen unter `docs/` lieferten frühere IDs. Separate Worktrees unter `.claude/` und vorhandene Ausgaben blieben außerhalb des Prüfumfangs. Späterer Stand `a93c9d7` ändert die Semgrep-SARIF-Aufbereitung. Parallel entstanden weitere Änderungen an Release, Setup, Paketierung, Status, Refuted und Payments. Sie sind vom Urteil ausgenommen. Einen separaten Kontrolllauf für die Paketkorrektur beschreibt Q2. |
| Ziel und Grenze | Bibliotheken für .NET 11 Release, CLI für net10.0, Windows x64 lokal, Linux x64 in GitHub Actions. Beurteilung einer lokalen Verifikations-Toolchain. Keine HTTP-API, Datenbank oder Migration. Keine Veröffentlichung, kein Eingriff in GitHub-Einstellungen. |
| Entscheidung | 1 bestätigter P0 und 5 bestätigte P1. Die IDs aus dem Vorbericht bleiben stabil, die heutige Priorität steht jeweils separat. Die beiden Fehler beim Build können unabhängig voneinander auftreten. Alle Aufgaben und Abnahmen stehen in [CODE_REVIEW_TASKS.md](CODE_REVIEW_TASKS.md). |

## 1. Was für eine Freigabe funktionieren muss

Der Prüfplan folgt dem möglichen Schaden. Datenverlust hat Vorrang. Danach kommen die Vollständigkeit des Regelbestands, die Bedeutung der Aussage und die Identität des ausgelieferten Artefakts. Die Beweiskette endet erst mit einer konsistenten Entscheidung. Installation und Diagnose entscheiden darüber, ob Entwickler diese Kette reproduzieren können. Als Soll gelten die versionierten Produktregeln in `AGENTS.md`, ADR-01 bis ADR-04, `docs/claims.md`, `docs/diagnostics.md` und die öffentliche Anleitung. ADR-05 ist ein Entwurf. Die normative Zusicherung ist auf den Methodenrumpf im modellierten CIL-Profil begrenzt.

| Ablauf und möglicher Schaden | Pflichtbeleg und Sollquelle | Befund im geprüften Stand |
|---|---|---|
| Frischer Lauf ohne Verlust von Nutzdaten | Nur eigene Ausgaben entfernen, ungültige Eingaben vor I/O ablehnen. AGENTS §§4–6, ADR-03 | Die Routine für alte Läufe löscht vor der Profilprüfung. Statisch bestätigt, CR-016. |
| C# → Compiler → Regelmenge → DLL | Jede markierte Methode, aktive Symbole, richtige Zeile, genau die gebaute DLL. ADR-01, ADR-03 | CI testet bedingte Quellen und checked. Der Generatorversuch G1 verliert eine Regel. P0-03. |
| Build → CLI → Ergebnis | Refuted, Unknown und fehlender Beweis müssen blockieren. AGENTS §§2–3, README | Normale Fehlvarianten stoppen. H1 meldet Erfolg ohne Ergebnis. P0-04. |
| IL → Lean → Beleg | Echte gepinnte Werkzeuge, exakter Satz, zulässige Axiome, mindestens eine zulässige Eingabe. ADR-04, claims | Lake-Build und Konformanz erfolgreich. Veränderte Aussage und Axiome blockieren im CI-Test. Die SDK-Version wird unzureichend geprüft, CR-017. |
| Freigabe und Versand | Approve schützt den Vertrag, Accept beweist zweimal, Check entscheidet ohne Build über jede deklarierte DLL. ADR-03 | Invoice zweimal 3/3, Austausch abgelehnt. Fehlendes Build-Artefakt, leere Freigabeliste und Katalogmodus zeigen F12, P0-05 und CR-018. |
| Abnahme und Rückmeldung | Alle Samples vollständig, jede Mutation konkret an der Quelle widerlegt, manipulierte Belege abgelehnt. AGENTS §§7–11 | Tatsächliche Läufe unten. Die Skripte sichern die genaue Zuordnung für künftige Änderungen nur teilweise ab, F13. Vollständige Diagnosematrix offen, U1. |
| Paket → erster Build → Betrieb | Quickstart außerhalb des Repos, nutzbarer CLI-Aufruf, reproduzierbares Paket und Freigabe des Tags | Das erste Paket enthält keine CLI, CR-021. Nach Vorbau funktioniert die Vorlage. CLI fehlt im Suchpfad, DX-01. Release-Herkunft und Wiederherstellung offen, U2. |

**Unabhängige Fachprobe.** Für Invoice I01 ergibt sich bei 0 Cent Rechnung und 1 Cent Zahlung ein Rest von max(0, 0 − 1) = 0 Cent, ganzzahlig ohne Rundung. Der Mutant lieferte −1. Die Meldung nannte `Amounts.cs(23,9)`, die verletzte Bedingung `(18,22)` und beide Parameter. Für Filing ist Zustand 6 bereits versandt. Ein erneutes Send (4) darf keinen weiteren Versand auslösen. M4 lieferte 22 = 6 + 16 × 1 statt 6. Das unabhängige Python-Modell erreichte 10 Zustände und 60 Übergänge und erkannte 6/6 Varianten. Der Beweis über einen Schritt ist keine Induktion über Ereignisfolgen.

## 2. Umfang und Prüftiefe

I = inventarisiert, S = Stichprobe, D = angegebener Pfad im Detail verfolgt, X = ausgeführt, CI = Ausführung aus dem zugeordneten Workflow. Die Einstufung bezieht sich auf den genannten Teil. Keine Behauptung einer zeilenweisen Prüfung aller Dateien.

| Dateien | Tiefe | Methode, Fundstellen und Grenze |
|---|---|---|
| Wurzel (12), `.github` (4) | I/D/X/CI | Solution, SDK-Auswahl, Build- und Paket-Props, README und vier Workflows. CI-Konfiguration und Lauf getrennt geprüft. Lizenz und Ignore-Dateien inventarisiert. Externe Merge-Regeln unbekannt. |
| `src/Sizzle.Contracts` (3), `Sizzle.Analyzers` (2), `Sizzle.Frontend` (11) | I/D/S/X | Spec, AttributeContracts, ContractAnalyzer, IR, AutoProof und LeanEmitter. Binder und Analyzer teilen Quellen. Grenzfälle über Frontend-Tests, keine unabhängige Vollprüfung aller Operatoren. |
| `src/Sizzle.Cli` (11) | I/D/X | Main, Options, CodeCatalog, ContractProject, VerifyPipeline, ApprovedContracts und Prober. Synthetische Gegenproben G1 bis D1. AssemblyInspector liest Metadaten via PEReader. Prober führt die Probe im Kindprozess aus. |
| `src/Sizzle.Backend.Lean` (6), `proofs` (15) | I/S/D/X | Extraktion bis CheckAsync und Decode, Binding.lean, Cil/Check.lean, Tests mit realem Lean. ConformanceData ist importierter Teststoff. Kein unabhängiger Korrektheitsbeweis des CIL-Modells oder des Kernels. |
| `src/Sizzle.Evidence` (6), `Sizzle.Reporting` (2) | I/D/S/X | ReleaseEvaluator, ToolIdentity, JSON-Schemata und Ausgabe von Konsole, Markdown und SARIF. Rohbericht, Identität, Exit-Code und Ergebnis stichprobenartig abgeglichen. Kein vollständiger SARIF-Verbrauchertest. |
| `src/Sizzle.Filing` (3), `reference` (2) | I/S/X | FilingKernel, Codec, Referenzmodell und Corpus. 47 Wrapper-Tests. Der Wrapper selbst ist kein Lean-Beweis. |
| `pack` (13), `eng` (12) | I/D/S/X/CI | SDK, Build-Targets, Templates, Setup, Pack, Coverage, Scan-Umfang, Container und Importer. `Dockerfile.verifier` in CI gebaut. `Dockerfile.build`, erneuter Import externer Fälle und eigenständiger Build-Paketverbrauch offen. |
| `samples` (123) | I/S/X/CI | Alle acht Sample-Gruppen einschließlich Refuted, alle drei Abnahmeskripte. Invoice und Filing im Detail. Editor-Konfiguration und Kopie der Starter-Bibliothek nur stichprobenartig. |
| `tests` (47) | I/S/D/X/CI | Drei Unit-Projekte, E2E, Legacy-Fixtures und Corpus. Assertions für Build, Check, Release, Enum und Manipulation geprüft. Diagnoseinventar U1. |
| `docs` (16), `spec` (1) | I/S/D | Claims, Quickstart, Status, Soundness und ADR-03 im Detail. Weitere ADRs, Annahmen und IR-Vertrag teilweise geprüft. Datenblatt, TeX und Bildmaterial nur inventarisiert. |

Summe 289. Nicht Teil des Quellinventars sind NuGet-Inhalte, Lean-/Lake-Installation, fremde Caches, generierte Beweise und Evidenz, `artifacts`, `bin`, `obj` und `.lake`. Neue Ausgaben dienten als Testbelege. Die Coverage-Auswertung zählt C# unter `src/`. Sie misst weder die Lean-Bibliothek noch MSBuild und Shell-Skripte.

**Praxisprobe für Coding-Agenten.** Eine weitere zulässige Enum-Konversion würde ADR-05, `spec/contract-ir-v1.md`, ContractBinder, IrTypeChecker, LeanEmitter, AutoProof und die Typauflösung der DLL betreffen. Das Verengen eines breiten Enum-Werts auf Int32 würde die erwartete Folge Int64, Int32, Bool in `tests/Sizzle.Frontend.Tests/EnumTests.cs:32–37` verletzen. Die Methoden `EnumIsItsUnderlyingIntegerAndKeepsItsNameInTheSignature` und `ProofFollowsComparisonsAndConversionsOfEnums` sowie die Enum-Abnahme sind die ersten Prüfungen. Prognose für die Fehländerung, kein mutierter Produktivcode. Der unveränderte Testbestand lief.

## 3. Bestätigte Befunde

Alle folgenden Befunde sind **Confirmed**. Die Häufigkeit im späteren Betrieb ist unbekannt. Die Belege unterscheiden ausführbare Kontrollen und statische Ableitungen. IDs wie P0-05 sind historische Bezeichner. Für die Priorisierung zählt die Einstufung in der Überschrift.

<a id="cr-016"></a>

### CR-016 · P0 · Datenintegrität · Aufräumen vor Prüfung des Zielpfads

**Statisch bestätigt, neu.** `src/Sizzle.Cli/Program.cs:97–109` übernimmt das Profil als Text. In `src/Sizzle.Cli/Pipeline/VerifyPipeline.cs:70,136–162` bildet `ProfileDirectory` daraus und aus dem Laufverzeichnis einen Pfad. `AcceptAsync` löscht dort rekursiv vor dem ersten `RunAsync`. Erst `CodeCatalog.cs:30–38` im selben Ordner validiert das Projektprofil. Auch `DeleteDecision` (VerifyPipeline, Z. 689–710) entfernt Dateien vor der Eingabeprüfung.

Wenn eine lokale Automatisierung irrtümlich einen bestehenden absoluten Verzeichnispfad anstelle des Profilnamens liefert, verwirft Path.Combine den vorangestellten Laufpfad. Die Existenzprüfung bestätigt dann genau das falsche Verzeichnis. Schreibrechte genügen für einen potenziell irreversiblen Verlust bereits beim Start. Der Standardwert ist sicher, die spätere Ablehnung des unbekannten Profils kommt zu spät. Keine Löschprobe ausgeführt. Nur validierte Profile zulassen, den kanonischen Unterordner vor jeder Änderung prüfen und ausschließlich eindeutig eigene Ausgaben bereinigen. Abnahme mit unangetasteten Kontrollmarken und normalem Zweitlauf. **[TASK-001](CODE_REVIEW_TASKS.md#task-001) · M**, mehrere Einstiege.

<a id="p0-03"></a>

### P0-03 · P1 · Vollständigkeit · Eine generierte Regel fehlt im erfolgreichen Build

**G1, offen für Source-Generatoren.** `pack/Sizzle.Build/build/Sizzle.Build.targets:34–53` schreibt die Pfade aus Compile und ReferencePath. `src/Sizzle.Cli/Pipeline/ContractProject.cs:176–206` erzeugt daraus eine neue Roslyn-Compilation. `CodeCatalog.cs:51–95` übernimmt nur die dort entdeckten Regeln. Die gesetzten Symbole und bedingten Dateien sind inzwischen getestet (`tests/Sizzle.E2E.Tests/BuildTests.cs`). Generatorausgaben fehlen im beobachteten Compile-Inventar.

Im gepackten SDK enthielt eine Test-DLL neben Outstanding die vom Generator hinzugefügte Methode `Second.Flip(bool b)` mit `[Verify]`, `Spec.Ensures((bool r) => r == b)` und `return !b`. Inspect bestätigte die Methode mit Token `0x06000001`. Der Build meldete 0 Fehler und `released=true` mit **genau einem** Ergebnis für Outstanding. Dieselbe Methode als Datei ergab `Second.cs(1,121)`, SIZ2001, b=false, Ist true, Soll false, CLI-Ergebnis 2, Build 1. Bei gemischten Projekten kann eine falsche Methode ausgeliefert werden, obwohl der Beweis der erfassten Regel korrekt ist. Ein Projekt ohne einzige erkannte Regel scheitert dagegen an der Leermengenprüfung.

Regelbestand aus der tatsächlich kompilierten Syntax inklusive Generatoren erfassen und dem Build zuordnen. Bei unvollständiger Erfassung blockieren. Bestehende Artefakte neu prüfen. **[TASK-002](CODE_REVIEW_TASKS.md#task-002) · L**, Compiler, Bindung und E2E.

<a id="p0-04"></a>

### P0-04 · P1 · Build-Integration · Die Hilfeausgabe gilt als Beweiserfolg

**H1, offen für fehlerhafte Optionen.** `src/Sizzle.Cli/Program.cs:39–45` beantwortet ein Hilfe-Token an jeder Position vor der Optionsprüfung mit Exit 0. `pack/Sizzle.Build/build/Sizzle.Build.targets:23–32,66–79` übergibt unter anderem den Timeoutwert und meldet Erfolg allein anhand des Exit-Codes. `pack/Sizzle.Sdk/Sdk/Sdk.targets:17–19` schützt zwei andere Eigenschaften.

Im fehlerhaften Kontrollprojekt aus G1 führte der Wert `--help` für die Timeout-Eigenschaft bei neuem Ausgabepfad zu CLI-Hilfe, Erfolgsmeldung für alle Regeln und Build 0. Es gab kein result.json. Der Standardlauf desselben Projekts widerlegte Flip. CI, die nur den Release-Build auswertet, würde das Artefakt akzeptieren. Ein nachgelagerter eigener Check mit frischen Belegen würde diese Lücke begrenzen. Optionswerte vorab prüfen und einen frischen positiven Nachweis für genau diese DLL verlangen. **[TASK-003](CODE_REVIEW_TASKS.md#task-003) · M**, CLI und Targets.

<a id="f12"></a>

### F12 · P1 · Auslieferung · Deklarierte Build-DLLs bleiben ungeprüft

**D1, teilweise behoben.** Nach ADR-03 und `docs/diagnostics.md:38` muss jede deklarierte DLL existieren und zu einer Pflichtregel gehören. `src/Sizzle.Cli/Pipeline/VerifyPipeline.cs:266–281,298–301,792–820` berücksichtigt für den Vorvergleich nur vorhandene Dateien, erweitert die erlaubten Namen um die Eingaben und prüft bei expliziter Lieferung nur die Lieferliste. `src/Sizzle.Evidence/ReleaseEvaluator.cs:157–181` prüft anschließend pro Pflichtregel.

Mit realer Invoice-Evidenz ergaben sowohl eine fehlende explizite Build-DLL bei korrekter Liefer-DLL als auch eine zusätzliche bestehende, unbenutzte Assembly ohne Lieferliste **Exit 0, 3/3**. Eine fremde zusätzliche Lieferung und der Austausch der Liefer-DLL wurden korrekt mit SIZ4002 und Exit 4 abgewiesen. Die Tests in `tests/Sizzle.E2E.Tests/CheckTests.cs:184–206` decken die Lieferseite ab. Das Problem betrifft die Aussage über die Vollständigkeit eines Releases. Der Test zeigt keinen falschen Beweis über die korrekte Invoice-DLL. Beide Listen gegen die aus den Regeln abgeleiteten Namen prüfen. **[TASK-004](CODE_REVIEW_TASKS.md#task-004) · M**, getrennte Eingangskontrollen.

<a id="cr-017"></a>

### CR-017 · P1 · Reproduzierbarkeit · SDK-Vorgabe wird nicht durchgesetzt

**V1, neu.** `src/Sizzle.Cli/Program.cs:297–304` prüft in Doctor nur das Präfix vor dem letzten Punkt gegen die installierten SDKs. `src/Sizzle.Evidence/Identity.cs:25–45` kennt die SDK-Vorgabe im Lock, speichert im Werkzeugnachweis lediglich Lean und Sizzle. `ReleaseEvaluator.cs:199–214` vergleicht die Lean-Version und den Beweisbaum. Das reicht für den Toolchain-Abgleich aus ADR-03 und Quickstart nicht aus.

Eine separate Lock-Testdatei mit SDK 11.0.999 und unveränderter Patch-Regel wurde bei installierten 10.0.405 und 11.0.100 von Doctor als vollständig gemeldet. Auch Check akzeptierte die unter 11.0.100 erstellte Invoice-Evidenz mit 3/3. Das versionierte Lock blieb unverändert. Die CI prüft abweichendes Lean. Eine Übereinstimmung des erzeugenden SDK ist damit nicht belegt. Bei einem SDK-Wechsel könnte eine alte Freigabe weiter gelten. Aufgelöste Version und relevante Lock-Felder mitführen, inkompatible oder fehlende Angaben blockieren. **[TASK-005](CODE_REVIEW_TASKS.md#task-005) · L**, Schema und Migration.

<a id="cr-021"></a>

### CR-021 · P1 · Paketierung · Erstes Release-Paket enthält keine CLI

**Q1, neu für den geprüften Commit.** Die in `docs/quickstart.md:18–21` vorgesehene lokale Paketierung endet in einem frischen Klon mit Exit 0. Unter tools enthält das SDK-Archiv nur toolchain.lock.json. Die Glob-Auswertung in `pack/Sizzle.Sdk/Sizzle.Sdk.csproj:19–28` erfolgt vor den Ausgaben der Projektverweise. `eng/release/pack.sh:24–31` prüft Existenz und schreibt Prüfsummen, prüft aber den Inhalt nicht. `pack/Sizzle.Sdk/Sdk/Sdk.props:20` benötigt tools/sizzle.dll.

Reproduziert unter SDK 11.0.100 und nochmals unter 10.0.400 ohne artifacts. Beide ersten Archive hatten 23 Einträge, davon einen unter tools. Die zweite Paketierung hatte 33 Einträge, darunter elf unter tools inklusive sizzle.dll. Das erste Paket ließ sich installieren. Die neue Anwendung scheiterte beim Init mit MSB3073, Build 1. Mit vorgebauter CLI gelang der Beweis. Der reguläre Verify-Workflow baut die CLI bereits vorab (Z. 38, 45). Auch der Tag-Workflow führt zuvor Tests mit CLI-Projektreferenz aus (`.github/workflows/release.yml:34–37`, `tests/Sizzle.Tests/Sizzle.Tests.csproj:8`). Es ist kein defektes veröffentlichtes Paket nachgewiesen. Der dokumentierte Weg aus einem sauberen Checkout ist betroffen.

Ausgabedateien erst nach dem Build erfassen, fertiges Archiv und Verbraucher mit leerem Cache testen. **[TASK-018](CODE_REVIEW_TASKS.md#task-018) · M**, Pack-Target und Integration. Die parallel entstandene Änderung ist separat unter Q2 erfasst.

<a id="cr-018"></a>

### CR-018 · P2 · Nebenwirkungen · Check baut im Katalogmodus

**K1, neu.** `src/Sizzle.Cli/Pipeline/VerifyPipeline.cs:351–359,686–699` ruft für `--contracts` den Standard-Overload auf. `ContractProject.cs:133–140,148–173,277–306` wählt damit ProjectAccess.Build einschließlich CoreBuild. Ein frisches synthetisches Vertragsprojekt ohne DLL hatte nach Check eine neue Release-DLL. Exit 4 wegen fehlender Belege verhinderte diese Dateierzeugung nicht. Der Projektmodus übergibt die Lesebeschränkung korrekt, siehe `CheckTests.cs:207 ff.`. Betroffen sind Nutzer der dokumentierten Zweitnotation, die einen unveränderten Auslieferungsordner erwarten. Zugriffsvorgabe durchreichen und die Datei-Inventare vor und nach Check vergleichen. **[TASK-006](CODE_REVIEW_TASKS.md#task-006) · M**, Legacy-Bindung.

<a id="p0-05"></a>

### P0-05 · P2 · Freigabevertrag · Leere genehmigte Liste wird akzeptiert

**A1, Restfehler.** `src/Sizzle.Cli/Pipeline/ApprovedContracts.cs:18–42,46–55` prüft Schema, Profil und Digest pro Eintrag. `VerifyPipeline.cs:303–335,941–953` setzt für ein fehlendes rules-Feld eine leere Liste ein. Eine explizite Schema-2-Datei mit leerem Array erlaubte 3/3 und Exit 0. Eine fehlende Datei ergab SIZ4019, eine regulär genehmigte Liste war gültig. Der Test `EvaluatorTests.cs:181` betrifft die leere abgeleitete Regelmenge. Das ist eine andere Eingabe. Die aktuelle Regelmenge wird weiterhin geprüft, der angeforderte Schutz gegen entfernte Regeln entfällt. Leere und unvollständige Freigaben vor Vergleich als SIZ4019 ablehnen. **[TASK-007](CODE_REVIEW_TASKS.md#task-007) · S**, Validierung und Negativfälle.

<a id="f13"></a>

### F13 · P2 · Abnahme · Die Skripte prüfen nicht jede Identität und Position

**Statisch bestätigt, teilweise behoben.** `samples/Invoice/Acceptance/run.sh:19–30` und `samples/Filing/Acceptance/run.sh:19–30` verbinden einen passenden Logtext mit irgendeinem Refuted-Status. `samples/Refuted/Acceptance/run.sh:25–38` vergleicht die Anzahl eindeutiger Meldungen mit der Anzahl textueller Marker. Ein Bericht mit korrektem Methodennamen und einer falschen Zeilennummer erfüllt diese Bedingungen unverändert. Die Ausgabeverzeichnisse werden inzwischen frisch erstellt und die aktuellen Varianten liefern konkrete Gegenbeispiele. Eine Regression der Quellposition würde unentdeckt bleiben. Pro Variante Signatur, Ort, Status, Eingaben und unerwartete Nebenfehler prüfen. **[TASK-008](CODE_REVIEW_TASKS.md#task-008) · M**, drei Skripte.

<a id="dx-02"></a>

### DX-02 · P2 · Diagnose · Ungültige Zahl führt zum Prozessabbruch

**H2, Restfehler.** `src/Sizzle.Cli/Program.cs:39–72,115–121` verwendet int.Parse. Bei `--timeout abc` endete Check mit unbehandelter FormatException, internem Stacktrace und Windows-Prozesscode −532462766. Keine fachliche Zeitgrenze wurde ausgelöst. Die allgemeine Hilfe funktioniert inzwischen, die Kurzform von approve in Z. 26 verlangt beim Ausführen zusätzlich mindestens das Lock. Automatisierungen erhalten keinen stabilen Diagnosepfad. Wertebereich und Syntax prüfen, Fehlercode dokumentieren und Exit 4 liefern. **[TASK-009](CODE_REVIEW_TASKS.md#task-009) · S**, Optionsparser.

<a id="dx-01"></a>

### DX-01 · P2 · Einrichtung · Windows-Setup lässt den dokumentierten CLI-Aufruf offen

**Q1, offen.** `docs/quickstart.md:11–34` setzt den Befehl sizzle voraus. `eng/setup/install.ps1:64–66,104–114` registriert das Template, `eng/setup/env.ps1:1–5` ergänzt den .NET-Pfad. Nach lokaler Installation war Get-Command sizzle erfolglos. Mit dem Paket aus B2 baute das Template mit einem bewiesenen Vertrag. Die CLI ist im nach Vorbau erstellten Paket enthalten und ließ sich explizit über dotnet aufrufen. Ohne diesen zusätzlichen Pfad scheitert der dokumentierte Doctor-Aufruf auf einem vorgerüsteten Windows-Profil. Der Linux-Container besitzt einen eigenen Starter. Windows-Aufruf bereitstellen und Beispiel testen. **[TASK-010](CODE_REVIEW_TASKS.md#task-010) · M**, Paket und Setup.

<a id="cr-019"></a>

### CR-019 · P2 · Architektur · Ein Quellprojekt benötigt das Filing-Sample

**Statisch bestätigt, neu.** `Sizzle.slnx:21`, `src/Sizzle.Filing/Sizzle.Filing.csproj:13` und `src/Sizzle.Filing/FilingKernel.cs:15–18` binden die Demonstration aus samples direkt in ein Projekt unter src ein. Der Wrapper ist damit ohne die Beispieldateien nicht baubar. Die CLI referenziert ihn nicht. Sein net10.0-Aufruf ist vom net11.0-Nachweis abzugrenzen. Als Beispiel samt Tests einordnen und den Umfang der Messung transparent halten. **[TASK-011](CODE_REVIEW_TASKS.md#task-011) · M**, Projektpfade und Testaufbau.

<a id="f15"></a>

### F15 · P3 · Dokumentation · Starter ist bereits auf Schema 2

**Statisch bestätigt, offen.** `docs/status.md:52` beschreibt die mitgelieferte Datei noch als Schema 1 mit bloßer Präsenzprüfung. `samples/Starter/sizzle.required.json:1–9` enthält Schema 2 und einen Vertragsdigest. Der Legacy-Leser in ApprovedContracts erklärt den historischen Fall, ändert aber den aktuellen Dateistand nicht. Korrektur verhindert unnötige Neugenehmigungen. **[TASK-012](CODE_REVIEW_TASKS.md#task-012) · S**, Status und Beispiel abgleichen.

<a id="cr-020"></a>

### CR-020 · P3 · Tests · Cleanup wartet und verschluckt den letzten Fehler

**Statisch bestätigt, aus F15 separat erfasst.** `tests/Sizzle.Tests/FakeTool.cs:80–95` wartet bei gesperrten Dateien pro Fehlversuch 50 ms und kehrt nach 20 erfolglosen Versuchen ohne Fehler zurück. Der normale Löschpfad beendet sofort. Das widerspricht der Testvorgabe in AGENTS §7 und kann Testverzeichnisse zurücklassen. Keine solche Sperre im Test provoziert. Ressourcen deterministisch freigeben, endgültige Fehler sichtbar machen. **[TASK-013](CODE_REVIEW_TASKS.md#task-013) · S**, Testhilfe.

### Verdachtsfälle, offene Fragen und frühere Befunde

Keine zusätzlichen Probable-Fälle. Folgende Punkte bleiben **Unverified** und zählen nicht als Defekte.

- <a id="u1"></a>**U1** · Der automatisierte Nachweis für jede einzelne Diagnose mitsamt Nachbarfall und exakter Position fehlt im Review. Der gezielte Abgleich der Diagnosematrix ist [TASK-014](CODE_REVIEW_TASKS.md#task-014). Zeitgesteuerte Prozessabbrüche bleiben entsprechend der Vorgabe ausgenommen.
- <a id="u2"></a>**U2** · Ob Required Checks, Tagfreigabe und unabhängige Herkunftsnachweise erzwungen werden, ist unbekannt. Release.yml erzeugt einen Entwurf nach SAST und SCA. Der eigentliche Freigabeschritt wird im Kommentar Menschen zugewiesen. Unsigned-Pilot, fehlender Wiederherstellungstest und fehlende externe Modellprüfung sind dokumentierte Grenzen. [TASK-015](CODE_REVIEW_TASKS.md#task-015) verlangt die fehlenden Betriebsbelege.
- <a id="u3"></a>**U3** · Parallele Verifikationen desselben Projekts schreiben nach `VerifyPipeline.cs:606–613,643` in denselben generierten Namensraum. Es wurde kein falsches Ergebnis aus Konkurrenz reproduziert. [TASK-016](CODE_REVIEW_TASKS.md#task-016) prüft die Isolation.
- <a id="u4"></a>**U4** · Regelwerk und Architekturentscheidungen zur direkten Referenz Reporting → Evidence (`src/Sizzle.Reporting/Sizzle.Reporting.csproj:7`) abgleichen. Reine Ergebnistypen können eine gemeinsame Vertragsgrenze bilden. Ein konkreter Schaden ist nicht belegt. [TASK-017](CODE_REVIEW_TASKS.md#task-017).

**Frühere Fälle.** P0-01 und P0-02 im geprüften Szenario behoben. ReleaseEvaluator prüft Fehlerstatus, Sollbeweis und Widersprüche (Z. 112–118, 284–320). Die CI-Regressionsfälle zu unvollständigen Fehlern, anderem Satz und anderer Methode bestanden. F14 für fehlende C#-Dateien durch `eng/coverage/summary.py` mit missing_sources und aktivem Grenzwert adressiert. P0-03 bis P0-05, F12, F13, F15 und DX-01/02 sind oben neu bewertet. Weitere historische Vorschläge und nicht einzeln reproduzierte Altverdachte wurden nicht als aktuelle Defekte übernommen.

**Optional (P4).** Im Paket eine verlinkte README mit erstem funktionierendem Aufruf beilegen. Beide Pack-Läufe weisen auf die fehlende Paket-README hin. Kein Einfluss auf die Wertung.

## 4. Bewertungsmatrix

Jede Zelle bewertet genau das benannte Kriterium im untersuchten Umfang. 2 erfüllt, 1 eingeschränkt, 0 wesentlich verfehlt, U unbekannt. N/A ist sachlich unanwendbar. Die rechte Spalte nennt die Zahl bewerteter gegenüber anwendbaren Kriterien sowie den Bereichswert. Die Brüche sind exakte Prozentwerte.

| Bereich und Tiefe | A | B | C | Bewertet · Wert |
|---|---|---|---|---|
| Softwarequalität D/X | **1** Bindung geteilt, zwei unterschiedlich behandelte Projektzugriffe in LoadAsync, CR-018 | **0** Benutzereingabe beendet Prozess, DX-02 | **U** Prozessobjekte werden entsorgt, gleiche Ausgabepfade unter parallelen Aufrufen ungeklärt, U3 | 2/3 · offen |
| Architektur D/S | **1** klarer CLI-Einstieg, Filing-Kopplung CR-019 | **1** Projekt in src benötigt Sample. Reporting-Vertrag zusätzlich offen, U4 | **2** Enum-Erweiterung über vorhandene IR- und Strategietypen, EnumTests Z. 32–77 | 3/3 · 66⅔ |
| Application Security S/X/CI | **N/A** lokale CLI ohne Nutzerkonten oder Mandanten | **0** Gegenprobe im Kindprozess, aber unvalidierter Löschpfad CR-016 | **1** Trivy und Semgrep erfolgreich, eingeschränkter Scanumfang, fehlender SDK-Abgleich CR-017 | 2/2 · 25 |
| Fachliche Korrektheit D/X | **0** Methode fehlt im Sollbestand, P0-03 | **1** Cent- und Zustandsgrenzen bestanden, ungültige Genehmigung P0-05 | **0** Check erzeugt DLL und akzeptiert unvollständiges Inventar, CR-018/F12 | 3/3 · 16⅔ |
| Testqualität D/X/CI | **1** konkrete Assertions für die geprüfte DLL und Klausel, Lücken F13 | **1** umfangreiche Manipulationsfälle, G1 und H1 fehlen | **1** reale Tests ohne Skips in CI, zeitabhängige Bereinigung CR-020 | 3/3 · 50 |
| Performance S/X | **U** Funktionsläufe ohne belastbare Lastreihe | **1** erneuter Build bei einer reinen Entscheidung, K1 | **U** Prober begrenzt Kandidaten, ProcessRunner sammelt Prozessausgaben im Speicher. Kein Spitzenlastnachweis | 1/3 · offen |
| Zuverlässigkeit D/X | **U** Cancellation und Prozessabbruch im Code, echte Budgetüberschreitung bewusst ungetestet | **0** Wiederanlauf kann falschen Ordner bereinigen, CR-016 | **1** Reports und Quellort funktionieren bei I01, H2 liefert Stacktrace | 2/3 · offen |
| Developer Experience X | **0** erster Paketbau unvollständig, CR-021, Doctor-Aufruf offen, DX-01 | **1** präzise Gegenbeispiele, Optionen fehlerhaft, DX-02 | **2** isolierte Frontend- und Komponententests ohne Lean möglich, 723 lokal bestanden | 3/3 · 50 |
| AI Readiness S/X | **2** klare Projektgrenzen und nachvollziehbare Regeln in AGENTS und ADRs | **1** IR und JSON verfügbar, Schema und CLI-Beispiel unvollständig, docs/status und DX-02 | **1** Regressionssuiten erkennen Mutanten, generierte Methode entgeht Erkennung, G1 | 3/3 · 66⅔ |
| Dokumentation D/X | **1** Windows-Befehl fehlt nach Einrichtung, DX-01 | **1** Status und Starter-Schema widersprechen sich, F15 | **1** Quickstart und Lock vorhanden, Katalog-Nebenwirkung entgegen ADR-03, CR-018 | 3/3 · 50 |
| Produktionsreife S/CI | **U** Scan- und Proof-Jobs belegt, plattformseitige Pflicht unbekannt | **0** Paketinhalt hängt vom vorherigen Build ab, CR-021. Pilot unsigniert, SBOM nicht nachgewiesen | **U** Paket-Rollback und Wiederherstellung nicht vorgeführt, U2 | 1/3 · offen |

**Kein Gesamtwert.** Die offenen Bereiche benötigen Nachweise zu Parallelbetrieb, Lastgrenzen, Abbruch, Merge-Vorgaben und Wiederherstellung. Bereichswerte folgen 100 × Summe / (2 × anwendbare Kriterien). Keine Ersatzwerte für U. Die Blocker tragen die Entscheidung bereits unabhängig von Punkten und offenen Fragen.

## 5. Ausführungsprotokoll

**Umgebung.** Windows x64, PowerShell und Git Bash 5.2.37, Python 3.14.0, .NET SDK 11.0.100 mit zusätzlich 10.0.405 im isoliert gewählten Toolpfad, Roslyn-Paket 5.12.0, MSTest 3.10.4, Lean 4.35.0 (eb6cafb), Lake 5.0.0-src. Standard-SDK des ersten Hosts war 10.0.400. Die Windows-Läufe ergänzen den Linux-Nachweis. Lokale Eingaben waren die Repo-Fixtures und synthetische Projekte.

**Verzeichnisse und Vorbedingungen.** R steht für das Wurzelverzeichnis der isolierten Prüfkopie, C für einen frischen Testklon, P für den separaten Abnahmeklon und T für ihr gemeinsames temporäres Elternverzeichnis. Alle Befehle ohne abweichende Angabe starten im genannten Root. Home, TEMP, CLI-Home und NuGet-Cache lagen im Prüfbereich. Der Offline-Feed enthielt lokale Fremdpakete ohne Sizzle. NuGet.Config im Elternverzeichnis beschränkte Restore auf diesen Feed, die Samples ergänzten die lokal gepackten SDKs. NuGetAudit war lokal aus, Trivy wurde gesondert ausgeführt. Telemetrie, MSBuild-Server und Node-Reuse aus, vier logische Prozessoren für dotnet, UseSharedCompilation=false in den erfolgreichen lokalen Wiederholungen. Keine vorhandene Evidenz aus dem Nutzerprojekt verwendet.

| ID / Ort | Bereinigter Befehl | Ergebnis und Exit |
|---|---|---|
| R1 · R | `python reference/check_workflow.py --check` | 0, 10 Zustände, 60 Übergänge, 76 ungültige Eingaben, 6/6 Fehler erkannt |
| B1 · R | `dotnet build Sizzle.slnx -c Release -m:1 --disable-build-servers -v:n` | 0, 0 Warnungen, 0 Fehler. Der Solution-Build allein verifiziert nicht alle Samples. |
| L1 · R/proofs, P/proofs | `lake build Sizzle Sizzle.Cil.Conformance` | beide 0, 14 Jobs in R. Echte Bibliothek einschließlich Konformanz und Selbsttests. |
| L2 · R | `dotnet artifacts/bin/Sizzle.Cli/release/sizzle.dll doctor --lock eng/toolchain.lock.json --proofs proofs` | 0 mit Original-Lock |
| B2 · R | `dotnet pack pack/Sizzle.Sdk -c Release -o artifacts/packages --no-build -m:1` und `dotnet pack pack/Sizzle.Templates -c Release --no-build -m:1 -o artifacts/release` | je 0, Vorversuch mit lokal zusammengestelltem Paketverzeichnis |
| B3 · P | `bash eng/release/pack.sh` und `dotnet pack pack/Sizzle.Sdk -c Release -o artifacts/packages -v q -nologo -m:1` | je 0, SDK, Template, Setup, Lock, SHA256SUMS. Kein Tag erzeugt. |
| S1 · P | `bash samples/Invoice/Acceptance/run.sh` und `bash samples/Filing/Acceptance/run.sh` | je 0. Referenzen 3/3 und 1/1 Proven. I01–I03 und M1–M6 jeweils genau eine Refutation. |
| S2 · P | `bash samples/Refuted/Acceptance/run.sh` | 0. Starter 4, Native 5, Examples 10, Objects 30, Enums 6 bewiesen. Refuted 55/55 widerlegt. |
| S3 · P | JSON und Build-Logs aus `artifacts/acceptance` mit Python ausgewertet | 0. 59/59 positive Methoden, 64/64 erwartete Widerlegungen mit Argumenten und je einem eindeutigen SIZ2001-Ort nach Entfernen der MSBuild-Wiederholungen. Die negativen Berichte haben Exit 2, released=false. |
| SC · separate Kopie | `dotnet restore Sizzle.slnx --use-lock-file -m:1`, `trivy fs --cache-dir <lokaler-Cache> --skip-db-update --offline-scan --no-progress --scanners vuln --include-dev-deps --list-all-pkgs --severity UNKNOWN,LOW,MEDIUM,HIGH,CRITICAL --exit-code 1 --format json --output ../trivy.json .`, `python eng/security/check_scope.py trivy ../trivy.json` | alle 0. Trivy 0.76.2, lokale DB vom 14.11.2026, 18 Projekte, keine Umfangsfehler. Für die neuere CI-Version siehe unten. |
| Q1 · P und externes Testprofil | `./eng/setup/install.ps1 -PackageSource artifacts/release -SkipToolchain`, `. $env:USERPROFILE/.sizzle/env.ps1`, `Get-Command sizzle`, `dotnet new sizzle -n MyProject`, in MyProject `dotnet build -c Release` | Setup und New je 0, sizzle nicht gefunden. Build 1 wegen fehlender CLI im Archiv. Nach vorangehendem Solution-Build in R mit B2, neuem Cache und `dotnet build -c Release -m:1` dagegen 0 und eine bewiesene Regel. Kein Download-Test. |
| T1 · R | MSTest-Befehle unten | 464 + 212 + 47 Unit-Tests, 0 fehlgeschlagen, 0 übersprungen. 103/103 E2E mit echtem Lean, 0 übersprungen. Vier erfolgreiche Runner-Exits 0. Lokale Auswertung 0, **97,4 % Zeilen (4088/4196)** und **94,0 % Zweige (3507/3730)**. |

**Tests und abweichende Startversuche.** Im ersten Windows-Kontext konnte Git Bash nicht starten (−1073741502). Der Standardaufruf `dotnet build Sizzle.slnx -c Release` endete nach MSBuild-Serverproblemen mit 1. B1 lieferte den sauberen Kontrolllauf. Die direkten Aufrufe von `dotnet test tests/<Projekt> -c Release --no-build -m:1 -nologo -v q --logger "console;verbosity=normal" --logger "trx;LogFilePrefix=<Name>" --collect "Code Coverage;Format=cobertura" --results-directory artifacts/coverage` erreichten den VSTest-Datensammler nicht. Exit 1 für Komponenten, Frontend und E2E, kein verwertbarer Lauf für Filing vor dem Verbindungsabbruch. Ein erster alternativer Build mit globalem OutputType=Exe scheiterte mit MSB3030 (1). Inkrementell fehlte der Testadapter beim Start (−532462766). Ein vollständiger Neuaufbau der Testprojekte löste das Problem. Nach Wiederverbindung wurden die blockierten ersten Shellversuche in C und P beendet (Coverage −1, Pack 127). B3 und S1/S2 liefen ohne gemeinsamen Compiler. Der unterbrochene E2E-Lauf wurde neu gestartet. Die Fehlstarts zählen als Umgebungsprobleme, nicht als bestandene Tests.

Für T1 stand p nacheinander für Sizzle.Tests, Sizzle.Frontend.Tests, Filing/Sizzle.Filing.Tests und Sizzle.E2E.Tests, n bezeichnet den letzten Pfadteil. Die Lösung war zuvor vollständig gebaut. Das Testverfahren verwendete dieselben Testquellen.

```powershell
dotnet build "tests/$p" -c Release -m:1 -t:Rebuild --no-restore -p:BuildProjectReferences=false -p:EnableMSTestRunner=true
dotnet "artifacts/bin/$n/release/$n.dll" --no-progress --report-trx --results-directory "$R/artifacts/mtp/$n" --coverage --coverage-output-format cobertura
python eng/coverage/summary.py artifacts/mtp --files
```

**Synthetische Prüfungen.** In R war `$cli = 'artifacts/bin/Sizzle.Cli/release/sizzle.dll'`. Für D1, A1 und V1 wurde das Invoice-Referenzverzeichnis von dem ersten PowerShell-Durchlauf vor S1 in T/check kopiert. Kein generierter Beweis wurde editiert. Der erste Lauf nutzte `dotnet build samples/Invoice/Invoice -c Release -m:1 -v:m -nologo -p:SizzleVerifyOnBuild=true -p:SizzleOutput=<absolutes Referenzverzeichnis> -p:InvoiceVariant=Reference` (0). I01 bis I03 und entsprechend Filing mit FilingVariant M1 bis M6 lieferten jeweils Build 1. Die unveränderten Varianten in P bestätigten den Befund.

```powershell
$dll = 'artifacts/bin/Invoice/release_net11.0/Invoice.dll'
$common = @('--project','samples/Invoice/Invoice/Invoice.csproj','--compilation','artifacts/acceptance/Invoice/Reference/Invoice.compilation.txt','--lock','eng/toolchain.lock.json','--proofs','proofs')
dotnet $cli check @common --out ../check --assembly "Invoice=$dll" --delivered "Invoice=$dll"
dotnet $cli approve @common --out ../check --required ../ok.json
dotnet $cli accept @common --out ../accepted --assembly "Invoice=$dll" --required ../ok.json
```

- **D1** · Obige Kontrolle 0. Nur den expliziten Build-Pfad durch absent.dll ersetzen ergab 0. Ohne delivered und mit zusätzlichem `--assembly "Unused=$cli"` ebenfalls 0. Zusätzliche `--delivered "Unused=$cli"` oder `--delivered "Invoice=$cli"` anstelle der korrekten Lieferung ergaben jeweils 4 und SIZ4002.
- **A1** · Approve 0, Accept 0 mit zwei frischen Läufen zu je drei Regeln. `dotnet $cli check @common --out ../check --assembly "Invoice=$dll" --required <Datei>` ergab für korrektes Schema 2 mit drei Einträgen 0, fehlende Datei 4, leeres Array 0 und null 4 mit generischer Fehlermeldung. Jeweils Profil net11-release.
- **V1** · In L2 und D1 nur den Lock-Pfad durch die synthetische Kopie mit geändertem verifierSdk.version ersetzen. Beide 0. Keine Änderung der installierten Tools oder der Projektdatei.
- **K1** · `dotnet $cli check --catalog tests/fixtures/catalog.json --contracts ../Legacy/Legacy.csproj --lock eng/toolchain.lock.json --out ../legacy-check --proofs proofs --assembly "Invoice=$dll"` aus R. Net10.0-Klassenbibliothek mit einer statischen Methode. Test-Path für bin/Release/net10.0/Legacy.dll vor dem Aufruf false, danach true. Exit 4.
- **G1** · In T/Gen erzeugte ein ISourceGenerator über AddSource die oben beschriebene öffentliche statische Klasse mit Flip. Roslyn-Referenzen aus dem SDK. `dotnet build ../Gen -c Release -m:1` in R ergab 0. T/Consumer nutzte Starter/global.json, Amounts.cs des Templates und Gen.dll als Analyzer. `dotnet build -c Release -m:1 -p:EmitCompilerGeneratedFiles=true` ergab 0. `dotnet ../repo/artifacts/bin/Sizzle.Cli/release/sizzle.dll inspect bin/Release/net11.0/Consumer.dll --method "System.Boolean Second::Flip(System.Boolean)"` zeigte die Signatur. Compile-Liste ohne Second.g.cs. T/Control mit identischem Text als Second.cs ohne Generator meldete bei `dotnet build -c Release -m:1` Exit 1.
- **H1/H2** · Im selben Kontrollprojekt `dotnet build -c Release -m:1 --no-restore -p:SizzleOutput="$T/opt-check" -p:SizzleTimeoutSeconds=--help` ergab 0 ohne Ergebnisdatei. In R ergab `dotnet $cli check @common --out ../check --timeout abc` den Prozessabbruch. `dotnet $cli verify --help` ergab 0, `dotnet $cli approve --project samples/Invoice/Invoice/Invoice.csproj --required ../temp-approval.json` ergab 4 wegen des fehlenden Lock-Arguments.

**Paketkontrollen.** Im dritten Klon ohne artifacts mit `dotnet --version` 10.0.400 ergaben `bash eng/release/pack.sh` und danach `dotnet pack pack/Sizzle.Sdk -c Release -o artifacts/second -v:q -m:1` jeweils Exit 0. Prüfung beider Dateilisten mit Python zipfile.ZipFile.namelist und Vergleich mit P (SDK 11.0.100) siehe CR-021.

**Q2 · Gesonderte Gegenprobe außerhalb der bewerteten Revision.** In einem neuen lokalen Klon von `a93c9d7` wurden ausschließlich vier parallel geänderte Dateien aus dem Arbeitsbaum übernommen. SHA-256-Präfixe zum Abgleich sind `pack/Sizzle.Sdk/Sizzle.Sdk.csproj` (0D68BEF06BB6), `pack/Sizzle.Templates/Sizzle.Templates.csproj` (E22959DA4226), `pack/README.md` (6EA4A62ADA79) und `eng/setup/install.ps1` (9F8A95532FEA). Unter SDK 11.0.100 ohne artifacts ergaben `bash eng/release/pack.sh` und die Q1-Schritte mit neuem Profil und leerem Paketcache jeweils 0 für Pack, Setup, New und Build. Das erste Archiv hatte 34 Einträge, davon elf unter tools inklusive CLI. Der Release-Build bewies die Template-Methode ohne Warnung. Damit ist der Paketfehler in diesem Ausschnitt für diesen Lauf behoben. Der separate Befehl sizzle blieb unauffindbar. Die übrigen Änderungen, der vollständige lokale Stand und ein Release-Tag wurden dabei nicht abgenommen.

### CI und Quellen

Die GitHub-Prüfung verwendete den temporären Merge `14780a1f7a5e8343d7dd7627a16308403e1f258e`. Der [Vergleich zum Prüfstand](https://github.com/simon-ai-labs/sizzle/compare/1d8cdc88a6623d8a7bda14ddf0b9689a4bbf31c5...14780a1f7a5e8343d7dd7627a16308403e1f258e) ergab null geänderte Dateien. Die Commit-IDs bleiben verschieden.

- [Verify, Job 157491461705](https://github.com/simon-ai-labs/sizzle/actions/runs/51012095320/job/157491461705) · Ubuntu 24.04, Verifier-Image, S1/S2 und `bash eng/coverage/run.sh` erfolgreich. 464 + 212 + 47 + 103 = **826 bestanden**, 0 Fehler, 0 übersprungen. Gemessen **97,4 % Zeilen (4087/4196)** und **94,0 % Zweige (3506/3730)**. Beide Grenzen 90 %. Die Logauswertung bestätigte unter anderem AlteredRawReportIsRejectedAsTampered, ReportOfAProofOfAnotherStatementIsRejected, SwappedDeliveredAssemblyIsRejected und ApprovalBindsTheContractButNotTheImplementation.
- [Semgrep](https://github.com/simon-ai-labs/sizzle/actions/runs/51012096650/job/157490707825) 1.190.0 und [Trivy](https://github.com/simon-ai-labs/sizzle/actions/runs/51012096545/job/157490706602) 0.77.0 gemäß Workflow-Pins. Jobs erfolgreich, Umfang 150 erwartete Quelldateien bzw. 18 Projekte und jeweils null Umfangsprobleme. Die SCA-Aussage betrifft NuGet-Pakete. SDK, Lean und Container-Images sind ausgeklammert. Lokales Semgrep nicht verfügbar. Keine Aussage über erzwungene Branch-Regeln.
- Primärquellen, abgerufen am 22.12.2026 · [Lean v4.35.0](https://github.com/leanprover/lean4/releases/tag/v4.35.0), [Path.Combine für .NET 10](https://learn.microsoft.com/en-us/dotnet/api/system.io.path.combine?view=net-10.0), [Path.Combine für .NET 11](https://learn.microsoft.com/en-us/dotnet/api/system.io.path.combine?view=net-11.0), [Directory.Delete](https://learn.microsoft.com/en-us/dotnet/api/system.io.directory.delete?view=net-10.0), [SDK-Auswahl und RollForward](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json). Aussagen zur Generatorerfassung beruhen auf G1 mit dem verwendeten SDK. Keine neue Behauptung zur vollständigen Äquivalenz mit ECMA-335.
