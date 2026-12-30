# Übergabe für den nächsten Agenten – Objekt- und Listenvergleiche mit Selvage und Lean

## Umsetzung in [PR #68](https://github.com/simon-ai-labs/selvage/pull/68)

Die folgenden Punkte ersetzen den ursprünglichen Arbeitsplan weiter unten. Ausgangspunkt ist Main bei `912c992`.
Der Merge von `claude/admiring-albattani-cfvdi4` bei `14c95ff` enthält die Listen-, LINQ- und Zählbeweise.

| Issue | Einstieg für die Prüfung |
|---|---|
| #63 | [Speicherlayout im Vertrag](../spec/contract-ir-v1.md) und `AssemblyInspector.StorageMismatch` vor Beweis und Wiederverwendung |
| #64 | `Manifests.SamePositions` prüft die Positionen bis Count, unabhängig von der Kapazität |
| #65 | `Manifests.SameSequence` führt den tatsächlich gebundenen Vergleicher aus. Signatur, Assembly und Laufzeitdateien fließen in die Prüfung ein |
| #66 | `Manifests.RecentFirst` vergleicht zwei umgekehrt durchlaufene int-Arrays. [ADR-13](adr/ADR-13-finite-traversal.md) begrenzt die Aussage auf diesen endlichen Fall |
| #67 | `Manifests.SameContents` vergleicht Häufigkeiten. [ADR-14](adr/ADR-14-lists-comparers-any-order.md) beschreibt den Permutationsbeweis |

Die Beispiele stehen in [Manifests.cs](../samples/Reconciliation/Manifests.cs). Die [Annahmen A16 und A20](assumptions.md)
bleiben Teil der Prüfung. Allgemeine Iteratoren, Sortierung, konkurrierende Änderungen und beliebige eigene Vergleicher sind nicht abgedeckt.

## Ursprünglicher Auftrag und Ausgangspunkt

Ziel ist ein kurzer C#-Vertrag in einer mit `[Verify]` markierten Methode. Selvage soll die Aussage für die tatsächlich kompilierte Methode gegen deren DLL prüfen. Die Anwendung schreibt keinen eigenen Lean-Beweis.

