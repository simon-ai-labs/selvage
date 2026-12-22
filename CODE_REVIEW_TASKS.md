# Sizzle · Aufgaben zur Freigabeprüfung

Bezug ist [CODE_REVIEW.md](CODE_REVIEW.md) für `1d8cdc8` vom 22.12.2026. **TASK-001 bis TASK-005 und TASK-018 sperren die Freigabe durch bestätigte Fehler.** TASK-014 und TASK-015 schließen Nachweislücken. Die übrigen Aufgaben adressieren begrenzte Risiken und offene Prüffragen. Jede Aufgabe ist einzeln abnehmbar. Vor einer Umsetzung auf neueren Branches die Ausgangslage erneut prüfen.

Alle Testbefehle starten im Repository-Root, sofern kein anderer Ort genannt ist. Neue oder geänderte Diagnosecodes im selben Schritt in `docs/diagnostics.md` dokumentieren. Beweisrelevante Änderungen schließen mit einem warnungsfreien Release-Build, allen Tests, beiden 90-%-Grenzen sowie unveränderten und gebrochenen Samples mit realem Lean ab. Die Prüfung umfasst `dotnet build Sizzle.slnx -c Release`, die drei Skripte unter `samples/{Invoice,Filing,Refuted}/Acceptance/run.sh` nach SDK-Pack und `bash eng/coverage/run.sh`. Verbindlich sind vollständige Ergebnisse je Pflichtfall.

## Freigabesperren

<a id="task-001"></a>

