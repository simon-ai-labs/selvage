# Roslyn und die .NET-Runtime: 20 weitere Ansätze für Selvage und Lean

Untersucht am 23.12.2026 an `dotnet/runtime` `v11.0.0` (`deae2e32`), `dotnet/roslyn` `release/11.0.1xx` (`b7037d7c`) und den
ausgelieferten DLLs von .NET 11.0.0. Das ist eine Untersuchung, kein Beschluss: Nichts davon ist im Produkt. Was
[ADR-05](../adr/ADR-05-objects-enums-lambdas.md) und die Issues 39 bis 53 schon enthalten, steht hier nicht noch einmal.

Ausgangspunkt ist die Quellenanalyse in [Strukturvergleich](../structural-comparison.md). Sie las in Roslyn und der Runtime, wie
Records und Listen verglichen werden. Daraus entstand `Spec.SameValues`, und sie endet mit dem offenen Beweis über Listen. Punkte 1 bis 5
setzen genau dort an, die Punkte 8 und 10 bei den Feldern und Records, die sie noch ausschließt.

| Forderung am Ende jener Analyse | Prototyp aus Punkt 1 |
|---|---|
| Invariante: alle Paare vor `i` stimmen überein; Restlänge nimmt ab | bewiesen |
| Gleiche Länge, frühes Ende und Erfolg am Schluss | bewiesen |
| Grenzen, dasselbe Array zweimal | bewiesen |
| Leere Einträge und `null` statt eines Arrays | bewiesen (`same_lines`) |
| Aufruf der bewiesenen Elementmethode in der Schleife | bewiesen (`same_lines`) |
| `List<T>`, Bindung des Vergleichers, Reihenfolge egal | offen |

Jeder Punkt nennt seinen Stand:

- **bewiesen**: in Lean 4.37.1 mit den drei erlaubten Axiomen oder weniger; [`run.sh`](roslyn-runtime/run.sh) prüft es nach.
- **gemessen**: an den ausgelieferten DLLs gezählt oder am erzeugten IL abgelesen.
- **gelesen**: im Quelltext belegt, nicht erprobt.
- **Vorschlag**: Folgerung ohne Erprobung.

## Das Wichtigste

1. **Der Listenbeweis geht.** Eine Methode, die zwei Arrays Position für Position vergleicht, ist für jede Länge bewiesen, an den
   Bytes, die der Compiler erzeugt hat (Punkt 1). Die Regeln, nach denen ein Programm läuft, bleiben; dazu kommen vier Befehle für Arrays.
2. **.NET sagt selbst, welche seiner Methoden sich nie ändern dürfen** (Punkt 6). Das ist eine belegbare Grenze dafür, welche
   Aufrufe nach .NET Selvage verfolgen darf.
3. **Annahme A14 lässt sich zum Teil beweisen** (Punkt 16). Liest eine Methode jeden Speicherplatz höchstens einmal, kann kein
   anderer Thread ihr Ergebnis verfälschen.

