# Was Sizzle aus den Quellen von Roslyn und der .NET-Runtime lernen kann

Gelesen und vermessen am 22. und 23.12.2026: `dotnet/runtime` auf `main` (`9ab2f025`), `dotnet/roslyn` auf `main`
(`41e83418`), dazu die ausgelieferten DLLs von .NET 11.0.0 und SDK 11.0.100. Alle Links zeigen auf diese Staende.
Das Dokument ist eine Untersuchung, kein Beschluss. Was
[ADR-05](../adr/ADR-05-objects-enums-lambdas.md) schon aus den .NET-Quellen ableitet, steht hier nicht noch einmal.

Jeder Punkt nennt seinen Stand:

- **ausgefuehrt**: mit dem echten Werkzeug, der echten DLL oder Lean 4.35.0 gelaufen, in einem Linux-Container.
- **gelesen**: aus Quelltext oder Dokumentation belegt, nicht gelaufen.
- **Vorschlag**: Schlussfolgerung, noch nicht erprobt.

Die Lean-Dateien zu den Experimenten liegen in [dotnet-sources/](dotnet-sources/); `run.sh` prueft sie. Sie gehoeren
nicht zum Produkt und sind kein Ersatz fuer einen erzeugten Beweis.

## Stand gegenueber `main`

Die Untersuchung lief gegen einen aelteren Stand (`60d77ac`, Version 0.1.0-pilot.1, damals noch unter dem Namen Sizzle).
Am 23.12.2026 wurde jeder Punkt gegen `main` (`43dd60a`, Version 1.0.1, Lean 4.37.1) geprueft. "Heute" im Text unten meint den
aelteren Stand; massgeblich ist diese Tabelle. Die Punkte 1 und 2 sind danach behoben worden. Die Lean-Dateien laufen gegen die
Bibliothek dieses Stands.