- [ ] **TASK-001 · Löschziele vor jeglicher Bereinigung validieren**
  - [CR-016](CODE_REVIEW.md#cr-016) · P0 · CLI-Verantwortliche · unabhängig · M, mehrere Dateizugriffe.
  - In Program.Options und VerifyPipeline Profile vor der ersten Änderung validieren. Ziel auf den vorgesehenen Laufordner beschränken, kanonischen Unterpfad und Zugehörigkeit prüfen. Die bestehende Eliminierung veralteter Ergebnisse erhalten.
  - Abnahme in isolierter Testablage mit Kontrollmarken. Ungültige Profile einschließlich Pfadangaben ergeben Diagnose und Exit 4 ohne Dateiveränderung. Ein gültiger zweiter Lauf bereinigt ausschließlich seine eigenen Ausgaben. Keine Löschtests an echten Benutzerverzeichnissen.
  - `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~ReleaseTests` sowie CheckTests und VerifyTests. Vorher und nachher identische Kontrollmarken nachweisen.

<a id="task-002"></a>

- [ ] **TASK-002 · Vollständigkeit der kompilierten Regeln nachweisen**
  - [P0-03](CODE_REVIEW.md#p0-03) · P1 · Compiler- und SDK-Team · unabhängig · L, Compileranbindung und Belegformat.
  - In Sizzle.Build.targets, ContractProject und CodeCatalog den Bestand aus der tatsächlichen Compilation einschließlich Generatorausgaben erfassen und dem Build zuordnen. Fehlende Erfassung muss den Build blockieren. Keine zweite abweichende Generatorausführung als Ersatz.
  - G1 als E2E-Projekt mit gültiger Handmethode und generierter falscher Methode hinzufügen. Abnahme verlangt zwei erfasste Regeln, konkrete Widerlegung für false, richtiges Quellmapping, negativen Build und keine Freigabe. Korrigierter Generator ergibt zwei Beweise. Bei unvollständigen Inputs muss ein technischer Fehler entstehen.
  - `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~BuildTests`. Zusätzlich Conditional- und Checked-Tests sowie alle Sample-Abnahmen prüfen.

<a id="task-003"></a>

- [ ] **TASK-003 · Den Erfolg des Builds an einen frischen Beleg koppeln**
  - [P0-04](CODE_REVIEW.md#p0-04) · P1 · Build-Integration und CLI · unabhängig, mit TASK-009 abstimmen · M.
  - In Program.Main Hilfe nur als tatsächliche Hilfeanfrage interpretieren. Die Targets müssen Parameter validieren und positive Entscheidung, aktuelle Laufzuordnung, Profil und DLL-Identität prüfen. Ein früheres result.json darf keinen neuen Build bestätigen.
  - H1 einmal mit leerem Ausgabeordner, einmal mit altem Erfolg ausführen. Beide Fälle müssen mit Diagnose scheitern, ohne positive Beweismeldung. Direkte Hilfe bleibt nutzbar. Intakte Methode mit regulärem Timeoutwert bleibt grün.
  - `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~BuildTests` und `dotnet test tests/Sizzle.Tests -c Release --filter FullyQualifiedName~CliTests`. Log, Prozesscode und Ergebnis gemeinsam prüfen.

<a id="task-004"></a>

- [ ] **TASK-004 · Beide Artefaktlisten vollständig prüfen**
  - [F12](CODE_REVIEW.md#f12) · P1 · Evidence- und CLI-Team · unabhängig · M, getrennte Eingangslisten.
  - In VerifyPipeline.LoadAsync und DecideAsync gültige Namen ausschließlich aus der Pflichtmenge ableiten. Explizite Build- und Lieferpfade separat auf Existenz und Zuordnung prüfen. Für dieselbe Regel die Identität beider Seiten vergleichen.
  - Bei gültiger Invoice-Evidenz müssen fehlende, zusätzliche oder vertauschte DLLs in jeder Liste SIZ4002, Exit 4 und keine positive Entscheidung liefern. Passende Kopien bleiben gültig. Zusätzliche Ergebnisse dürfen keine veralteten Freigaben hinterlassen.
  - `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~CheckTests`. D1 und den existierenden Test EveryDeclaredDeliveryMustExistAndBelongToTheRules nebeneinander ausführen.

<a id="task-005"></a>

- [ ] **TASK-005 · Erzeugendes SDK und Lock wirksam vergleichen**
  - [CR-017](CODE_REVIEW.md#cr-017) · P1 · Toolchain und Evidence · unabhängig · L, versionierte Evidenz und Kompatibilität.
  - Aufgelöstes SDK beim Build erfassen, zulässige RollForward-Regel abgleichen und die verpflichtenden Lock-Felder für Doctor, Verify und Check konsistent definieren. Ausgabeformat versionieren. Bestehende Belege ohne Pflichtdaten dürfen keinen stillen Erfolg liefern.
  - V1 muss mit inkompatiblem Lock eine technische Diagnose und Exit 4 liefern. Mit passender Version positiv, mit nur installiertem, aber nicht gewähltem falschen SDK negativ prüfen. Unveränderten Lean-Abgleich beibehalten.
  - `dotnet test tests/Sizzle.Tests -c Release --filter FullyQualifiedName~ToolchainTests` und CheckTests. Vor Freigabe vollständige Abnahme mit der festgelegten Toolchain dokumentieren.

<a id="task-018"></a>

- [ ] **TASK-018 · Bereits beim ersten Packen ein vollständiges SDK ausliefern**
  - [CR-021](CODE_REVIEW.md#cr-021) · P1 · Packaging · unabhängig · M, Buildreihenfolge und Konsumententest.
  - CLI-Dateiliste in Sizzle.Sdk.csproj erst nach Erzeugung der Ausgaben bestimmen. In eng/release/pack.sh zwingende Dateien des fertigen Archivs prüfen. Kein Vertrauen auf ein vorher ausgeführtes Testprojekt.
  - In einem neuen Checkout ohne artifacts einmal `bash eng/release/pack.sh` aufrufen. ZIP-Inventar muss CLI, Laufzeitkonfiguration, Abhängigkeiten, Lock, Targets, Analyzer und Proof-Bibliothek enthalten. In leerem Paketcache ausschließlich diese Ausgabe installieren und `dotnet new sizzle -n MyProject` ausführen. In MyProject muss `dotnet build -c Release` die Methode beweisen. Bei der zweiten Paketierung muss die erforderliche Dateiliste gleich sein.
  - Beleg sind Inventar und Verbraucherprotokoll jeweils für die getesteten SDK-Versionen. Die kaputte Variante muss am Quellort widerlegt werden. Q2 zeigt bereits eine erfolgreiche Gegenprobe mit der lokalen Änderung unter SDK 11. Diese Arbeit vor der Umsetzung einbeziehen.

## Fehlende Freigabenachweise

<a id="task-014"></a>

- [ ] **TASK-014 · Diagnoseabdeckung pro Code nachweisen**
  - [U1](CODE_REVIEW.md#u1) · Pflichtnachweis · Testverantwortliche · nach den Diagnoseänderungen · M.
  - Diagnoseinventar aus Model, SzDiagnostics, SDK- und Build-Targets mit docs/diagnostics.md abgleichen. Je Code produzierenden Test, Nachbarfall und erwartete Position benennen. Zeitabhängige Ausnahmen explizit dokumentieren.
  - `bash eng/coverage/run.sh` mit echtem Lean und die Sample-Skripte ausführen. Erfolgsbedingung ist eine lückenlose Zuordnung zu tatsächlich ausgeführten Assertions. Eine unzugeordnete Pflichtdiagnose hält den Nachweis offen, auch bei hoher Coverage.

<a id="task-015"></a>

- [ ] **TASK-015 · Release-Kandidat und Wiederherstellung belegen**
  - [U2](CODE_REVIEW.md#u2) · vor Veröffentlichung · Release Management · nach TASK-001 bis TASK-005, TASK-018 und TASK-014 · Aufwand offen, Plattformrechte erforderlich.
  - Required Checks, Veröffentlichung des Entwurfs und verantwortliche Freigaberolle lesend abgleichen. Für den konkreten Tag Commit, getestete Paketdigests, Proof-Job, Herkunft, Signaturstatus und Komponentenliste vorlegen. Den bisherigen Stand in einem isolierten Profil wiederherstellen und mit Doctor und Musterprojekt prüfen.
  - Nachweis durch GitHub-Lauf-IDs, `bash eng/release/pack.sh <Tag>` und Verbraucherprotokoll. Ein anderer Commit, fehlender Pflichtlauf oder nicht reproduzierbare Wiederherstellung lässt die Frage offen. Keine Veröffentlichung im Test.

## Weitere bestätigte Fehler

<a id="task-006"></a>

- [ ] **TASK-006 · Check auch im Katalogmodus ohne Build ausführen**
  - [CR-018](CODE_REVIEW.md#cr-018) · P2 · CLI · unabhängig · M.
  - Bei ContractProject.BindAsync die Zugriffsvorgabe von LoadAsync auch für Vertragsprojekte weiterreichen. Fehlende notwendige Inputs als Diagnose melden.
  - `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~CheckTests` um K1 ergänzen. Ein Projekt ohne bin bleibt ohne DLL, eine vorhandene Lieferung behält ihren Hash. Verify darf im vorgesehenen Modus weiterhin bauen.

<a id="task-007"></a>

- [ ] **TASK-007 · Leere Freigabedateien zurückweisen**
  - [P0-05](CODE_REVIEW.md#p0-05) · P2 · CLI · unabhängig · S.
  - In ApprovedContracts.Read Schema, Pflichtliste und Einträge vor der Iteration prüfen. Alte Schemata ausdrücklich gemäß dokumentierter Kompatibilität behandeln.
  - `dotnet test tests/Sizzle.Tests -c Release --filter FullyQualifiedName~ApprovalAndInputsTests` sowie ReleaseTests ausführen. A1 mit fehlendem Feld, null und leerem Array ergibt SIZ4019 und Exit 4. Reguläre genehmigte Liste positiv, echte Vertragsänderung SIZ4004.

<a id="task-008"></a>

- [ ] **TASK-008 · Sample-Abnahme gegen jede erwartete Methode prüfen**
  - [F13](CODE_REVIEW.md#f13) · P2 · Qualitätssicherung · unabhängig · M.
  - In allen drei Skripten die erwarteten Methoden gegen strukturierte Resultate sowie Eingaben und Quellort abgleichen. Zusätzliche technische Fehler, fehlende Einträge und Mehrfachzuordnungen ablehnen.
  - Alle drei Abnahmeskripte mit echten Läufen prüfen. Im separaten Test des Auswerters eine falsche Sollzeile und eine fehlende Sollmethode vorgeben. Sie müssen trotz identischer Anzahl von Logmeldungen fehlschlagen. Keine erzeugte Evidenz von Hand ändern.

<a id="task-009"></a>

- [ ] **TASK-009 · Zahlenoptionen und Hilfetext korrigieren**
  - [DX-02](CODE_REVIEW.md#dx-02) · P2 · CLI · mit TASK-003 abgleichen · S.
  - Timeout mit expliziter Syntax und zulässigem Bereich validieren. Die Kurzform von approve mit allen erforderlichen Optionen zeigen. CLI-Diagnose dokumentieren.
  - CliTests und `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~UnreadableArguments`. Text, Überlauf und ungültige Grenzen vor Prozessstart ablehnen, jeweils mit Exit 4 ohne Stacktrace. Korrektes Beispiel und Hilfe erfolgreich ausführen. Kein Ablauf einer Zeitgrenze.

<a id="task-010"></a>

- [ ] **TASK-010 · CLI im Windows-Profil auffindbar machen**
  - [DX-01](CODE_REVIEW.md#dx-01) · P2 · Packaging und Dokumentation · nach TASK-018 · M.
  - Einen stabilen SDK-Aufruf für PowerShell bereitstellen oder die tatsächlich ausführbare Form in README, Quickstart und Setup ausgeben. Lock-Pfad und Projektverzeichnis für externe Verbraucher klären.
  - Q1 in frischem Profil wiederholen. Nach Setup und Laden der Umgebung muss der dokumentierte Doctor-Aufruf ohne manuelle Suche gelingen. Danach Template, Approve, Accept und Check ausführen.

<a id="task-011"></a>

- [ ] **TASK-011 · Filing-Wrapper als Demonstration einordnen**
  - [CR-019](CODE_REVIEW.md#cr-019) · P2 · Architektur · unabhängig · M.
  - Fachlichen Adapter und Beispiel gemeinsam unter samples oder einer dokumentierten Fixture-Grenze führen. Solution, Tests und Umfang der Coverage bewusst nachziehen. Keine unbegründete Entfernung produktiver Dateien aus der Messung.
  - `dotnet build Sizzle.slnx -c Release`, `dotnet test tests/Filing/Sizzle.Filing.Tests -c Release` und Filing-Abnahme. Kein Produktionsprojekt benötigt ein Sample. Alle bisherigen Codec- und Kernel-Fälle bleiben erhalten.

<a id="task-012"></a>

- [ ] **TASK-012 · Statusseite mit dem Starter abgleichen**
  - [F15](CODE_REVIEW.md#f15) · P3 · Dokumentation · unabhängig · S.
  - In docs/status.md die ausgelieferte Version und den Schutzumfang der Starter-Freigabe beschreiben. Legacy-Kompatibilität separat erklären.
  - Die Schemaangabe in samples/Starter/sizzle.required.json und den vorhandenen Digest jedes Eintrags mit der Dokumentation vergleichen. `bash samples/Refuted/Acceptance/run.sh Starter` muss ohne Neuabnahme des Vertrags erfolgreich bleiben.

<a id="task-013"></a>

- [ ] **TASK-013 · Cleanup im Test deterministisch machen**
  - [CR-020](CODE_REVIEW.md#cr-020) · P3 · Testinfrastruktur · unabhängig · S.
  - In FakeTool.Dispose Prozess- und Dateihandles kontrolliert schließen, Sleep-Schleife entfernen, fehlgeschlagene Bereinigung sichtbar machen.
  - `dotnet test tests/Sizzle.Tests -c Release`. Reguläre Bereinigung entfernt den Testordner. Ein kontrollierter Fehler muss sichtbar bleiben. Keine Zeitmessungen, Warte- oder Hängefälle.

## Offene Prüfungen

<a id="task-016"></a>

- [ ] **TASK-016 · Getrennte Beweisdateien bei parallelen Builds prüfen**
  - [U3](CODE_REVIEW.md#u3) · Verifikation · Backend · unabhängig · M.
  - Zwei lokale synthetische Builds mit derselben Regel und getrennten Ausgaben gegen den vorgesehenen Workspace vergleichen. Dateizuordnung vor dem Proveraufruf und resultierende Belegidentität nachvollziehen.
  - `dotnet test tests/Sizzle.E2E.Tests -c Release --filter FullyQualifiedName~BuildTests` um deterministische Prüfung ohne Zeitannahmen ergänzen. Ein überschriebener fremder Input bestätigt die Einschränkung. Getrennte, korrekt zugeordnete Dateien oder ausdrücklich verweigerter Parallelzugriff widerlegen sie im getesteten Modus.

<a id="task-017"></a>

- [ ] **TASK-017 · Reporting-Abhängigkeit einordnen**
  - [U4](CODE_REVIEW.md#u4) · Verifikation · Architektur · unabhängig · S.
  - `dotnet list src/Sizzle.Reporting/Sizzle.Reporting.csproj reference` und die verwendeten Ergebnistypen mit den ADRs abgleichen. Prüfen, ob die Abhängigkeit als stabile Vertragsgrenze freigegeben ist.
  - Eine belegte Entscheidung ausschließlich für geteilte Ergebnistypen klärt die Ausnahme. Direkter Zugriff auf Freigabelogik oder eine nicht freigegebene Querabhängigkeit erfordert eine Architekturentscheidung. Keine neue Schicht ohne technischen Grund.