| Nr. | Ansatz | Wirkung | Stand | Aufwand |
|---|---|---|---|---|
| 1 | Schleifenregel mit abgeleiteter Invariante | Listen | bewiesen (zwei Methoden) | groß |
| 2 | Obergrenze der Array-Länge als Tatsache | Listen | bewiesen | klein |
| 3 | Erst Arrays, dann Spans, `List<T>` zuletzt | Listen | gemessen | Planung |
| 4 | Binäre Suche als Vorzeigebeispiel | Listen | bewiesen (Formel) | klein nach 1 |
| 5 | Sortierung prüfen statt beweisen | Listen | bewiesen (Satz) | klein nach 1 |
| 6 | `[NonVersionable]` als Grenze zu .NET | Abdeckung | gemessen | mittel |
| 7 | Wächter wie `ThrowIfNull` | Abdeckung | gemessen | klein |
| 8 | Zeichenketten als unveränderliche Werte | Abdeckung | gemessen | mittel |
| 9 | `int?` und andere `Nullable<T>` | Abdeckung | gemessen | mittel |
| 10 | Gleichheit von Records beweisen | Abdeckung | gemessen | mittel nach 8 |
| 11 | Werte aus `static readonly` | Abdeckung | gelesen | mittel |
| 12 | `decimal` | Abdeckung | gelesen | groß |
| 13 | `async` ohne Zustandsautomat | Abdeckung | gemessen | mittel |
| 14 | Geschlossene Klassenhierarchien aus C# 15 | Abdeckung | gemessen | mittel |
| 15 | Generische Methoden je Instanz | Abdeckung | gelesen | mittel |
| 16 | Ergebnis bleibt richtig trotz anderer Threads | Vertrauen | bewiesen (Satz) | mittel |
| 17 | Fingerabdruck aller Compiler-Eingaben | Vertrauen | gelesen | klein |
| 18 | Frühere JIT-Fehler als Testfälle | Vertrauen | gezählt | klein |
| 19 | Regeln, die für jedes Objekt einer Klasse gelten | Vertrauen | gelesen | groß |
| 20 | Gegenbeispiele als C#-Muster | Bedienung | gelesen | klein |

## A. Listen

### 1. Schleifenregel mit abgeleiteter Invariante

**Bewiesen** ([ListProof.lean](roslyn-runtime/ListProof.lean)). Ausgangspunkt ist diese Methode, von Roslyn 11.0.100 im Release übersetzt:

```csharp
static bool Same(Item[] a, Item[] b)
{
    if (a.Length != b.Length) return false;
    for (int i = 0; i < a.Length; i++)
        if (a[i].Id != b[i].Id || a[i].Amount != b[i].Amount) return false;
    return true;
}
```

Satz `same_items`: Für zwei Arrays jeder Länge ohne leere Einträge endet die Methode, wirft nichts, ändert nichts und liefert
genau dann `true`, wenn die Längen gleich sind und an jeder Position beide Felder übereinstimmen. `a` und `b` dürfen dasselbe
Array sein, und Einträge dürfen sich wiederholen.

- `loop_rule` gilt für jede Schleife im Modell und wird nur einmal bewiesen.
- Die Schrittfunktion konnte Rücksprünge schon. Neu im [Modell](roslyn-runtime/arrays.patch) sind Arrays und `ldlen`,
  `ldelem.i4`, `ldelem.i8`, `ldelem.ref`. Das vergrößert die Vertrauensbasis.
- Hier ist die Invariante von Hand geschrieben: „Alle Positionen vor `i` stimmen überein.“ Für diese Form kann Selvage sie selbst
  bilden. Der JIT leitet Schleifenzähler und Grenzen genauso ab: [scev.cpp][scev] bestimmt Startwert und Schritt,
  [rangecheck.h][rangecheck] die Grenze. Selvage darf dabei raten, denn Lean prüft das Ergebnis.