| Nr. | Stand auf `main` | Issue |
|---|---|---|
| 1 | behoben: beide Extraktoren teilen eine Liste erlaubter Flags, sonst `SEL1101` | [40](https://github.com/simon-ai-labs/selvage/issues/40) |
| 2 | behoben: `SEL4025` in `verify`, `accept` und `check` | [39](https://github.com/simon-ai-labs/selvage/issues/39) |
| 3 | offen | [41](https://github.com/simon-ai-labs/selvage/issues/41) |
| 4 | offen | [42](https://github.com/simon-ai-labs/selvage/issues/42) |
| 5 | Generatoren erledigt; Abgleich ueber das PDB offen | [43](https://github.com/simon-ai-labs/selvage/issues/43) |
| 6 | erledigt durch die Strategie `program` (ADR-05); `paths` ist entfallen (Pull Request 37) | keines |
| 7 | schon erfasst | [29](https://github.com/simon-ai-labs/selvage/issues/29) |
| 8 | Pfade aus dem IL erledigt (ADR-05); Schleifen offen | [44](https://github.com/simon-ai-labs/selvage/issues/44) |
| 9 | Aufrufe und lokale Variablen erledigt (ADR-05); der Rest steht bei Punkt 10 | [45](https://github.com/simon-ai-labs/selvage/issues/45) |
| 10 | offen | [45](https://github.com/simon-ai-labs/selvage/issues/45) |
| 11 | offen | [46](https://github.com/simon-ai-labs/selvage/issues/46) |
| 12 | offen | [47](https://github.com/simon-ai-labs/selvage/issues/47) |
| 13 | schon erfasst | [26](https://github.com/simon-ai-labs/selvage/issues/26) |
| 14 | offen | [48](https://github.com/simon-ai-labs/selvage/issues/48) |
| 15 | offen | [49](https://github.com/simon-ai-labs/selvage/issues/49) |
| 16 | offen | [50](https://github.com/simon-ai-labs/selvage/issues/50) |
| 17 | offen | [51](https://github.com/simon-ai-labs/selvage/issues/51) |
| 18 | offen | [52](https://github.com/simon-ai-labs/selvage/issues/52) |
| 19 | offen | [53](https://github.com/simon-ai-labs/selvage/issues/53) |
| 20 | erledigt, aus einem frischen Checkout nachgeprueft | keines |

Fuer die neuen Dinge N1 bis N8 gibt es keine Issues.

## Das Wichtigste zuerst

1. **Zwei Luecken liessen eine falsche Freigabe zu** (Punkte 1 und 2, beide ausgefuehrt, inzwischen behoben). Eine DLL mit
   vorkompiliertem Maschinencode wird als bewiesen gemeldet und rechnet nachweislich etwas anderes.
2. **Das SDK-Paket entsteht aus einem frischen Checkout ohne das Werkzeug** (Punkt 20, ausgefuehrt).
3. **Die symbolische Ausfuehrung geht viel schneller**: 0,6 s statt 11,3 s fuer dieselbe Methode, mit denselben
   Axiomen (Punkt 6, ausgefuehrt).
4. **Ein zweiter, unabhaengiger Kernel liegt schon in der gepinnten Toolchain** (Punkt 3, ausgefuehrt).
5. **Die Reihenfolge in ADR-05 passt nicht zu echtem .NET-Code**: Vorzeichenlose Typen und statische Aufrufe schalten
   viel mehr frei als lokale Variablen (Punkt 9, gemessen).
6. **Sizzles CIL-Modell traegt auch fremden Code**: Eine Methode aus der ausgelieferten `System.Net.Requests.dll` ist
   damit fuer alle 2^96 Eingaben bewiesen (N1, ausgefuehrt).

## Uebersicht

| Nr. | Optimierung | Wirkung | Stand | Aufwand |
|---|---|---|---|---|
| 1 | Methodenflags pruefen (`Synchronized`, `Async`) | schliesst Luecke | ausgefuehrt | klein |
| 2 | Vorkompilierten Code ablehnen (ReadyToRun) | schliesst Luecke | ausgefuehrt | klein |
| 3 | Zweiter Kernel aus der Toolchain | Vertrauen | ausgefuehrt | mittel |
| 4 | Austausch von Code zur Laufzeit als Annahme, Nachtraege zu ECMA-335 als Quelle | Ehrlichkeit | gelesen | klein |
| 5 | Echte Compiler-Kommandozeile samt Generatoren | Vertrauen | gelesen | mittel |
| 6 | Ausfuehrung durch Auswertung statt `simp` | Tempo | ausgefuehrt | mittel |
| 7 | Beweise wiederverwenden | Tempo | Vorschlag | mittel |
| 8 | Pfade aus dem IL, nicht aus dem C# | Abdeckung | ausgefuehrt (Bausteine) | gross |
| 9 | Andere Reihenfolge beim Ausbau | Abdeckung | gemessen | Planung |
| 10 | Vorzeichenlose Zahlen als zweite Lesart derselben Bits | Abdeckung | ausgefuehrt (Saetze) | mittel |
| 11 | Kleine Wertebereiche vollstaendig auswerten | Abdeckung | ausgefuehrt (Satz) | klein |
| 12 | Ausnahmen als Teil der Regel | Abdeckung | ausgefuehrt (Satz) | mittel |
| 13 | Konstanten aus dem IL als Probeeingaben | Gegenbeispiele | ausgefuehrt (Luecke) | klein |
| 14 | SAT-Solver als Quelle fuer Gegenbeispiele | Gegenbeispiele | ausgefuehrt | mittel |
| 15 | Erfuellbarkeit der Vorbedingung beweisen | Vertrauen | ausgefuehrt | klein |
| 16 | Vertragsaenderungen beweisen statt vergleichen | Bedienung | ausgefuehrt | mittel |
| 17 | Tote Zweige und unnoetiges `checked` melden | Bedienung | Vorschlag | klein |
| 18 | Proben unter mehreren JIT-Einstellungen | Vertrauen | gelesen | klein |
| 19 | Testkorpora von Roslyn und ILVerify nutzen | Tests | gezaehlt | mittel |
| 20 | Paketbau aus frischem Checkout | Fehler | ausgefuehrt | klein |

## A. Vertrauen in den Nachweis

### 1. Methodenflags pruefen

**Fund.** Was eine Methode tut, steht nicht nur in ihrem Rumpf. Bei `miSynchronized` ([corhdr.h:639][corhdr]) baut der JIT
eine Sperre um den Rumpf ([flowgraph.cpp:509][jitsync]); bei `miAsync` ([corhdr.h:645][corhdr]) schreibt er die Methode zu
einem Zustandsautomaten um. Im IL ist beides unsichtbar.

**Heute (ausgefuehrt).** `CilExtractor` liest die Flags nicht. Eine Methode `Larger(int, int)` mit
`[MethodImpl(MethodImplOptions.Synchronized)]` meldet Sizzle als `Proven`. Haelt ein anderer Thread die Sperre auf den Typ und
wird der Aufrufer unterbrochen, wirft derselbe Aufruf `ThreadInterruptedException`. Der Satz verspricht aber eine
erfolgreiche Rueckkehr; ohne Unterbrechung kann der Aufruf ebenso blockieren.

**Massnahme.** Positivliste: nur IL, verwaltet, dazu die Flags fuer Inlining und Optimierung. Alles andere `SIZ1101`.

### 2. Vorkompilierten Code ablehnen

**Fund.** Ein ReadyToRun-Image enthaelt IL und fertigen Maschinencode. Die Runtime nimmt den Maschinencode; das IL ist nur
Ersatz ([readytorun-format.md:26][r2r], Schalter `ReadyToRun` in [clrconfigvalues.h:589][clrconfig]).

**Heute (ausgefuehrt).** Eine Methode `Same(long x)` mit `x == 123456789012L ? 0L : x` wurde mit `PublishReadyToRun`
gebaut. Danach wurden zwei IL-Bytes so geaendert, dass das IL immer `x` liefert; der Maschinencode blieb. Fuer die Regel
`r == x` melden `sizzle verify --assembly` und `sizzle check`: `Release: yes. 1 of 1 required rules proven`. Genau diese
Datei gibt beim Ausfuehren `Same(123456789012)=0` aus. Dass Hash und DLL uebereinstimmen, hilft hier nicht: Der Beweis gilt
fuer Bytes, die nicht laufen.

**Massnahme.** Images ohne `COMIMAGE_FLAGS_ILONLY` oder mit `ManagedNativeHeader` mit eigenem Diagnosecode ablehnen, beim
Beweisen und bei `check --delivered`.

**Folge fuer die Auslieferung (gelesen).** Wer mit ReadyToRun oder Trimming veroeffentlicht, bekommt eine andere Datei als
die bewiesene und scheitert zu Recht an `SIZ4002`. Der saubere Weg ist nicht, das zu lockern, sondern den Satz auf die
veroeffentlichte Datei neu zu beziehen: Ein Rumpf ohne Token sollte das Trimming
bytegleich ueberstehen (nicht erprobt); wo er es nicht tut, muss neu bewiesen werden. Fuer ReadyToRun und
NativeAOT muss der Uebersetzer dann ausdruecklich als Annahme genannt werden.

### 3. Zweiter Kernel aus der Toolchain

**Fund.** Lean 4.35.0 bringt neben `leanexport` mehrere unabhaengige Pruefer mit. [soundness.md](../soundness.md) nennt den einen
Kernel-Lauf und den fehlenden zweiten Pruefer als Restrisiko.

**Ausgefuehrt** am erzeugten Beweis von `Starter.Amounts.Outstanding`; je ein Lauf:

| Schritt | Ergebnis | Zeit |
|---|---|---|
| `lean` (Beweis erzeugen und pruefen) | bewiesen | 2,6 s |
| `leanexport` | 8,6 MB | 1,35 s |
| `nanoda_bin` (Rust), Axiome auf die drei erlaubten begrenzt | 2526 Deklarationen, kein Fehler | 0,77 s |
| `con-ron --verified` | angenommen | 1,2 s |
| `con-leche --verified` | 2211 Deklarationen angenommen | 2,7 s |

Einen absichtlich verfaelschten Export hat keiner der beiden geprueften Kernel angenommen: `nanoda_bin` stuerzte ab,
`con-ron` brach mit `fuel exhausted` ab. `lean4lean` lief nicht (unpassendes Dateiformat).

**Massnahme.** Pflichtlauf mit `nanoda_bin` in `sizzle accept` und bei der Freigabe. Er gibt auch die Aussage selbst aus.
Damit haengt der Abgleich in `LeanRunner.RequiredStatement` nicht mehr allein an der Textausgabe von Lean. Ein Absturz
zaehlt als Ablehnung.

### 4. Austausch von Code zur Laufzeit und die Nachtraege zu ECMA-335

**Gelesen.** Drei Mechanismen ersetzen oder ergaenzen Code, ohne die Datei zu aendern: `DOTNET_STARTUP_HOOKS`
([host-startup-hook.md:22][hook]), ReJIT ueber die Profiling-Schnittstelle und Hot Reload. In
[assumptions.md](../assumptions.md) fehlt das; es gehoert als A12 hinein.

Ausserdem pflegt die Runtime [Nachtraege zu ECMA-335][augments]. Sie streichen unter anderem die Regel zu
Rueckwaertsspruengen und praezisieren Modulinitialisierer und `conv.ovf.*.un`. ADR-04 beruft sich nur auf ECMA-335. Fuer
Schleifen und vorzeichenlose Typen sind die Nachtraege massgeblich. Fuer Annahme A11 (`bool` ist 0 oder 1) gibt es in Roslyn
eine offizielle Quelle: [Boolean Representation][boolrep].

### 5. Echte Compiler-Kommandozeile samt Generatoren

**Gelesen.** `_SizzleCaptureCompilation` sammelt Quellen, Symbole und Sprachversion einzeln ein. Ausgaben von Source Generators
entstehen erst im Compiler und stehen nicht in `@(Compile)`. Roslyn gibt die vollstaendige Kommandozeile als
`CscCommandLineArgs` heraus ([Microsoft.CSharp.Core.targets:183][csc]).

**Massnahme.** Diese Zeile mit Roslyns eigenem Parser lesen und Generatoren mitlaufen lassen. Zweiter Schritt: Roslyns
[Rebuild][rebuild] baut eine DLL aus PDB und Quellen nach. Damit liesse sich zeigen, dass Regel und DLL aus demselben
Quelltext stammen; heute ist das eine Annahme.

## B. Tempo

### 6. Ausfuehrung durch Auswertung statt `simp`

**Fund.** Bei `Outstanding` entfallen von rund 2,4 s etwa 1,4 s auf Taktiken und 0,25 s auf die Pruefung im Kernel. Teuer ist
also `sz_run`, das jede Instruktion mit `simp` abarbeitet. `run` ist aber eine berechenbare Funktion: Zwischen zwei
Verzweigungen genuegt eine einzige Auswertung (`rfl`), Vergleiche bleiben als Symbole stehen.

**Ausgefuehrt**, je ein Lauf, gleiche Aussage, gleiche Axiome:

| Methode | `sz_run` | Auswertung |
|---|---|---|
| `IsTickBetween`, 20 Instruktionen, 8 Faelle, nur Ausfuehrung | 11,3 s | 0,6 s |
| dieselbe, ganzer Beweis | 12,4 s | 1,8 s |
| 102 Instruktionen ohne Verzweigung | 21,5 s | 3,0 s |
| 202 / 402 Instruktionen ohne Verzweigung | nicht gemessen | 7,5 s / 22,7 s |

Der Zuwachs ist staerker als linear, vermutlich weil `fetch` die Instruktion in einer Liste sucht.

**Massnahme.** Pro Grundblock ein Lemma erzeugen ([Blocks.lean](dotnet-sources/Blocks.lean)), Faelle erst danach
unterscheiden. Das Modell bleibt unveraendert, nur der Generator und die Taktik aendern sich.

### 7. Beweise wiederverwenden

**Vorschlag.** Der Satz haengt nur am Rumpf und am Vertrag. In der erzeugten Datei steht aber auch der Hash der DLL
(`assemblySha256`); so aendert sich jede Beweisdatei, sobald sich irgendwo in der DLL etwas aendert. Den Hash aus dem Satz in den Nachweis verschieben und
den Beweis unter Rumpf, Vertrag und Hash der Beweisbibliothek ablegen. Ein Treffer wird im Kernel neu geprueft (gemessen: unter
1 s), nie einfach geglaubt. Roslyn [baut deterministisch][determinism]; unveraenderte Methoden treffen also.
Umgesetzt ist das ohne Ablage und ohne neue Pruefung im Kernel in [ADR-17](../adr/ADR-17-reuse-per-method.md).

## C. Abdeckung

### 8. Pfade aus dem IL, nicht aus dem C#

**Ausgefuehrt.** Aus `if (x == K) return checked(x + 0L); return x;` macht Roslyn einen Rumpf ohne Verzweigung
(`ldarg.0; ldc.i8; pop; pop; ldarg.0; ret`). `AutoProof` folgt dem C#, unterscheidet Faelle, die es im IL nicht gibt, und bleibt
mit `SIZ3001` offen. ADR-05 nennt den Grundsatz bereits; neu ist der Weg:

- Der Graph kommt aus dem dekodierten IL, die Lemmas aus Punkt 6 beschreiben seine Bloecke.
- Roslyns [`ControlFlowGraph`][cfg] liefert nur noch die Zuordnung zur Quellzeile.
- Ein Ruecksprung wird zu einem Blocklemma mit Induktion. Schleifen brauchen dann eine Invariante, aber kein neues Modell.

### 9. Andere Reihenfolge beim Ausbau

**Gemessen** mit Sizzles eigenem `CilDecoder` ueber die ausgelieferten DLLs. Runtime: 137.359 Methoden mit IL in 101 DLLs.
476 passen schon heute zu Signatur und Modell, 275 davon ohne Parameter. Betrachtet werden im Weiteren die statischen
Methoden, deren Signatur nur aus Ganzzahlen, `bool` und `enum` besteht:

| Baustein | allein blockierend, Runtime (3.045 Methoden) |
|---|---|
| kleine und vorzeichenlose Typen | 414 |
| statischer Aufruf in derselben DLL | 274 |
| `ldsfld` | 201 |
| Aufruf in eine andere DLL | 76 |
| vorzeichenloser Vergleich und Ueberlauf | 75 |
| Schieben, `not`, `neg` | 38 |
| **lokale Variablen** | **16** |
| Division, Rest | 11 |
| `switch` | 10 |

Die ersten beiden Bausteine zusammen bringen 45,2 %, mit `ldsfld` 52,7 %, mit vorzeichenlosen Vergleichen 59,3 %. In Roslyn
(93.736 Methoden, 762 mit solcher Signatur) reichen vorzeichenlose Typen und statische Aufrufe fuer 36,5 %; lokale Variablen
und vorzeichenlose Vergleiche heben das auf 64,8 %.

**Massnahme.** In ADR-05 vorzeichenlose Typen und statische Aufrufe vor Schritt 2 ziehen. Einschraenkung: Die Zahlen sind
Obergrenzen. Aufgerufene Methoden wurden nicht mitgeprueft, und dekodierbar heisst noch nicht automatisch beweisbar.
Geschaeftscode kann anders aussehen als eine Basisbibliothek. Und: Ruempfe mit `[Intrinsic]` in der CoreLib ersetzt der JIT;
Aufrufe dorthin duerfen nicht einfach ueber ihr IL verfolgt werden.

### 10. Vorzeichenlose Zahlen als zweite Lesart derselben Bits

**Fund.** Die Basisbibliothek prueft Grenzen fast nie mit zwei Vergleichen, sondern ueber eine Umdeutung:
`(uint)start > (uint)_length || (uint)length > (uint)(_length - start)` ([Span.cs:407][span]).

**Ausgefuehrt** ([BclIdioms.lean](dotnet-sources/BclIdioms.lean)). Diese Zeile ist genau dann falsch, wenn `0 <= start`,
`0 <= length` und `start + length <= _length` gilt; `omega` beweist das direkt. Ebenso bewiesen, jeweils fuer alle Eingaben:

- `HashHelpers.FastMod` gleich `value % divisor` fuer jeden Teiler unter 2^31 ([HashHelpers.cs:174][fastmod]). Im Quelltext
  steht das nur als `Debug.Assert`.
- die Multiplikation, die in `DateTime` zwei Divisionen ersetzt ([DateTime.cs:102][datetime]),
- der 3-Bit-Zaehler in `System.Threading.Lock`: kein Uebertrag in das Nachbarfeld ([Lock.MultiThreading.cs:777][lock]).

**Massnahme.** `uint`, `ulong`, `byte`, `ushort` in Signatur und Vertrag; `conv.u*`, `clt.un`, `cgt.un`, `shr.un`. Das Modell rechnet
schon auf `BitVec`, es fehlt die zweite Lesart (`toNat` neben `toInt`). `FastMod` braucht nichtlineare Schritte, die `omega` und
`grind` nicht finden; solche Saetze gehoeren als Lemma in die Bibliothek.

### 11. Kleine Wertebereiche vollstaendig auswerten

**Ausgefuehrt.** Der Bit-Trick aus [HexConverter.cs:85][hex] ist fuer alle 256 Bytes und beide Schreibweisen mit
`decide +kernel` bewiesen, ohne jede Rechenstrategie und nur mit `propext` und `Quot.sound`.

**Massnahme.** Neue Strategie: Sind alle Parameter `bool`, `byte` oder ein kleines `enum` mit begrenzender Vorbedingung,
wertet der Kernel alle Faelle aus. Das nimmt `transition-cases` die Handarbeit und verkraftet beliebige Bit-Tricks.

### 12. Ausnahmen als Teil der Regel

**Fund.** In den Bibliotheken der Runtime stehen ohne Testordner 1.490 Zeilen mit `ThrowIfNegative`, `ThrowIfGreaterThan` und
aehnlichen Waechtern. Heute kann eine Regel nur sagen, was bei Erfolg gilt; ein absichtliches `throw` ist unbeweisbar.

**Ausgefuehrt.** `SqlInt64` erkennt Ueberlauf an Vorzeichen statt mit `checked` ([SQLInt64.cs:106][sql]). Die Bedingung ist
fuer `+` und `-` genau dann wahr, wenn das Ergebnis nicht in 64 Bit passt (bewiesen als Formel, nicht ueber die DLL).

**Massnahme.** `Spec.Throws<TException>(bedingung)` mit der Aussage: Die Methode wirft genau dann, wenn die Bedingung gilt.
Das Modell kennt den Ausgang `threw` schon, unterscheidet aber noch keine Ausnahmetypen.

## D. Gegenbeispiele und Rueckmeldung

### 13. Konstanten aus dem IL als Probeeingaben

**Ausgefuehrt.** Fuer `if (x == 123456789012L) return 0L; return x;` mit der Regel `r == x` meldet Sizzle
`SIZ3001 ... omega could not prove the goal`. Ein Gegenbeispiel gibt es, die Suche findet es nur nicht: Sie nimmt Werte aus
dem Vertrag, nicht aus dem Rumpf.

**Massnahme.** Alle `ldc.*` des Rumpfs samt Nachbarwerten in `Prober.Candidates` aufnehmen. Das ist klein und verwandelt
offene Punkte in Widerlegungen mit konkreter Eingabe.

### 14. SAT-Solver als Quelle fuer Gegenbeispiele

**Ausgefuehrt** ([Oracle.lean](dotnet-sources/Oracle.lean)). `bv_decide` findet `x = 123456789012` sofort. Es findet auch einen
Ueberlauf in der Runtime selbst: `RecordManager.NewCapacity` rechnet ohne Pruefung `capacity + capacity`
([RecordManager.cs:78][record]) und liefert nach dieser Formel fuer 2147483647 den Wert -2. Praktisch ist das wohl folgenlos, weil vorher der
Speicher ausgeht; als Beispiel zeigt es, was die Suche leistet.

**Massnahme.** Nur bei offenem Beweis fragen, das Ergebnis im Kindprozess an der DLL ausfuehren und nur dann melden, wenn die DLL
die Regel wirklich verletzt. Als Beweis taugt `bv_decide` nicht: Es bringt ein eigenes Axiom mit und wuerde an `SIZ4008`
scheitern.

### 15. Erfuellbarkeit der Vorbedingung beweisen

**Ausgefuehrt** ([Contracts.lean](dotnet-sources/Contracts.lean)). `Contract.Satisfiable` steht in `Binding.lean`, wird aber nie
benutzt; `SIZ1003` beruht auf Suche. Die Probe kennt eine zulaessige Eingabe bereits. Der Satz dazu ist eine Zeile
(`⟨[...], by decide, by decide⟩`) und braucht nur `propext`. Damit ist ein leerer Beweis aus widerspruechlicher Vorbedingung
ausgeschlossen, nicht nur unwahrscheinlich.

### 16. Vertragsaenderungen beweisen statt vergleichen

**Fund.** Roslyn trennt freigegebene und neue Schnittstellen in `PublicAPI.Shipped.txt` und `PublicAPI.Unshipped.txt`. Sizzle
meldet dagegen jede Aenderung eines freigegebenen Vertrags gleich (`SIZ4004`), auch eine reine Verschaerfung.

**Ausgefuehrt.** `Refines new old` und der Satz, dass jeder Beweis des neuen Vertrags auch den alten beweist, gelten einmal
fuer alle Vertraege und Ruempfe. Eine strengere Vorbedingung wird im Beispiel mit konkreter Eingabe widerlegt.

**Massnahme.** `SIZ4004` um das Urteil *staerker*, *gleichwertig* oder *schwaecher, zum Beispiel bei ...* ergaenzen. Die
Freigabe bleibt beim Menschen; er sieht nur, was er freigibt.

### 17. Tote Zweige und unnoetiges `checked` melden

**Vorschlag.** Jedes Blatt eines erzeugten Beweises versucht zuerst `exfalso; omega`. Gelingt das, ist der Zweig unter der
Vorbedingung unerreichbar. Sizzle wirft diese Erkenntnis heute weg. Als Hinweis an der Codezeile zeigt sie toten Code
oder eine zu enge Vorbedingung. Ebenso laesst sich melden, welches `checked` nie ausloesen kann.

### 18. Proben unter mehreren JIT-Einstellungen

**Gelesen.** Die Probe ruft jede Eingabe einmal auf und sieht damit meist nur unoptimierten Code. Die Runtime hat Schalter
dafuer, auch im Release-Build: `TieredCompilation`, `TieredPGO`, `ReadyToRun` ([clrconfigvalues.h:478][clrconfig]).

**Massnahme.** Dieselben Eingaben mit `DOTNET_TieredCompilation=0` und mit Standardwerten laufen lassen und vergleichen. Jede
Abweichung widerlegt Annahme A3 fuer diesen Rumpf. Der neue Interpreter waere ein dritter Vergleich, liegt der ausgelieferten
Linux-Runtime 11.0.0 aber nicht bei.

## E. Tests und Paket

### 19. Testkorpora von Roslyn und ILVerify

**Gezaehlt.** In Roslyn stehen 9.267 Zeilen mit `VerifyIL(` in 222 Dateien: C#-Quelltext neben dem erwarteten IL. Das ist die
beste vorhandene Sammlung dafuer, welche IL-Formen ein Sprachmittel wirklich erzeugt. Sizzles Dekoder und Generator
koennen daran bei jedem Compilerwechsel geprueft werden. Die Runtime liefert mit [ILVerification.Tests][ilverify] das
Gegenstueck: 40 IL-Dateien, darunter absichtlich ungueltiges IL,
das Sizzle ablehnen muss.

### 20. Paketbau aus frischem Checkout

**Ausgefuehrt.** `dotnet pack pack/Sizzle.Sdk -c Release -o artifacts/packages` erzeugt aus einem frischen Checkout ein Paket mit 23
statt 33 Dateien, 141 KB statt 10,9 MB: `tools/sizzle.dll` fehlt. Jeder Build damit endet mit `SIZ4000`. Ein zweiter Lauf
repariert es nicht, weil das Paket als aktuell gilt; erst Loeschen hilft. Die Dateiliste wird ausgewertet, bevor das Werkzeug
gebaut ist. `release.yml` verdeckt das, weil dort vorher die Tests bauen.

**Massnahme.** Dateiliste in einem Target nach dem Build bilden und den Paketbau abbrechen, wenn `sizzle.dll` fehlt.

## F. Neue Dinge

**N1. Vertraege fuer DLLs, die einem nicht gehoeren (ausgefuehrt).** `TimerThread.IsTickBetween`
([TimerThread.cs:618][tick]) entscheidet in .NET, ob ein Timer abgelaufen ist, auch wenn der 32-Bit-Zaehler ueberlaeuft. Aus
der ausgelieferten `System.Net.Requests.dll` 11.0.0 gelesen und mit Sizzles unveraendertem Modell bewiesen: Die Antwort ist genau
dann wahr, wenn der Wert auf dem Zahlenkreis in `[start, end)` liegt, fuer alle 2^96 Eingaben
([TickBetween.lean](dotnet-sources/TickBetween.lean)). Der Beweis ist von Hand gefuehrt. Mit `Verify.For(...)` gibt es den Einstieg
schon. Das waere ein Alleinstellungsmerkmal: beweisen, was ein fremdes NuGet-Paket tut, ohne Zugriff auf seinen Quelltext.

**N2. Gepackte Zustandswoerter (Teil ausgefuehrt).** `System.Threading.Lock` haelt Sperrbit, Zaehler und Wartende in einem
`uint` und aendert es per Compare-and-Swap ([Lock.MultiThreading.cs:725][lock]). Jeder Schritt ist eine reine Funktion auf einer
Zahl, also ein `[Transition]`. Neu waere `Spec.Invariant`: einmal fuer alle Schritte bewiesen, gilt sie fuer jede Reihenfolge und
bei CAS auch fuer jede Verschraenkung der Threads an diesem Wort.

**N3. Schnell gleich einfach (Vorschlag).** Fuer optimierten Code ist die beste Regel oft eine zweite, einfache Methode:
`Spec.Ensures(r => r == Slow(x))`. `FastMod`, `DateTime` und `HexConverter` sind genau solche Paare. Der Nutzer schreibt weiter nur
C#; noetig sind statische Aufrufe aus Punkt 9.

**N4. Regeln aus vorhandenem Code vorschlagen (gezaehlt).** Die Bibliotheken der Runtime enthalten ohne Testordner 23.450 Zeilen
mit `Debug.Assert`, Roslyn 17.256 Zeilen mit Assert- oder `Contract.ThrowIf`-Aufrufen. Am Anfang der Methode ist das eine
Vorbedingung, vor `return` eine Nachbedingung. Ein Code-Fix kann daraus `Spec`-Zeilen vorschlagen; uebernehmen muss sie ein Mensch.

**N5. Pflichten an der Aufrufstelle (Vorschlag).** Annahme A5 sagt, dass niemand prueft, ob Aufrufer die Vorbedingung
einhalten. Ein Analyzer kann jede Aufrufstelle melden, an der sie nicht offensichtlich gilt. Roslyns [Interceptors][interceptors]
erlauben einen zweiten Schritt: Der Build ersetzt genau diese Aufrufe durch eine geprueft werfende Variante.

**N6. Den JIT selbst beweisen (ausgefuehrt).** Annahme A3 (die Runtime rechnet richtig) ist heute nur durch Stichproben
gedeckt. RyuJIT ersetzt Divisionen durch Multiplikationen mit fest eingetragenen Zahlen ([utils.cpp:3480][magic]). Alle 16 Eintraege
dieser Tabelle, fuer 32 und 64 Bit, sind jetzt fuer jeden Dividenden bewiesen ([JitMagic.lean](dotnet-sources/JitMagic.lean));
bewiesen ist die Rechnung mit diesen Zahlen, nicht der C++-Code des JIT. Fuer LLVM
macht das Projekt [lean-mlir](https://arxiv.org/abs/2407.03685) dasselbe in grossem Stil; fuer RyuJIT haben wir nichts
Vergleichbares gefunden, allerdings auch nicht erschoepfend gesucht.

**N7. Zu schwache Regeln finden (Vorschlag).** Sizzle veraendert den Rumpf (`>` zu `>=`, `+1` zu `-1`) und versucht den Beweis erneut.
Gelingt er, ist die Regel zu schwach. Das uebliche Problem dabei sind Aenderungen ohne Wirkung; hier kann Lean versuchen zu beweisen,
dass beide Fassungen gleich rechnen.

**N8. Beweis im Paket (Vorschlag).** Ein NuGet-Paket liefert den Export aus Punkt 3 mit. Der Empfaenger prueft ihn mit einem kleinen
Pruefer gegen die DLL, ohne Lean und ohne Quelltext.

## Geprueft und verworfen

- **`bv_decide` als Beweisstrategie:** eigenes Axiom. Der Versuch, das SAT-Zertifikat im Kernel nachzurechnen, lief in den
  Speicher (Abbruch).
- **`grind` als Ersatz fuer `omega`:** beweist Ringgleichungen auf `BitVec`, scheitert aber schon an
  `0 <= x <= 10, 0 <= y ⊢ x*y <= 10*y`. Als zusaetzlicher Versuch bei Produkten brauchbar.
- **Regex-Engine der Runtime:** Fuer eine Erweiterung der NonBacktracking-Engine gibt es bereits eine
  [Lean-Formalisierung](https://drops.dagstuhl.de/storage/00lipics/lipics-vol352-itp2025/html/LIPIcs.ITP.2025.16/LIPIcs.ITP.2025.16.html).
  Kein Feld fuer uns.

## Vorgeschlagene Reihenfolge

1. **Sofort:** 1, 2 und 20. Klein, und 1 und 2 beruehren die zentrale Zusage. Danach voller Abnahmelauf.
2. **Schnell wirksam:** 13, 15, 3, 18.
3. **Grundlage:** 6 und 8 zusammen, weil beide den Generator auf Bloecke umstellen. Dann 7.
4. **Breite:** ADR-05 nach Punkt 9 umordnen, dann 10, 11, 12.
5. **Danach das Neue:** N1 zuerst. Es nutzt am meisten von dem, was schon da ist, und laesst sich an echtem .NET-Code zeigen.

## Was nicht geprueft wurde

- Alle Zeiten stammen aus einem Container und einzelnen Laeufen, nicht aus einer Messreihe.
- Kein Vorschlag ist im Produkt umgesetzt; ein Abnahmelauf fand nicht statt.
- Roslyn und die Runtime wurden gezielt durchsucht und ueber die DLLs vollstaendig gezaehlt, aber nicht Zeile fuer Zeile gelesen.
- Zaehlungen mit `grep` zaehlen Zeilen, auch in Kommentaren.

[corhdr]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/coreclr/inc/corhdr.h#L637-L645
[jitsync]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/coreclr/jit/flowgraph.cpp#L509
[r2r]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/docs/design/coreclr/botr/readytorun-format.md?plain=1#L26
[clrconfig]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/coreclr/inc/clrconfigvalues.h#L478-L589
[hook]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/docs/design/features/host-startup-hook.md?plain=1#L22
[augments]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/docs/design/specs/Ecma-335-Augments.md
[span]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/System.Private.CoreLib/src/System/Span.cs#L407
[fastmod]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/Common/src/System/Collections/HashHelpers.cs#L174
[datetime]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/System.Private.CoreLib/src/System/DateTime.cs#L102
[lock]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/System.Private.CoreLib/src/System/Threading/Lock.MultiThreading.cs#L725-L787
[hex]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/Common/src/System/HexConverter.cs#L85
[sql]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/System.Data.Common/src/System/Data/SQLTypes/SQLInt64.cs#L106-L118
[record]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/System.Data.Common/src/System/Data/RecordManager.cs#L78
[tick]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/libraries/System.Net.Requests/src/System/Net/TimerThread.cs#L618
[magic]: https://github.com/dotnet/runtime/blob/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/coreclr/jit/utils.cpp#L3480-L3514
[ilverify]: https://github.com/dotnet/runtime/tree/9ab2f025191d4acbd4be4b390ee2054933a535a0/src/coreclr/tools/ILVerification.Tests
[boolrep]: https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/docs/compilers/Boolean%20Representation.md
[csc]: https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/src/Compilers/Core/MSBuildTask/Microsoft.CSharp.Core.targets#L183
[rebuild]: https://github.com/dotnet/roslyn/tree/41e834187be12e62d01cfc2255765abbf8ab36b7/src/Compilers/Core/Rebuild
[determinism]: https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/docs/compilers/Deterministic%20Inputs.md
[cfg]: https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/src/Compilers/Core/Portable/Operations/ControlFlowGraph.cs
[interceptors]: https://github.com/dotnet/roslyn/blob/41e834187be12e62d01cfc2255765abbf8ab36b7/docs/features/interceptors.md