**Beginne mit [#63](https://github.com/simon-ai-labs/selvage/issues/63) zur Feldvollständigkeit und danach mit [#64](https://github.com/simon-ai-labs/selvage/issues/64) für den direkten Listenvergleich.** Für LINQ folgen #65 und #66. #67 ist ein eigener Vergleichsbegriff und kann auf Arrays aufbauen.

Die Übergabe basiert auf [Main bei 359ce9c](https://github.com/simon-ai-labs/selvage/tree/359ce9ca2107955b3e685d038225e50820e76059). Prüfe vor dem Start den aktuellen Main und den Status der verlinkten Issues. Der frühere Patch auf Basis von `43dd60a` ist durch die Änderungen in Main überholt. Spiele ihn nicht noch einmal ein. Der separate Branch zu PR #19 blieb außen vor.

| Funktion | Stand bei der Übergabe | Einstieg |
|---|---|---|
| Feldweiser Vergleich, Nullfälle, `Spec.Old`, gemeinsame Referenzen | Über [PR #54](https://github.com/simon-ai-labs/selvage/pull/54) in Main | [Objektvergleich](structural-comparison.md) |
| Geordnete Arrays beliebiger Länge | Über [PR #58](https://github.com/simon-ai-labs/selvage/pull/58) in Main, mit allgemeinem Schleifenbeweis | [ADR-10](adr/ADR-10-arrays-and-loops.md) |
| `List<T>` mit Indexzugriff | Direkte Signatur außerhalb des Profils, SEL1009 | #64 |
| LINQ mit eigenem Vergleicher und verzögert ausgewerteten Quellen | Laufzeitprüfungen in der Anwendung | #65 und #66 |
| Ungeordneter Vergleich mit Duplikaten | Sortierung und Vergleich zur Laufzeit | #67 |

## Bestehendes Verhalten nachvollziehen

Öffne [Comparison.cs](../samples/Reconciliation/Comparison.cs). Die gleiche Nachbedingung funktioniert dort für eine einzelne Position und für ein Paar von Arrayparametern.

```csharp
[Verify]
public static bool SameLines(Line?[]? expected, Line?[]? actual)
{
    Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));
    if (expected is null) return actual is null;
    if (actual is null || expected.Length != actual.Length) return false;
    for (var i = 0; i < expected.Length; i++)
        if (!SameLine(expected[i], actual[i])) return false;
    return true;
}
```

- `SameLine` vergleicht SKU, Menge und Stückpreis. Zwei Nullreferenzen stimmen überein. Bei veränderlichen Eingaben bezieht sich eine Nachbedingung standardmäßig auf den Endzustand. Verwende für den ursprünglichen Inhalt `Spec.SameValues(Spec.Old(a), Spec.Old(b))`. Eine Aussage über die Unveränderlichkeit der Eingaben erfordert zusätzliche Bedingungen.
- `Snapshot` verlangt mit `!ReferenceEquals(copy, order) && Spec.SameValues(copy, Spec.Old(order))` eine eigene Wurzel mit dem ursprünglichen Inhalt. Geteilte Kindobjekte sind zulässig.
- `SameLines` prüft die Positionen in Reihenfolge. `SameAmounts` prüft ein Paar von `long[]`. Die Schleifenregel deckt eine vorwärts laufende Schleife mit Zähler ab null und Schrittweite eins ab. Mutationen, beliebige Schleifen und Arrays in Feldern liegen außerhalb dieses Profils.
- [Program.cs](../samples/Reconciliation/Program.cs) nutzt `EqualityComparer<Line?>.Create(Comparison.SameLine)` und `SequenceEqual`. Die dortige Testmatrix ruft die beiden Arraymethoden nicht direkt auf. Eine Konvertierung mit `ToArray()` erlaubt den Einsatz der geprüften Arraymethode. Die Vollständigkeit der Konvertierung bleibt dabei eine eigene Verpflichtung.

## Technische Grundlage

1. **Compiler und Build.** [Selvage.Build.targets](../pack/Selvage.Build/build/Selvage.Build.targets) liefert die Compiler-Eingaben einschließlich generierter Quellen und Präprozessorsymbole. Behalte das bei, insbesondere für `REFUTED`. Die [SDK-Targets](https://github.com/dotnet/sdk/blob/v11.0.101/src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.Sdk.CSharp.targets) und [Roslyns Record-Gleichheit](https://github.com/dotnet/roslyn/blob/release/11.0.1xx/src/Compilers/CSharp/Portable/Symbols/Synthesized/Records/SynthesizedRecordEquals.cs) erklären, weshalb Operatoren und benutzerdefinierte Gleichheit nicht pauschal durch Feldvergleiche ersetzt werden dürfen.
2. **Vertrag und Zwischenrepräsentation.** [Spec.cs](../src/Selvage.Contracts/Spec.cs) definiert den Marker. [ContractBinder.cs](../src/Selvage.Frontend/Binding/ContractBinder.cs) prüft das Typprofil. [StructuralComparison.cs](../src/Selvage.Frontend/Binding/StructuralComparison.cs) expandiert versiegelte, endliche Typen mit höchstens 128 Feldvorkommen. Private Felder und Speicher automatischer Properties zählen mit. Es gibt keine implizite Ausführung von Gettern. Arrayelemente verwenden `IrObservation.Items`. Bei Erweiterungen Auswertung, Typprüfung, Serialisierung und Hashbildung gemeinsam prüfen.
3. **DLL und Lean.** [ProgramExtractor.cs](../src/Selvage.Backend.Lean/ProgramExtractor.cs) löst Metadatentoken auf. [Rule.lean](../proofs/Selvage/Program/Rule.lean) definiert die Aussage, [Loop.lean](../proofs/Selvage/Program/Loop.lean) beweist die Schleifenregel. Der Generator darf eine Schleifenform vorschlagen. Lean muss sie an den extrahierten Instruktionen prüfen. Bei unzureichender Modellierung bleibt die Regel offen.
4. **Optimierung beibehalten.** [Symbolic.lean](../proofs/Selvage/Program/Symbolic.lean) vermeidet über `priorReads` wiederholte Aliasbedingungen für denselben symbolischen Ort und dasselbe Feld im Eingangsheap. Schreibzugriffe müssen weiterhin über `readOld` berücksichtigt werden. [Sound.lean](../proofs/Selvage/Program/Sound.lean) und [ConformanceExamples.lean](../proofs/Selvage/Program/ConformanceExamples.lean) sichern den Schritt ab. Keine pauschale Erhöhung des Lean-Budgets.
5. **Bibliotheksgrenzen.** Lies [List.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Collections/Generic/List.cs), [SequenceEqual.cs](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Linq/src/System/Linq/SequenceEqual.cs) und die [Forschungsnotizen](research/roslyn-runtime.de.md). Die erste Review verglich SDK 11.0.101 und Runtime 11.0.1 mit der Projektbasis. Für neue Beweisaussagen die tatsächlich verwendeten Versionen und das [Toolchain-Lockfile](../eng/toolchain.lock.json) prüfen.

## Umsetzungsplan und Abnahmekriterien

### 1. [#63 – Vollständigkeit der Feldmenge](https://github.com/simon-ai-labs/selvage/issues/63)

[Annahme A16](assumptions.md) beschreibt ein Restrisiko. Ein vom Binder ausgelassenes Feld fehlt bereits in der Aussage, die Lean erhält. Ein konkreter Fehlbeweis wurde hier nicht nachgewiesen.

- Bewahre je strukturellem Vergleich die Typen und die erwartete Feldmenge auf, auch bei leeren Typen, Unterobjekten und Arrayelementen. Ein expliziter Vergleich nur der SKU muss möglich bleiben.
- Ermittle unabhängig im DLL-Metadatenleser alle Instanzfelder und vergleiche deklarierenden Typ, Namen und Feldtyp. Verhindere bei Abweichungen die Freigabe mit einer Diagnose am Vertrag. Berücksichtige die Information bei der Wiederverwendung von Belegen.
- Teste ein zusätzliches privates Feld, ein fehlendes Backing Field, einen falschen Typ und einen veralteten Beleg. Kontrollfälle sind statische Felder, leere Typen, wiederholte Kindtypen und eine absichtliche Projektion. [#43](https://github.com/simon-ai-labs/selvage/issues/43) behandelt die Zuordnung von Quelle und DLL über die PDB. Das beantwortet die Frage nach der Feldmenge nur teilweise.

### 2. [#64 – Geordnete Listen über Count und Indexer](https://github.com/simon-ai-labs/selvage/issues/64)

- Lege zuerst einen Entwurf für zwei Parameter vom Typ `List<Line?>?` vor. Starte mit einer expliziten Indexschleife wie in `SameLines`. Definiere die gültige Listenrepräsentation und den Umgang mit Änderungen über Aliase oder konkurrierende Zugriffe.
- Die logische Sequenz umfasst genau die ersten `Count` Elemente. Kapazität und freie Plätze sind für Gleichheit irrelevant. Löse den instanziierten Typ, `get_Count` und `get_Item` gegen die richtige Runtime auf und begründe die Semantik der Aufrufe im Modell.
- Nutze die Präfixinvariante aus ADR-10. Vor Schritt `i` stimmen alle Positionen kleiner als `i` überein. Zeige gültige Indizes, die Abnahme von `Count - i`, frühe Rückgaben und das Ergebnis beim Schleifenende.
- Vergleiche Modell und .NET mit unabhängigen Erwartungen für null, leere Listen, unterschiedliche Kapazitäten, Referenzgleichheit, Duplikate und späte Unterschiede. Prüfe dabei auch die vorhandenen Arraymethoden direkt. Widerlege ausgelassene letzte Einträge, asymmetrische Längenprüfungen und Selbstvergleich. Die bisherige Array-Gegenbeispielsuche reicht bis drei Einträge. Ein fehlender Treffer ist kein Beweis.

### 3. [#65 – Tatsächlichen LINQ-Vergleicher binden](https://github.com/simon-ai-labs/selvage/issues/65)

Starte mit zwei Arrays und einem statisch erkennbaren lokalen Vergleicher. Verfolge Überladung, generische Argumente, Delegate-Ziel und gegebenenfalls das zwischengespeicherte Feld aus der DLL. Begründe alle erreichbaren Laufzeitpfade, darunter den Span-Pfad. Prüfe insbesondere den Unterschied zwischen einer Nullquelle und einem Nullelement. Geänderte Ziele müssen alte Belege ungültig machen. Teste einen reinen SKU-Vergleicher, abweichendes `Equals`, den versehentlichen Vergleich einer Quelle mit sich selbst und einen ausgelassenen Eintrag. Unbekannte Aufrufziele bleiben offen.

### 4. [#66 – Endliche Iteratoren und Freigabe](https://github.com/simon-ai-labs/selvage/issues/66)

Beginne mit einer konkreten endlichen Quelle. Modelliere Beschaffung, `MoveNext`, `Current`, Erschöpfung beider Seiten, Abbruch, Ausnahmen und `Dispose` einschließlich `finally`. Vergleiche Aufrufspuren mit .NET für ungleiche Längen, frühes Ende und Fehler beim Erzeugen oder Weiterbewegen. Verlange einen Terminierungsnachweis. Ein beliebiges `IEnumerable<T>` kann unendlich sein oder bei jeder Auswertung andere Ergebnisse liefern. Beachte die Schnittstelle zu [#47](https://github.com/simon-ai-labs/selvage/issues/47).

### 5. [#67 – Ungeordnete Gleichheit mit Häufigkeiten](https://github.com/simon-ai-labs/selvage/issues/67)

Definiere eine eigene Permutationsrelation. `Spec.SameValues` behält seine positionsbezogene Bedeutung. Ein Prüfer für extern sortierte Daten muss sowohl die Sortierung als auch die Erhaltung aller Eingaben zeigen. Ein ungültiger Sortiernachweis erlaubt keine Aussage über Ungleichheit der Eingaben. Prüfe beide Richtungen des booleschen Ergebnisses mit `[A,A,B]` gegen `[A,B,B]`, echten Umordnungen, wiederholtem null, null gegenüber einem Nullwerte-Record sowie veränderten Preisen.

## Bestehende Arbeiten und Grenzen

Die Review berücksichtigte 14 offene und 16 geschlossene Issues vor Anlage der fünf Aufgaben. [#25](https://github.com/simon-ai-labs/selvage/issues/25) behandelt die ursprünglichen Objektfunktionen, [#44](https://github.com/simon-ai-labs/selvage/issues/44) allgemeine Schleifen mit benutzerdefinierten Invarianten und [#53](https://github.com/simon-ai-labs/selvage/issues/53) zusätzliche IL-Testquellen. Für diese Themen gibt es bereits Tickets. Vor Änderungen an Belegprüfung, Gegenbeispielsuche oder Imports den Stand von [PR #60](https://github.com/simon-ai-labs/selvage/pull/60), [PR #61](https://github.com/simon-ai-labs/selvage/pull/61) und [PR #62](https://github.com/simon-ai-labs/selvage/pull/62) erneut prüfen.

## Tests und Übergabe an die nächste Review

Die frühere lokale Entwicklung auf Basis von `43dd60a` lief mit SDK 11.0.100 und Lean 4.37.1 auf Linux x64. Mit identischer DLL und bytegleichen generierten Beweisen wechselten `SameLine` und `Snapshot` nach der Änderung der Aliasbedingungen von SEL3002 zu SEL0000. Damals bestanden 1.035 Komponententests, 171 End-to-End-Tests und 7.212 Laufzeitprüfungen. Diese Zahlen gehören zum damaligen Stand vor ADR-10. Die für spätere Revisionen dokumentierten Läufe stehen in [status.md](status.md). Diese Übergabe ändert nur Dokumentation und enthält keinen erneuten Lean-Lauf auf `359ce9c`.

Lies [AGENTS.md](../AGENTS.md) und die [CI-Schritte](../.github/workflows/verify.yml). Führe für die Implementierung aus dem Repository-Stamm mit den festgelegten Werkzeugen die folgenden Prüfungen aus.

```bash
set -e
dotnet build Selvage.slnx -c Release
(cd proofs && lake build Selvage Selvage.Cil.Conformance)
dotnet test tests/Payments/Payments.Tests -c Release
bash eng/coverage/run.sh
bash samples/Invoice/Acceptance/run.sh
bash samples/Filing/Acceptance/run.sh
dotnet pack pack/Selvage.Sdk -c Release -o artifacts/packages
(export NUGET_PACKAGES="$(mktemp -d)" && bash samples/Refuted/Acceptance/run.sh)
```

Für den gezielten Lauf nach dem Packen verwende `bash samples/Refuted/Acceptance/run.sh Reconciliation Refuted` ebenfalls mit frischem Paketverzeichnis. Kontrolliere die Herkunft des lokalen SDK-Pakets. Prüfe unter `artifacts/acceptance/Reconciliation/net11-release/` Bericht, DLL-Hash, Vertrags- und Bibliothekshash sowie die zulässigen Axiome.

- Ergänze [Binder- und Analysertests](../tests/Selvage.Frontend.Tests/StructuralComparisonTests.cs), [Extraktortests](../tests/Selvage.Tests/ProgramExtractorTests.cs) und [Modellvergleiche](../tests/Selvage.E2E.Tests/ProgramModelTests.cs). Prüfe Fehlercode und genaue C#-Position.
- Pro neuer Beispielmethode gehört eine defekte Variante unter `REFUTED` in dieselbe Quelle. Vergleiche das tatsächliche Gegenbeispiel mit [expected.tsv](../samples/Refuted/Acceptance/expected.tsv). Geänderte DLLs, Belege und entfernte Pflichtregeln müssen die Freigabe verhindern.
- Release ohne Warnungen, keine ausgelassenen Tests, jeweils mindestens 90 % Zeilen- und Zweigabdeckung. Generierte Beweise und Belege nie von Hand ändern. Änderungen an vertrauenswürdigen Definitionen, Bibliothek oder Toolchain ausdrücklich ausweisen und vollständig abnehmen.
- Aktualisiere bei geänderten Garantien, Grenzen oder Diagnosen die Dokumentation samt Datenblattquelle und neu gebauter PDF gemäß AGENTS.md. Protokolliere tatsächliche Ergebnisse und offen gebliebene Fälle getrennt.