[Issue 44](https://github.com/simon-ai-labs/selvage/issues/44) schlägt eine Invariante im C# vor. Für diese Form braucht der
Nutzer keine; `Spec.Invariant` bleibt der Weg für alle anderen Schleifen.

**Auch mit `null` und mit Aufruf bewiesen** ([ListOfLines.lean](roslyn-runtime/ListOfLines.lean)). Die Methode ruft für jede Position
`SameLine` auf; Arrays und Einträge dürfen `null` sein:

```csharp
public static bool SameLines(Line?[]? a, Line?[]? b)
{
    if (a is null) return b is null;
    if (b is null || a.Length != b.Length) return false;
    for (int i = 0; i < a.Length; i++)
        if (!SameLine(a[i], b[i])) return false;
    return true;
}
```

Satz `same_lines`: Für jeden Speicher, der zu den Typen passt, und für alle Argumente endet die Methode, wirft nichts, ändert nichts und
liefert genau dann `true`, wenn beide Arrays `null` sind oder gleich lang sind und an jeder Position übereinstimmen. Es gibt keine
Vorbedingung. `SameLine` ist nur einmal bewiesen; die Schleife benutzt diesen Satz und sieht nicht noch einmal in die Methode. Dafür
reicht die heutige Nachbedingung einer Regel nicht: Die Schleife braucht zusätzlich, dass `SameLine` nichts verändert. Selvage muss diese
Tatsache beim Aufruf also mitliefern. Der Beweis ist von Hand geführt.

### 2. Obergrenze der Array-Länge als Tatsache

**Fund.** Kein Array hat mehr als `0x7FFFFFC7` Einträge ([Array.cs][maxlength]). Der JIT stützt sich darauf: Bis zur Schrittweite 57
lässt er die Überlaufprüfung weg ([loopcloning.cpp][stride]).

**Bewiesen** (`step_fits`). Liegt `i` unter der Länge, läuft `i + k` bis `k = 56` nicht über. Der Listenbeweis braucht
damit keine Vorbedingung über die Länge. Bei Spans gilt das nicht: Sie dürfen `int.MaxValue` Einträge haben.

### 3. Erst Arrays, dann Spans, `List<T>` zuletzt

**Gemessen** an 101 DLLs der Runtime: Von 9.557 Methoden mit Rücksprung haben 1.315 nur Schleifen, die gegen die Länge eines Arrays
zählen. In ASP.NET Core sind es 455 von 2.835, in den sechs DLLs des Compilers 120 von 5.868.

| Quelle | Erzeugtes IL bei `foreach` | Folge |
|---|---|---|
| Array | `ldlen`, `ldelem`; das Array wird vorher in eine eigene Variable kopiert | mit Punkt 1 machbar |
| `ReadOnlySpan<T>` | `get_Length` und `get_Item`, beide `[NonVersionable]` | nach Punkt 6 |
| `List<T>` | Enumerator als Struct, `try`/`finally`, Versionszähler | braucht Structs und Handler |

Roslyn beschreibt die Array-Form im Quelltext ([LocalRewriter_ForEachStatement.cs][foreach]).

### 4. Binäre Suche als Vorzeigebeispiel

**Bewiesen** ([Ideas.lean](roslyn-runtime/Ideas.lean)). `lo + ((hi - lo) >> 1)` trifft für alle Indizes die Mitte. `(lo + hi) / 2` tut es
nicht: Mit `lo = hi = 1073741824` wird die Summe negativ, obwohl beide Werte gültige Indizes sind.

**Fund.** Die Form mit der Summe steht noch in der Runtime, etwa in [ResourceReader.cs][resource], [ConcurrentSet.cs][concurrent] und
[RegexCharClass.cs][regex]. Praktisch schadet das dort kaum, denn der Fehler braucht mehr als 2^30 Einträge. Als Beispiel ist es
ideal: ein bekannter Fehler, den Tests fast nie finden und Selvage mit konkreter Eingabe zeigt.

### 5. Sortierung prüfen statt beweisen

**Bewiesen** (`sorted_of_neighbours`). Stimmt die Reihenfolge aller Nachbarn, ist die ganze Liste sortiert, gleich wer sie sortiert hat.

**Maßnahme.** `Array.Sort` bleibt unbewiesen. Danach läuft eine bewiesene Prüfschleife, die bei falscher Ordnung wirft. Die
Aussage lautet dann: Kommt ein Ergebnis zurück, ist es sortiert. Dass keine Einträge fehlen, muss eine zweite Prüfung zeigen.
Dasselbe Vorgehen passt zu jeder fremden Bibliothek, deren Ergebnis leichter zu prüfen als zu berechnen ist.

## B. Die Grenze zu .NET

### 6. `[NonVersionable]` als Grenze

**Fund.** Heute endet jeder Aufruf nach .NET mit `SEL1101`, weil sich der Rumpf mit jedem Update ändern kann. Für einen Teil
schließt .NET das aus: Bei `[NonVersionable]` darf sich die Umsetzung nicht unverträglich ändern, weil fremder Maschinencode sie
fest einbaut ([NonVersionableAttribute.cs][nonversionable]).

**Gemessen.** Die CoreLib markiert 173 Methodennamen so. In den DLLs der Runtime gehen 20.048 von 190.335 Aufrufen über
DLL-Grenzen dorthin (10,5 %), in ASP.NET Core 7,2 %, in Roslyn 3,1 %. Häufig sind Länge und Zugriff bei Spans, `HasValue`,
`GetValueOrDefault`, `Math.Min` und `Math.Max`. Gezählt ist nach Namen; Überladungen sind nicht getrennt.

**Maßnahme.** Eine feste Liste solcher Methoden ins Modell aufnehmen, jede mit Vergleichsläufen gegen die echte Runtime. Das
Attribut begründet die Auswahl, es ersetzt keine Prüfung.

### 7. Wächter wie `ThrowIfNull`

**Gemessen.** `ArgumentNullException.ThrowIfNull` ist mit 4.626 Aufrufen in der Runtime und 4.022 in ASP.NET Core jeweils die dritthäufigste
aufgerufene Methode über DLL-Grenzen. Eine einzige solche Zeile macht eine Methode heute unbeweisbar.

**Maßnahme.** Das Modell bekommt eine Wirkung „wirft genau dann, wenn das Argument `null` ist, sonst nichts“. Sie ist nicht
`[NonVersionable]`, muss also als eigene Annahme genannt werden. Mit
[Issue 47](https://github.com/simon-ai-labs/selvage/issues/47) wird daraus eine Regel über Ausnahmen.

### 8. Zeichenketten als unveränderliche Werte

**Gemessen.** `string ==` wird in den DLLs der Runtime 2.772-mal über DLL-Grenzen aufgerufen, `string.Length` 2.610-mal. `Spec.SameValues` lehnt
Klassen mit einem `string`-Feld heute ab. Das trifft fast jede Klasse aus Geschäftscode.

**Maßnahme.** Im Modell ist eine Zeichenkette eine Folge von 16-Bit-Zahlen, die sich nie ändert. Für den Anfang genügen drei
Beobachtungen: `null`, gleicher Inhalt, Länge. `==` vergleicht ohne Kultur ([String.Comparison.cs][stringeq]), ist also sauber
beschreibbar. Alles mit Kultur bleibt draußen.

### 9. `int?` und andere `Nullable<T>`

**Gemessen.** `x ?? 7` wird zu einem einzigen Aufruf von `GetValueOrDefault(7)`. Sechs Mitglieder von `Nullable<T>` und der Feldaufbau sind
`[NonVersionable]` ([Nullable.cs][nullable]); `Value` gehört nicht dazu, weil es werfen kann.

**Maßnahme.** `Nullable<T>` als Paar aus `bool` und Wert, ohne allgemeine Structs. Nötig ist nur `ldarga`/`ldloca` direkt vor so einem Aufruf.

### 10. Gleichheit von Records beweisen

**Gemessen** am IL. Das erzeugte `Equals` vergleicht `EqualityContract` und danach jedes Feld über
`EqualityComparer<T>.Default` ([SynthesizedRecordEquals.cs][recordeq]).

**Maßnahme.** Für `int`, `long`, `bool` und `string` ist der Standardvergleich festgelegt und lässt sich als Wirkung ins Modell aufnehmen.
Dann ist für einen versiegelten Record beweisbar: `a.Equals(b) == Spec.SameValues(a, b)`. Interessant ist der Gegenfall: Bei einem Feld vom
Typ Array ist diese Regel falsch, weil `Equals` nur die Referenz vergleicht. Das ist ein häufiger Fehler.

### 11. Werte aus `static readonly`

**Fund.** Eine Grenze wie `static readonly long Limit = 100_000L * 7;` steht im IL als `ldsfld`, und die Methode ist unbeweisbar. Der
NativeAOT-Compiler löst dasselbe Problem: [TypePreinit.cs][preinit] führt den statischen Konstruktor beim Übersetzen aus und bricht
bei allem ab, was nicht eindeutig ist.

**Maßnahme.** Selvage lässt den statischen Konstruktor im eigenen Lean-Modell laufen und verwendet den Wert nur, wenn er bis zum Ende
durchläuft. Die Abbruchgründe in `TypePreinit` sind eine fertige Prüfliste. Dass niemand das Feld per Reflection ändert, bleibt eine Annahme.

### 12. `decimal`

**Gelesen.** Für Geldbeträge nimmt C#-Code meist `decimal`. Der Typ ist in C# geschrieben: ein Vorzeichen, eine Zehnerpotenz von 0 bis 28 und eine
96-Bit-Zahl ([Decimal.cs][decimal]). Mathematisch ist das ein Bruch, den Lean exakt darstellt.

**Maßnahme.** Zuerst nur Vergleich, `+` und `-` mit gleicher Nachkommastellenzahl und ohne Rundung; alles andere bleibt offen. Die
Vergleichswerte liefern Läufe gegen die echte Runtime. Das ist der größte Einzelschritt dieser Liste und für Rechnungen und Meldungen wohl der wertvollste.

## C. Neue Formen in .NET 11 und C# 15

### 13. `async` ohne Zustandsautomat

**Gemessen.** Mit `runtime-async=on` übersetzt Roslyn 11 `async Task<int> Plain(int x) { return checked(x + 1); }` zu
`ldarg.0; ldc.i4.1; add.ovf; ret`. Das ist derselbe Rumpf wie ohne `async`; nur das Flag `0x2000` unterscheidet ihn. Aus `await t` wird ein
einzelner Aufruf `AsyncHelpers.Await`. Voreingestellt ist das für Anwendungen nicht, die Runtime selbst wird so gebaut.

**Maßnahme.** Der Umbau in einen Zustandsautomaten war bisher der Grund, `async` auszuschließen. Methoden ohne `await` sind damit gut
erreichbar: Die Regel spricht über das Ergebnis des `Task`. Ein `await` trennt zwei Abschnitte, zwischen denen sich der Speicher
beliebig ändern darf. Heute lehnt Selvage das Flag zu Recht ab ([Issue 40](https://github.com/simon-ai-labs/selvage/issues/40)).

### 14. Geschlossene Klassenhierarchien aus C# 15

**Gemessen.** Bei `closed class Shape` schreibt Roslyn die vollständige Liste der direkten Unterklassen als `IsClosedTypeAttribute.DerivedTypes` in die DLL.
Ein `switch` über alle Fälle endet trotzdem mit einem Aufruf, der `SwitchExpressionException` wirft.

**Maßnahme.** `isinst` ins Modell aufnehmen und die Liste als Vorbedingung verwenden. Beweisbar wird dann: Jeder Fall ist
behandelt, die Ausnahme tritt nie auf. `null` bleibt ein eigener Fall. Im Typlader der Runtime habe ich keine Prüfung des Attributs gefunden;
dass keine fremde DLL eine weitere Unterklasse anlegt, ist deshalb eine Annahme.

### 15. Generische Methoden je Instanz

**Gelesen.** Für Werttypen erzeugt die Runtime je Instanz eigenen Code, für Referenztypen gemeinsamen ([shared-generics.md][generics]). Das IL gibt es nur einmal.

**Maßnahme.** Selvage setzt die konkreten Typen ein, die im Aufruf stehen (`Max<int>`), und beweist diesen Rumpf. Der Beweis gilt für genau
diese Instanz. Eine Regel für alle `T` ist ein späterer, eigener Schritt.

## D. Vertrauen

### 16. Ergebnis bleibt richtig trotz anderer Threads

**Fund.** Das Speichermodell der Runtime sagt zu, dass der JIT keine Lesevorgänge hinzufügt, und weicht darin ausdrücklich von ECMA-335 ab
([Memory-model.md][memory]).

**Bewiesen** (`Reader.race`, ganz ohne Axiome). Liest ein Programm auf keinem Weg einen Speicherplatz zweimal, dann entspricht sein Ergebnis immer dem
Ergebnis auf *einem* festen Speicherstand, was auch immer andere Threads dazwischen schreiben. Eine Regel, die für alle Speicherstände
bewiesen ist, gilt dann auch unter solchen Eingriffen. `twice_fails` zeigt, dass die Bedingung nötig ist: `x - x` kann 1 ergeben.

**Gemessen.** Von 36.606 Methoden der Runtime ohne Schleife, die Felder lesen, kommt bei 27.497 (75 %) jedes Feld nur einmal vor; in ASP.NET Core
sind es 83 %, in Roslyn 82 %. Das zählt Stellen im Code, nicht Speicherplätze.

**Maßnahme.** Annahme A14 bekommt je Regel das Urteil „nötig“ oder „nicht nötig“, und ein doppelter Lesevorgang wird an der Codezeile
gemeldet. Grenzen: Der Satz gilt für ein einfaches Lesemodell, noch nicht für das CIL-Modell. Er deckt Methoden ohne Schreibzugriffe und Regeln über
das Ergebnis. Hat die Regel eine Vorbedingung über Felder, muss sie für den gesehenen Stand gelten. `long` ist auf 32-Bit-Systemen nicht unteilbar.

### 17. Fingerabdruck aller Compiler-Eingaben

**Gelesen.** Roslyn kann alles, was das Ergebnis bestimmt, als einen Schlüssel ausgeben: Quellen, Verweise, Optionen, Generatoren und
Compilerversion ([DeterministicKey.cs][key]).

**Maßnahme.** Der Nachweis hält den Hash dieses Schlüssels neben dem Hash der DLL fest. Das beantwortet die Frage „Warum hat sich die DLL geändert, obwohl
der Code gleich ist?“. Vorher sind die Ausgaben auf lokale Pfade zu prüfen; nur der Hash gehört in den Nachweis.

### 18. Frühere JIT-Fehler als Testfälle

**Gezählt.** Im Testbaum der Runtime tragen 167 Dateien den Vermerk von Fuzzlyn, einem Werkzeug, das zufällige C#-Programme erzeugt. Viele nennen im Kopf, was
Debug und Release ausgegeben haben: Beide Fassungen rechneten verschieden.

**Maßnahme.** Die Fälle, die ins Modell passen, laufen in Lean und auf der gepinnten Runtime. So wird Annahme A3 an genau den Stellen geprüft, an denen
der JIT schon einmal falsch lag, statt an zufälligen Werten.

### 19. Regeln, die für jedes Objekt einer Klasse gelten

**Fund.** Heute muss jede Methode selbst verlangen, dass etwa `Balance >= 0` gilt. Für zwischengespeicherte Lambdas macht Selvage es schon
besser: Es prüft *alle* Schreibzugriffe der DLL und darf sich danach auf den Inhalt verlassen.

**Maßnahme.** Dasselbe für private Felder: Eine Regel an der Klasse wird für jeden Konstruktor und jede schreibende Methode bewiesen und steht danach überall als
Tatsache bereit. Fremder Code erreicht private Felder nur über Reflection oder [`UnsafeAccessor`][accessor]; das wird eine Annahme. Vorsicht bei `with`
und `init`: Beide schreiben nach dem Konstruktor.

## E. Bedienung

### 20. Gegenbeispiele als C#-Muster

**Gelesen.** Fehlt in einem `switch` ein Fall, nennt Roslyn ein Beispiel als C#-Muster und sucht dafür den kürzesten Weg durch den Entscheidungsgraphen
([PatternExplainer.cs][explainer]).

**Maßnahme.** Selvage schreibt Gegenbeispiele mit Objekten ebenso, etwa `order is { First: null, Second: { Units: 0 } }`, und nennt nur Felder, von denen
das Ergebnis abhängt. Das lässt sich direkt in einen Test kopieren. Ist der Parameter nicht als `?` deklariert und scheitert die Regel nur an `null`,
schlägt Selvage dazu `Spec.Requires(order is not null)` vor.

## F. Neue Dinge

- **N1. `selvage survey`.** Der Befehl liest eine fertige DLL und meldet, welche Methoden heute beweisbar wären und welcher eine fehlende
  Baustein die meisten weiteren freischaltet. Die Zahlen oben stammen aus einem solchen Zähler. Er hilft Nutzern beim Einstieg und uns bei der Reihenfolge.
- **N2. Urteil „threadfest“ im Bericht.** Aus Punkt 16: ein Merkmal je Regel, das Tests grundsätzlich nicht liefern können.
- **N3. `Spec.SameValues` für Arrays.** Der Nutzer schreibt dieselbe Zeile wie bei Objekten; die Aussage gilt für jede Länge. Das ist die Oberfläche für Punkt 1.
- **N4. Bewiesene Prüfer.** Aus Punkt 5: kleine, bewiesene Prüfmethoden für Ergebnisse fremder Bibliotheken.

## Reihenfolge

1. **Listenbeweis:** 2, 1, N3, dann 4 als Beispiel. Als eigener ADR, weil das Modell wächst.
2. **Kleine Schritte mit viel Wirkung:** 7, 20, 17, 18.
3. **Alltagscode:** 8, 9, 6, 10.
4. **Alleinstellung:** 16 mit N2, danach 13 und 14.
5. **Große Vorhaben:** 19 und 12.

## Was nicht geprüft ist

- Beide Repositories wurden gezielt durchsucht, nicht Zeile für Zeile gelesen. Gelesen wurden die genannten Stellen und ihre Umgebung.
- Die Array-Befehle im Prototyp sind noch nicht mit der echten Runtime verglichen. Der Beweis ist von Hand geführt, die Automatik dafür fehlt.
- Mit dem Patch baut die ganze Beweisbibliothek, auch der Korrektheitsbeweis der Automatik. Die Automatik selbst lässt Methoden mit
  Array-Befehlen und Schleifen aber noch offen. Selvage wurde mit dem Patch nicht gebaut oder abgenommen.
- Die Zählung nach Namen und Codeform ergibt Größenordnungen. „Schleife“ heißt hier: Die Methode enthält einen Rücksprung.

[scev]: https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/jit/scev.cpp
[rangecheck]: https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/jit/rangecheck.h
[maxlength]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Array.cs#L2641
[stride]: https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/jit/loopcloning.cpp#L1234
[foreach]: https://github.com/dotnet/roslyn/blob/b7037d7c8045d1b15fae9a11b0efb53248494b3c/src/Compilers/CSharp/Portable/Lowering/LocalRewriter/LocalRewriter_ForEachStatement.cs#L857
[resource]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Resources/ResourceReader.cs#L263
[concurrent]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Diagnostics/Tracing/TraceLogging/ConcurrentSet.cs#L36
[regex]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Text.RegularExpressions/src/System/Text/RegularExpressions/RegexCharClass.cs#L1333
[nonversionable]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/Common/src/System/Runtime/Versioning/NonVersionableAttribute.cs
[stringeq]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/String.Comparison.cs#L627
[nullable]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Nullable.cs#L19
[recordeq]: https://github.com/dotnet/roslyn/blob/b7037d7c8045d1b15fae9a11b0efb53248494b3c/src/Compilers/CSharp/Portable/Symbols/Synthesized/Records/SynthesizedRecordEquals.cs
[preinit]: https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/tools/aot/ILCompiler.Compiler/Compiler/TypePreinit.cs
[decimal]: https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Decimal.cs#L60
[generics]: https://github.com/dotnet/runtime/blob/v11.0.0/docs/design/coreclr/botr/shared-generics.md
[memory]: https://github.com/dotnet/runtime/blob/v11.0.0/docs/design/specs/Memory-model.md
[key]: https://github.com/dotnet/roslyn/blob/b7037d7c8045d1b15fae9a11b0efb53248494b3c/src/Compilers/Core/Portable/Compilation/DeterministicKey.cs
[accessor]: https://github.com/dotnet/runtime/blob/v11.0.0/docs/design/features/unsafeaccessors.md
[explainer]: https://github.com/dotnet/roslyn/blob/b7037d7c8045d1b15fae9a11b0efb53248494b3c/src/Compilers/CSharp/Portable/Binder/PatternExplainer.cs
