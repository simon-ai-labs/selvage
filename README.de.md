# Selvage

Selvage bringt formale Verifikation direkt in den .NET-Build. Die Regel steht an der Methode,
der Build prueft sie mit Lean 4 gegen die kompilierte DLL, und ein gescheiterter Nachweis ist ein
Build-Fehler an der Codezeile.

Ein Rabatt auf eine Bestellung, in ganzen Cent: nichts unter 100,00, dann 5 %; ab 500,00 10 %, fuer Mitglieder 15 %, und nie mehr als 100,00.
Die Regel wiederholt die Stufen nicht. Sie sagt, was unabhaengig davon gelten muss: Der Rabatt ist nie negativ, nie hoeher als die
Bestellung und nie hoeher als die Obergrenze.

```csharp
private const long MaxCents = 10_000L;

[Verify]
public static long DiscountCents(long totalCents, bool isMember)
{
    Spec.Requires(totalCents >= 0L && totalCents <= 1_000_000L);
    Spec.Ensures((long result) => result >= 0L && result <= totalCents);
    Spec.Ensures((long result) => result <= 10_000L);

    if (totalCents < 10_000L)
        return 0L;
    if (totalCents < 50_000L)
        return totalCents / 20L;
    if (isMember)
        return Capped(totalCents / 100L * 15L);
    return Capped(totalCents / 10L);
}

private static long Capped(long discount) => discount > MaxCents ? MaxCents : discount;
```

```text
$ dotnet build
  Discounts net11.0 succeeded → bin/Debug/net11.0/Discounts.dll (Selvage: all rules proven for the optimised form)

# nach einem Fehler im Code (Capped im Zweig fuer Mitglieder vergessen):
Discounts.cs(25,13): error SEL2001: Method DiscountCents is refuted. Input (totalCents = 999999, isMember = true):
  the optimised form returns 149985. Violated: (long result) => result <= 10_000L in Discounts.cs(16,22).
```

Beide Ausgaben stammen aus Builds von [samples/Discounts](samples/Discounts), die zweite mit der fehlerhaften Variante; Pfade sind gekuerzt, die Dauer des Builds fehlt.

Eine Regel kann das Ergebnis auch vollstaendig festlegen:

```csharp
[Verify]
public static long Outstanding(long total, long paid)
{
    Spec.Requires(total >= 0L && paid >= 0L);
    Spec.Ensures((long result) => result >= 0L);
    Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

    return total > paid ? checked(total - paid) : 0L;
}
```

Im Projekt liegt keine Lean-Datei. Selvage erzeugt den Beweis selbst und laesst ihn von Lean pruefen;
einen handgeschriebenen Beweis als Ausweichweg gibt es nicht.

Der Nachweis gilt fuer die DLL, nicht fuer den Quelltext: Selvage liest den
Rumpf der Methode aus der Assembly, und Lean prueft einen Satz ueber genau diese Bytes und fuer alle
Eingaben. Was die Instruktionen bedeuten, legt ein eigenes CIL-Modell in Lean fest; ausser .NET und
Lean wird nichts gebraucht.

Veroeffentlicht ist Version [1.5.0](docs/release-notes-1.5.0.md); dieser Checkout entwickelt 1.8.0. Eine unabhaengige Pruefung steht aus. **Die Versionen 1.0.0, 1.0.1 und 1.1.0 koennen falsche Regeln als bewiesen melden.** Vor der Verwendung alter Nachweise die [bekannten Fehler und Handlungsempfehlungen](docs/status.md#false-proofs-of-published-versions) pruefen. Was nachgewiesen ist und was nicht, steht in
[docs/claims.md](docs/claims.md) und [docs/status.md](docs/status.md).

## Selvage und Unit-Tests

Ein Unit-Test prueft die Eingaben, an die jemand gedacht hat. Ein Beweis gilt fuer jede Eingabe, die die Vorbedingung zulaesst, und zu
einer verletzten Regel nennt der Build meist eine Eingabe, die es zeigt. Kein Wert muss beim Build bekannt sein: Im Beispiel oben steht `totalCents` fuer
jeden Betrag von 0 bis 1.000.000. Tests braucht es weiterhin fuer Ein- und Ausgabe, fuer das Zusammenspiel der Teile, fuer alles ausserhalb
des Modells und fuer die Frage, ob die Regel selbst die richtige ist: Auch eine falsche Regel wird bewiesen.

**Wofuer:** Entscheidungen ueber Werte, etwa Betraege, Grenzen, Berechtigungen und Zustandsuebergaenge.

**Wofuer nicht:**

- Code, der vor allem .NET oder andere Pakete aufruft: Nur wenige dieser Aufrufe gehoeren zum Modell ([Einschraenkungen](#wichtigste-einschraenkungen)), jeder andere laesst die Regel unbewiesen (`SEL1101`)
- `async`-Methoden (`SEL1009`) und Aussagen ueber mehrere Threads
- die Aufrufer einer Methode: Fuer einen Aufruf, der die Vorbedingung verletzt, sagt die Regel nichts, und Selvage prueft nicht, ob die Aufrufer sie einhalten ([Annahme A5](docs/assumptions.md))

Verwandte Werkzeuge: Code Contracts hatte dieselbe Idee. Sein statischer Pruefer nutzte [abstrakte Interpretation](https://www.microsoft.com/en-us/research/publication/static-contract-checking-with-abstract-interpretation/) und [nahm manche Unsoundness bewusst in Kauf](https://link.springer.com/chapter/10.1007/978-3-662-46081-8_19); [ab .NET 5 wird es nicht unterstuetzt](https://learn.microsoft.com/en-us/dotnet/framework/debug-trace-profile/code-contracts).
[Dafny](https://dafny.org) ist eine eigene Sprache, die unter anderem nach C# kompiliert; hier bleibt der Code C#, und geprueft wird die kompilierte DLL.

## Installation

Voraussetzung ist das [.NET SDK 11.0.1xx](https://dotnet.microsoft.com/download/dotnet/11.0) ab 11.0.100; das Projekt muss `net11.0` bauen.
Mit einem spaeteren Feature-Band (ab 11.0.2xx) haelt der Build mit `SEL4009` an, bevor er Lean laedt. Eine `global.json`
waehlt das richtige SDK: `{ "sdk": { "version": "11.0.100", "rollForward": "latestPatch" } }`.
Mit einem aelteren SDK haelt der Build an: Bei einem `net11.0`-Projekt mit dem Paket erscheint die eigene Meldung des SDK,
`NETSDK1045`, weil schon der Restore scheitert und keine Ziele eines Pakets laedt; gelingt der Restore, und mit
`Selvage.Sdk`, ist es `SEL4001`.

```powershell
dotnet add package Selvage.Build
dotnet build
```

Jeder Build prueft die Regeln, Debug wie Release, und haelt standardmaessig bei einer widerlegten, offenen oder nicht erfassten Regel an wie ein Compiler bei einem
Syntaxfehler; `dotnet test` und `dotnet run` bauen vorher und halten also auch an. Weil ein Debug-Build nicht optimiert, laesst Selvage dieselben Quellen
noch einmal so kompilieren, wie ein Release-Build es taete: mit Optimierung, ohne das Symbol `DEBUG`, mit `RELEASE`. Bewiesen wird diese **optimierte
Form**, und der Build sagt das. Die DLL in `bin/Debug` bleibt Byte fuer Byte die des Compilers; was unter `#if DEBUG` steht, gehoert nicht zum Beweis
([ADR-41](docs/adr/ADR-41-every-build.md)). Version `1.1.0` prueft nur Builds mit `Optimize`, wie Release es setzt.

Mit `{"debug":"warning"}` in [selvage.config](docs/quickstart.md#selvageconfig) neben dem Projekt werden offene Regeln bei Builds ohne Optimierung als Warnungen gemeldet. Fuer optimierte Builds gilt `release`, fuer die Auslieferung separat `publish`. Der Beweisstatus bleibt unveraendert. Fehler der Werkzeuge oder ungueltige Nachweise stoppen den Build weiterhin.

**Waehrend des Tippens:** Mit einer [Anbindung fuer VS Code, Rider oder Visual Studio](editors/README.md) prueft Selvage auch noch nicht gespeicherten Text und markiert eine widerlegte Regel am `return` mit der Eingabe, die sie bricht. Das ist kein Nachweis; bewiesen wird nur im Build. Ein Debug-Build uebernimmt danach, was Lean schon akzeptiert hat.
Ist eine Anbindung installiert, ist die Pruefung eingeschaltet; `{"liveVerification":false}` in `selvage.config` schaltet sie ab. Naeheres im [Quickstart](docs/quickstart.md#6-verify-while-you-type).

Der Befehl `selvage` fuer `doctor` und die Freigabe ist ab Version `1.0.1` ein .NET-Tool, die Projektvorlage steckt im
selben Paket. Es braucht dieselbe Version wie `Selvage.Build`; Nachweise mit der Beweisbibliothek einer anderen Version lehnt `check` ab:

```powershell
dotnet new tool-manifest
dotnet tool install selvage
dotnet new install selvage
```

Fragen zu einem Projekt beantwortet dasselbe Tool, ohne etwas zu beweisen: `selvage status` (nutzbar, naechster Schritt), `candidates` (welche Methoden eine Regel tragen koennen),
`method` (was eine Regel an dieser Methode braucht), `bind` (Regeln richtig geschrieben), `result` (letztes Ergebnis und ob es noch zu den Dateien passt) , `explain SEL3001` (was eine Meldung bedeutet und was zu tun ist) und `guide` (Anleitung). Mit `--format json` kommt die
Antwort als JSON ([docs/answers.md](docs/answers.md)). `selvage mcp` bietet dieselben sieben einem KI-Assistenten als lokalen MCP-Server an, `selvage mcp --configure` traegt ihn in `.mcp.json` ein. Freigeben kann
der Server nichts. In einem [Versuch](docs/research/assistant-server-trial.md) kam ein Assistent mit ihm nicht weiter als mit dem Skill allein ([ADR-69](docs/adr/ADR-69-server-for-assistants.md)).

`dotnet add package selvage` geht nicht: NuGet lehnt ein Tool als Paketverweis ab (`NU1212`). Ein Projekt verweist auf
`Selvage.Build`. Tool und `Selvage.Build` muessen dieselbe Version haben.

Lean ist fuer ein Paket zu gross: Der erste Build, der eine Regel beweisen muss, laedt die festgelegte Version einmal je Rechner
(rund 1 GB: Windows 992 MB, Linux 1.018 MB, Mac 973 MB; entpackt 3,8 GB unter Windows, 3,7 GB unter Linux und 3,5 GB auf einem Mac) und vergleicht ihre SHA-256 mit `eng/toolchain.lock.json`.
Sind alle Beweise in `selvage.proofs.json` festgehalten, braucht der Build kein Lean.
Unterstuetzt sind Windows und Linux auf x64 und nach `1.1.1` Macs mit Apple-Prozessor; anderswo, auch auf einem Mac mit Intel-Prozessor, muss Lean mit elan installiert werden. Ohne Netz gibt
`-p:SelvageLeanArchive=<Datei>` ein vorher geladenes Archiv an. Die Pakete liegen auf
[nuget.org](https://www.nuget.org/packages/Selvage.Build); der Autor hat sie nicht signiert. Aus dem Stand dieses
Repositorys baut `bash eng/release/pack.sh` sie nach `artifacts/release` (unter Windows oder Linux, x64).

Fuer KI-Assistenten bringt das Paket einen Skill mit, [`SKILL.md`](pack/skills/selvage/SKILL.md) (englisch): wann sich eine
Regel lohnt, was beweisbar ist, wie man sie schreibt und was bei einer Diagnose zu tun ist. Der erste Build
legt ihn unter `.claude/skills/selvage/` und `.agents/skills/selvage/` im Wurzelverzeichnis des Git-Repositorys ab,
ohne Git neben dem Projekt; er gehoert eingecheckt. **Ein Update des Pakets ersetzt die Datei**, wenn
sein Text neuer ist: In der letzten Zeile, `Skill revision:`, steht dann eine hoehere Zahl. Der Build meldet das. Eigene
Aenderungen stehen danach nur noch in Git; eigene Anweisungen gehoeren deshalb in eine eigene Datei. `SelvageSkill=false`
schreibt und ersetzt nichts. Die Pakete enthalten ihn ab `1.0.1`; die bis `1.1.0` ersetzen eine vorhandene Datei nie.

## Selvage als Sprache

Die Regel steht in der Methode, in gewoehnlichem C#:

| Element | Bedeutung |
|---|---|
| `[Verify]` | Diese Methode wird bei jedem Build bewiesen |
| `Spec.Requires(bedingung)` | Vorbedingung ueber die Parameter sowie die Felder von `this` und von Parametern |
| `Spec.Ensures((T r) => bedingung)` | Nachbedingung ueber Parameter, Rueckgabewert und deren Felder nach dem Aufruf; mehrere sind erlaubt |
| `Spec.Ensures(() => bedingung)` | dasselbe fuer eine Methode ohne Rueckgabewert |
| `Spec.Throws<TException>(bedingung)` (ab `1.0.1`) | gilt die Bedingung vor dem Aufruf, muss die Methode genau diese Ausnahme aus `System` werfen; gilt keine, muss sie zurueckkehren ([ADR-12](docs/adr/ADR-12-exceptions-and-loops.md)) |
| `Spec.Always(bedingung)` (ab `1.5.0`) | einmal in einer privaten Methode einer versiegelten Klasse: was fuer die privaten Felder jedes Objekts gilt. Fuer jeden Konstruktor und jede Methode, die eines davon schreibt, wird bewiesen, dass es erhalten bleibt, auch ohne `[Verify]`; die anderen oeffentlichen Methoden gehen davon aus ([ADR-66](docs/adr/ADR-66-rules-of-a-class.md)) |
| `Spec.Invariant(() => bedingung)`, `Spec.Decreases(() => zahl)` (ab `1.0.1`) | am Anfang des Rumpfs einer `for`-, `while`- oder `do`-Schleife: was bei jeder Entscheidung ueber einen weiteren Durchlauf gilt, und eine Zahl, die dort nie negativ ist und mit jedem Durchlauf faellt. In einem `foreach` ueber ein Array, eine `List<T>` oder eine `IReadOnlyList<T>` nimmt die Bedingung die Zahl der durchlaufenen Eintraege, `Spec.Invariant((int passed) => summe <= 10L * passed)`, und `Spec.Decreases` ist nicht noetig ([ADR-80](docs/adr/ADR-80-foreach.md), noch nicht veroeffentlicht). Sie helfen dem Beweis und gehoeren nicht zum Vertrag |
| `Spec.Old(wert)` | nur in `Spec.Ensures`: die darin genannten Felder, wie sie vor dem Aufruf waren, zum Beispiel `Spec.Old(_balance)` |
| `[Verify, Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]` | `int Decide(int state, int action)` ist der Uebergang eines endlichen Ablaufs. `[Transition]` ergaenzt `[Verify]` nur; ohne `[Verify]` melden die Spec-Aufrufe `SEL1013` |
| `Spec.State((int s) => ...)`, `Spec.Step(ausdruck)` | gueltige Zustaende und der gewollte Uebergang. `Spec.State` wirkt wie eine Vorbedingung: ueber die uebrigen Zustaende ist nichts bewiesen. Der Startzustand muss gueltig sein (`SEL1014`), und `Spec.Step` darf aus einem gueltigen Zustand nicht in einen ausgeschlossenen fuehren (`SEL1015`) |

In einer Klausel erlaubt sind `+`, `-`, `*` und das Vorzeichen (mit und ohne `checked`), `/`, `%`, `&`, `|`, `^`, `~`, Vergleiche, `&&`, `||`, `!`, `?:`,
Parameter, Ergebnis, Felder, Literale, Konstanten, Enum-Werte und Umwandlungen, die die Zahl erhalten (`int` oder `uint`
nach `long`, `uint` nach `ulong`, kleinere Typen nach `int`), sowie zwischen Enum und Zahl. Objekte vergleicht sie mit `null` und mit `ReferenceEquals`. Strings darf sie mit `==`, `!=`, `string.Equals` und `string.IsNullOrEmpty`
vergleichen, nach ihrer `Length` fragen ([ADR-21](docs/adr/ADR-21-strings-by-content.md), [ADR-28](docs/adr/ADR-28-length-and-characters.md)) und mit `+`, `$"{a}: {b}"` und `string.Concat` zusammensetzen
([ADR-31](docs/adr/ADR-31-joined-texts.md); nicht in Version `1.1.0`). Bei einem `Nullable<T>` gibt es `HasValue`, `Value`, `GetValueOrDefault` und `a ?? 5` ([ADR-20](docs/adr/ADR-20-nullable-values.md)),
bei einem Array seine Laenge und Eintraege an festen Stellen (`r.Length`, `r[0]`, [ADR-29](docs/adr/ADR-29-new-arrays.md)), und mit `BigInteger` rechnet und vergleicht sie ohne Ueberlauf ([ADR-36](docs/adr/ADR-36-biginteger-values.md)).
Alles andere wird abgelehnt: andere Konstrukte, etwa Schiebeoperationen, mit `SEL1001`, jeder andere Aufruf mit `SEL1002` und nicht genannte Umwandlungen mit `SEL1006`, etwa
in einen kleineren Typ, von `byte` oder `ushort` nach `uint` oder `ulong` und von einem `char` eines Strings. Eine Klausel, die in C# eine Ausnahme wirft, etwa beim Teilen durch null, gilt als verletzt.

Eine Methode mit `[Verify]` hat hoechstens 16 Parameter (`this` zaehlt nicht mit; vor `1.5.0` fuenf). Eine statische Methode ueber Werte hat
mindestens einen (ein statischer Getter hat keinen; Version `1.1.0` lehnt ihn noch ab). Sie darf `private` sein, ihre Klasse auch.

**Fachliche Grenzwerte gehoeren als Literal in die Klausel.** Stehen Regel und Code auf derselben Konstanten, bleibt ein
Tippfehler in ihr bewiesen. Umgekehrt schuetzt `selvage approve`: es haelt den Wert fest, eine Aenderung ist `SEL4004`.

Attribute und Spec-Aufrufe sind bedingt uebersetzt: der Compiler prueft Namen und Typen, schreibt sie
aber nicht in die DLL. Die ausgelieferte Assembly verweist nicht auf `Selvage.Contracts`.

Eine bewiesene `[Verify]`-Methode erfuellt die Vorbedingungen der aufgerufenen Methoden derselben
Assembly, auch bei Aufrufen ueber unmarkierte Hilfsmethoden. Es gelten die Argumente und Feldwerte
zum Zeitpunkt des Aufrufs. Ein bestaetigter Verstoss ergibt `SEL2003`, ein offener Beweis `SEL3003`.
Aufrufer ohne `[Verify]` und Aufrufer aus anderen Assemblies muessen die Vorbedingungen selbst sicherstellen.

Was der Build meldet (an den Beispielen ausgefuehrt):

| Fall | Meldung |
|---|---|
| Code verletzt die Regel | `SEL2001` an der erreichten `return`-Zeile, mit benannten Eingaben, Istwert, verletzter Nachbedingung samt Fundstelle |
| Unzulaessiger zweiter Versand | `SEL2001 ... Input (state = 6, action = 4): the DLL returns 22, expected 6. ... Event sequence: start in state 0, ApproveB -> state 2, Send -> state 6, then Send: returns 22.` |
| Unzulaessiger Aufruf im Vertrag | `SEL1002` an der Stelle im Ausdruck |
| Statisches Feld oder andere Daten im Vertrag, die weder von einem Parameter, `this` oder dem Ergebnis aus erreichbar noch Konstante sind | `SEL1004` an der Stelle im Ausdruck |
| Nicht bewiesen, dass eine Eingabe die Vorbedingung erfuellt | `SEL1003` |
| Methode ausserhalb der Automatik, kein Gegenbeispiel gefunden | `SEL3001 Proof open: ...` mit den Klauseln, die nicht gezeigt werden konnten, je einem Pfad, auf dem sie offen sind, und der Zahl der probierten Eingaben |
| Klausel in einer Verzweigung, nach anderem Code oder in einer Methode ohne `[Verify]` | `SEL1012`, `SEL1013` an der Klausel |
| `Spec.Throws` nennt eine Ausnahme, die das Modell nicht unterscheidet | `SEL1016` am Typ |
| Regel als `Verify.For(...)` statt in der Methode geschrieben, sie wuerde nicht geprueft | `SEL1017` an `Verify.For` |
| Pflichtregel entfernt | `SEL4003`, wenn `selvage.required.json` sie nennt; `verify`, `accept` und `check` finden die Datei neben dem Projekt wie der Build |
| Kompilierte Beweisbibliothek eines Projekts mit `SelvageProofs` (`--proofs`), in der eine Definition hinter der Aussage eine andere ist, bei `accept` oder mit `--second-kernel` | `SEL4033` |
| Startzustand eines Ablaufs von `Spec.State` ausgeschlossen, oder ein Schritt in einen ausgeschlossenen Zustand | `SEL1014` an der Bedingung, `SEL1015` am Schritt |
| Freigegebener Vertrag geaendert | `SEL4004` mit den fehlenden und neuen Klauseln und der Angabe, ob der Vertrag schwaecher (mit Eingabe), staerker oder gleichwertig ist |
| Pruefung durch eine Eigenschaft abgeschaltet, in welcher Konfiguration auch immer | `SEL4020` |
| Eine bewiesene Regel, die niemand freigegeben hat, wenn der Build das verlangt (`SelvageRequireApproval=true`, `--require-approval`) | `SEL4034` |
| Code, der nur mit `DEBUG` kompiliert, in einem Build ohne `Optimize` | der Fehler des Compilers an seiner Zeile und `SEL4030` |
| Projekt baut kein `net11.0` | `SEL4021` |
| Optimierter Build ohne portable PDB, oder ein Werkzeug wie Fody schreibt die DLL nach dem Compiler neu, sodass nichts zeigt, aus welchen Quellen die DLL kompiliert wurde | `SEL4027` |
| Projekt nimmt seinen Compiler aus dem Paket `Microsoft.Net.Compilers.Toolset` statt aus dem .NET SDK | `SEL4027`; das Paket entfernen |
| DLL wurde mit einer anderen Fassung einer Bibliothek kompiliert, als die Regeln sie lesen, zum Beispiel weil ein Lauf von Hand eine Eigenschaft des Builds nicht wiederholt | `SEL4027` mit dem Namen der Bibliothek |
| Lauf von Hand mit einem anderen Signaturschluessel als der Build, wenn eine Bibliothek ihre internen Member nur einem der beiden zeigt | `SEL4027`; zum Beispiel `SignAssembly=true` wiederholen |
| Unbrauchbares Argument oder unbrauchbare Eigenschaft, zum Beispiel eine Zeitgrenze, die keine Zahl ist | `SEL4022` |
| Pruefer endete ohne Fehler, hat in diesem Lauf aber nichts bewiesen oder die freigegebenen Regeln nicht verglichen | `SEL4023` |
| Veroeffentlichen oder Packen einer DLL, deren Bytes die letzte Pruefung nicht bewiesen hat, auch die eines Projekts in `SelvageProject`, in jeder Konfiguration und auch mit `--no-build`; also auch `dotnet publish -c Debug` | `SEL4024` |
| DLL mit Maschinencode neben dem IL (ReadyToRun), bei der Pruefung oder mit `check --delivered` | `SEL4025` |

Ein fehlgeschlagener Build laesst seine DLL in `bin` und `obj` liegen. `dotnet publish --no-build` und
`dotnet pack --no-build` liefern eine Release-DLL nur aus, wenn sie Byte fuer Byte die zuletzt bewiesene ist;
ein neuer Beweislauf findet nicht statt. Das gilt auch, wenn ein anderes Projekt veroeffentlicht wird, das dieses
referenziert. Nicht abgedeckt sind `dotnet run --no-build`, ein anderes Projekt, das mit `--no-build` gebaut
wird und die DLL mitbringt oder sie in sein eigenes Paket legt, und die uebrigen Frameworks
eines Projekts, das auch `net11.0` baut (siehe [docs/soundness.md](docs/soundness.md)).

**Strukturvergleich im lokalen SDK.** In [Reconciliation](samples/Reconciliation) beschreibt
`Spec.Ensures((bool same) => same == Spec.SameValues(a, b));` den Vergleich zweier Bestellpositionen
einschliesslich ihrer gespeicherten Felder und `null`. Mit `Spec.SameValues(copy, Spec.Old(order))`
laesst sich eine Kopie mit dem Zustand vor dem Aufruf vergleichen. `SameLines` vergleicht mit derselben
Zeile zwei Arrays beliebiger Laenge; die Schleife ist bewiesen ([ADR-10](docs/adr/ADR-10-arrays-and-loops.md)). `Manifests` zeigt dasselbe fuer
`List<T>`: mit Index, mit `SequenceEqual` und dem uebergebenen Vergleicher, und mit `Spec.SameValuesInAnyOrder` in beliebiger Reihenfolge
([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md)). Das Sortieren wird nur zur Laufzeit getestet. [Grenzen und Bauanleitung](docs/structural-comparison.md).
Das veroeffentlichte Paket enthaelt diese Erweiterung ab `1.0.1`.

**Vier allgemeine Beweisverfahren.** Selvage waehlt nach Signatur und Rumpf, nie nach Namen:

| Verfahren | Fuer | Wie |
|---|---|---|
| `bool-cases` | nur `bool`-Parameter, `bool`-Rueckgabe | fuehrt die kompilierte Methode fuer jede Belegung aus; jeder Rumpf innerhalb des CIL-Modells |
| `transition-cases` | `[Transition]` | ein Hilfssatz je Paar aus Zustand und Aktion (hoechstens 64 x 64); jeder Rumpf innerhalb des CIL-Modells |
| `small-range` | statische Methoden auf Zahlen und `bool`, denen Typen und Vorbedingung hoechstens 256 Eingaben lassen, zum Beispiel `month >= 1 && month <= 12`; ohne Zugriff auf Objekte | fuehrt die kompilierte Methode im Kernel fuer jede Eingabe aus; Schleifen, Rekursion und Produkte sind hier erlaubt |
| `program` | alles andere: Zahlen und Enums als Parameter oder Ergebnis (auch fuer Enum-Werte ohne Namen), Instanzmethoden, Klassen, Verzweigungen, lokale Variablen, `switch`, Aufrufe innerhalb der Assembly, `new`, in der Methode erzeugte Lambdas | fuehrt die Methode mit allen erreichbaren Methoden symbolisch aus, ueber alle Objektzustaende und hoechstens 512 Pfade, wobei eine Verzweigung, deren Seiten nur Zahlen berechnen, einmal zaehlt ([ADR-59](docs/adr/ADR-59-branches-that-meet.md)); uebrig bleibt lineare Arithmetik ([ADR-05](docs/adr/ADR-05-objects-enums-lambdas.md)) |

Beispiele, alle ohne Lean-Datei im Projekt bewiesen: [samples/Discounts](samples/Discounts) (das Beispiel oben), [samples/Examples](samples/Examples)
(zehn Methoden), [samples/Objects](samples/Objects) (dreissig bewiesene Entscheidungen in Klassen, Records,
Lambdas, Collections und Zustandsautomaten; der Code darum herum ist nicht bewiesen), [samples/Enums](samples/Enums) (sechs Methoden), [samples/Programs](samples/Programs) (99 Methoden mit lokalen Variablen, Schleifen mit Invariante, vorzeichenlosen und schmalen Ganzzahlen, `switch`, Objekten, zusammengesetzten Strings, `Spec.Old`, Aufrufen, `new` und Lambdas),
[samples/Native](samples/Native) (die fuenf Beispiele aus Paket 2.1),
[samples/Payments](samples/Payments) (ein Zahlungseingang wird auf eine Liste offener Rechnungen verteilt; bewiesen sind
die drei Regeln ueber die Betraege, nicht der Code, der die Liste filtert, sortiert und durchlaeuft),
[samples/Invoice](samples/Invoice), [samples/Filing](samples/Filing), [samples/Starter](samples/Starter).

Zu jeder bewiesenen Methode gibt es eine Falsifizierung: unter `#if REFUTED` steht bei gleichem Vertrag ein
Rumpf mit einem Fehler. [samples/Refuted](samples/Refuted/Refuted.csproj) kompiliert die Dateien von Starter,
Native, Examples, Discounts, Objects, Enums, Payments, Programs und Reconciliation auf diese Weise; der Build muss fehlschlagen, mit einem Gegenbeispiel fuer
jede Methode. Invoice und Filing haben eigene fehlerhafte Varianten. Beide Richtungen prueft
`bash samples/Refuted/Acceptance/run.sh`.

Ausserhalb der Automatik (der Build meldet `SEL3001`): Schleifen und Rekursion ueber mehr als einen kleinen Bereich (ausser dem
Vergleich zweier Arrays oder Listen mit `Spec.SameValues` oder `Spec.SameValuesInAnyOrder` und Schleifen der markierten Methode mit
`Spec.Invariant` und `Spec.Decreases`, [ADR-12](docs/adr/ADR-12-exceptions-and-loops.md), die Eintraege von Arrays und Listen mit einem Index lesen, in Klauseln etwas ueber die bisherigen sagen (`xs.Take(i).All(x => x <= best)`, [ADR-79](docs/adr/ADR-79-entries-at-a-position.md) fuer `xs[r]`) und aendern koennen, was die Methode vor der Schleife selbst gemacht hat)
und Aussagen ueber ganze Ereignisfolgen (bewiesen wird jeder einzelne Uebergang). Ueber ein Produkt zweier Variablen, einen Quotienten und `&`, `|`, `^`
nutzt der Beweis eine feste Menge bewiesener Tatsachen, etwa Grenzen, die aus den Grenzen der Operanden folgen, und dass ein Quadrat nicht negativ ist. Was mehr braucht, bleibt offen, ebenso ein Pfad,
dessen Produkte in einem Schritt auf mehr als 25000 neue lineare Bedingungen fuehren.

Die Suche nach Gegenbeispielen laeuft auch fuer solche Methoden: ein gefundener Verstoss wird als `SEL2001`
gemeldet, sonst bleibt die Regel bei `SEL3001`. Scheitert die Suche selbst oder endet sie nicht innerhalb von
60 Sekunden, zum Beispiel in einer Schleife ohne obere Grenze, ist das Ergebnis `SEL4010`. Die Suche fuehrt die DLL aus. Eine
fuer arm64 gebaute DLL wird auch auf x64 durchsucht und umgekehrt, mit einem Hinweis im Ergebnis. Eine fuer 32 Bit
(`win-x86`, `linux-arm`) laesst sich nicht durchsuchen und ist ebenfalls `SEL4010`; dafuer `PlatformTarget` auf `AnyCPU` setzen.

## Freigabe

```bash
selvage approve --project <Projekt.csproj> --required selvage.required.json ...   # Pflichtregeln und ihre Vertraege festhalten
selvage accept  --project <Projekt.csproj> --required selvage.required.json ...   # zwei getrennte Frischlaeufe
```

`accept` prueft alles zweimal neu in getrennten Verzeichnissen, jeden Beweis auch mit einem zweiten Kernel ([ADR-11](docs/adr/ADR-11-second-kernel.md)); beide Laeufe muessen jede Regel
automatisch beweisen und dieselbe Aussage ueber dieselbe DLL nachweisen. `result.json` hat das
Schema [`selvage.result/7`](README.md#release). `run` im Kopf nennt den Lauf, der entschieden und die Datei geschrieben hat,
`run` einer Regel den ihres Nachweises. Nach `verify --rule` und nach `check` sind die beiden verschieden.

Solange keine Pflichtmenge festgehalten ist, sagt der Release-Build das: Ein entferntes `[Verify]` oder eine zusammen mit dem
Code geaenderte Regel faellt sonst nicht auf.

Debug und Release erzeugen fuer jede Regel die Beweisdatei neu. Passt ihr Hash zum Eintrag in `selvage.proofs.json` neben dem Projekt, entfaellt der Aufruf von Lean. Hat eine neue Methode oder Klasse nur die Nummern verschoben, unter denen die IL andere nennt, bleibt der Beweis ebenfalls gueltig, und Lean prueft nur kurz, dass er fuer die neuen Bytes gilt ([ADR-68](docs/adr/ADR-68-programs-without-tokens.md)). Hat sich seit der letzten Pruefung gar nichts geaendert, startet der Build die Pruefung nicht ([ADR-54](docs/adr/ADR-54-unchanged-builds.md)). Diese Datei mit einchecken und nie von Hand bearbeiten. Wer sie schreiben darf, kann passende Eintraege erfinden. Bei fremden Aenderungen mit `dotnet build -p:SelvageReuseProofs=false` alles neu beweisen und die Datei aktualisieren. Mit zweitem Kernel wird immer neu bewiesen. `selvage accept` liest und schreibt die Datei nie. Siehe [ADR-43](docs/adr/ADR-43-proof-digests.md).

`selvage catalog` schreibt die Pflichtmenge als Datei. `selvage verify --catalog <Datei> --contracts <Projekt.csproj>
--assembly <Name>=<gebaut.dll> ...` beweist das Projekt gegen diese Datei: Ein abweichender Vertrag, eine andere
Methode oder eine `[Verify]`-Methode, fuer die sie im Profil des Laufs keine Regel verlangt, blockiert. Ohne
`--contracts` gibt es keinen Quelltext, aus dem ein Beweis erzeugt werden kann.

## Wichtigste Einschraenkungen

- Was ausserhalb der vier Verfahren liegt, bleibt offen und blockiert den Build. Einen Schalter,
  der offene Beweise durchlaesst, gibt es nicht.
- Geprueft wird nur `net11.0` und nur optimierter Code ([ADR-02](docs/adr/ADR-02-cil-binding.md)): bei einem Build ohne `Optimize`, etwa Debug, die optimierte Form und nicht die DLL in `bin/Debug` ([ADR-41](docs/adr/ADR-41-every-build.md)).
- Das CIL-Modell umfasst Arithmetik, Bits, Schiebeoperationen und Umwandlungen aller Ganzzahltypen, Vergleiche, Spruenge, lokale Variablen, Objekte und
  Aufrufe innerhalb der Assembly. `Nullable<T>` von Ganzzahlen, `bool` und Enums gehoert dazu ([ADR-20](docs/adr/ADR-20-nullable-values.md)), ebenso `Count` und Eintraege einer Liste als Parameter oder Feld, auch hinter `IReadOnlyList<T>` und `IReadOnlyCollection<T>` ([ADR-61](docs/adr/ADR-61-lists-in-fields-and-interfaces.md), nicht in Version `1.1.1`), und als Ergebnis ([ADR-76](docs/adr/ADR-76-lists-as-a-result.md), nicht in Version `1.5.0`), die Frage nach einem Schluessel mit `Contains`, `ContainsKey`, `TryGetValue`, `GetValueOrDefault` und dem Indexer an Sets, Listen und Dictionaries ([ADR-62](docs/adr/ADR-62-questions-for-a-key.md), nicht in Version `1.1.1`), `Any` und `All` mit einer Bedingung ueber ein Array oder eine Liste ([ADR-63](docs/adr/ADR-63-any-and-all.md), nicht in Version `1.1.1`), in der Regel auch mehrere und ueber Parameter, Felder und das Ergebnis ([ADR-73](docs/adr/ADR-73-conditions-over-entries.md), nicht in Version `1.5.0`), `Any()` und `Count()` als Laenge, `Count` mit einer Bedingung in Code und Regel sowie `First` und `FirstOrDefault` mit einer Bedingung im Code ([ADR-74](docs/adr/ADR-74-searches.md), nicht in Version `1.5.0`), `Where` und `Select` mit `ToArray` oder `ToList` dahinter im Code ([ADR-75](docs/adr/ADR-75-queries.md), nicht in Version `1.5.0`), der Vergleich von Strings mit `==`, ihre `Length`, Zeichen an festen Stellen, `StartsWith` und `EndsWith` mit festem Text und `StringComparison.Ordinal` oder mit einem `char` ([ADR-60](docs/adr/ADR-60-starts-and-ends-of-strings.md), nicht in Version `1.1.1`), `ToString(CultureInfo.InvariantCulture)` eines `int` oder `long` und `ToString()` eines Enums ([ADR-64](docs/adr/ADR-64-numbers-and-enums-as-text.md), [ADR-71](docs/adr/ADR-71-text-of-a-long.md), nicht in Version `1.1.1`) und das Zusammensetzen mit `+` und Interpolation aus beliebig vielen und mit `string.Concat` aus zwei bis vier Strings ([ADR-21](docs/adr/ADR-21-strings-by-content.md), [ADR-28](docs/adr/ADR-28-length-and-characters.md), [ADR-31](docs/adr/ADR-31-joined-texts.md), [ADR-40](docs/adr/ADR-40-built-texts.md); nicht in Version `1.1.0`). `catch`, `finally` und `using` sind erfasst ([ADR-26](docs/adr/ADR-26-protected-regions.md)), auch `lock`, wobei die Regel nichts ueber andere Threads sagt ([ADR-27](docs/adr/ADR-27-lock.md)). Structs der Assembly gehoeren als Parameter, Ergebnis und lokale Variable dazu, solange sie niemand an Ort und Stelle aendert ([ADR-23](docs/adr/ADR-23-structs.md)). `BigInteger` ist mit Summen, Produkten, Vergleichen und Umwandlungen von und nach `int` und `long` erfasst ([ADR-36](docs/adr/ADR-36-biginteger-values.md)), `decimal` mit Konstanten, Vergleichen, `+`, `-` und Umwandlungen von `int` und `long` ([ADR-48](docs/adr/ADR-48-decimal-values.md)). Ausserhalb liegen andere Structs von .NET, generische Structs, Structs in Feldern und Arrays, solche mit explizitem oder erweitertem Layout, Interfaces, alles Weitere an Strings, Collections, Listen ausser Parametern und Feldern aus `int`, `long`, Enums darueber, `string` oder Klassen, Structs und Tupeln der Assembly, Arrays jenseits von [ADR-29](docs/adr/ADR-29-new-arrays.md) (etwa neue, deren Laenge keine Konstante ist, mit drei oder mehr Konstanten in einer Initialisierung oder aus Structs oder Gleitkommazahlen),
  `Func`-Parameter, Aufrufe in .NET ausser den Konstruktoren von `Exception` und der zwoelf Ausnahmen aus ADR-12 (auch als Basis einer eigenen Ausnahmeklasse, [ADR-26](docs/adr/ADR-26-protected-regions.md)), den Methoden aus [ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md) und [ADR-13](docs/adr/ADR-13-finite-traversal.md) und den Membern von `BigInteger` aus [ADR-36](docs/adr/ADR-36-biginteger-values.md) und von `decimal` aus [ADR-48](docs/adr/ADR-48-decimal-values.md), `is`, `as` und Umwandlungen mit etwas anderem als einer Klasse der Assembly ([ADR-18](docs/adr/ADR-18-classes-of-objects.md)), und auch mit einer solchen, ebenso `using`, wenn ein Wert eines Bibliothekstyps ausserhalb der Kernbibliothek von .NET an die Stelle eines anderen Typs kam ([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md)), der Vergleich zweier Records, statische Felder ausser `static readonly` mit einer Konstante ([ADR-22](docs/adr/ADR-22-constants-in-static-fields.md)) oder einem neuen Objekt, dessen Inhalt unbekannt bleibt ([ADR-30](docs/adr/ADR-30-objects-in-static-fields.md)), ein Ergebnis, das eine andere Ausnahme als die zwoelf aus [ADR-12](docs/adr/ADR-12-exceptions-and-loops.md) ist, Typen der Assembly, die .NET vielleicht nicht laden kann (ebenfalls ADR-30), Aufrufe nativer Methoden (`DllImport`) einer Bibliothek und in eine Bibliothek, die eine mit `SuppressGCTransition` hat ([ADR-14](docs/adr/ADR-14-lists-comparers-any-order.md)),
  Exception-Filter (`when`), die mehr als den Typ der Exception und lokale Werte benutzen ([ADR-37](docs/adr/ADR-37-exception-filters.md)), und Gleitkomma (vollstaendige Liste in [ADR-05](docs/adr/ADR-05-objects-enums-lambdas.md)), ebenso eine Methode mit einem Pfad aus ungueltigem Code, den kein Compiler schreibt.
- Ein Programm mit `foreach` ueber eine Liste und einer Abfrage, die mit `ToArray` oder `ToList` endet, wird abgelehnt: Das erzeugte Anhaengen gilt vorsorglich als Aenderung einer Liste ([ADR-80](docs/adr/ADR-80-foreach.md)).
- Ein vor einer Schleife erzeugtes Abfrageergebnis kann nicht durch die Schleife mitgefuehrt werden. Laesst eine Abfrage ein Objektfeld vor der Schleife unbekannt, kann die Regel offen bleiben ([ADR-12](docs/adr/ADR-12-exceptions-and-loops.md)).
- Ein Tupel mit zwei bis sieben Teilen darf Parameter, Ergebnis, lokale Variable oder Eintrag einer Liste sein; eine Klausel nennt seine Teile wie der Quelltext oder als `Item1`
  ([ADR-78](docs/adr/ADR-78-tuples.md)). Ausserhalb liegen ein Tupel, das an Ort und Stelle geaendert wird (`t.Item1 = 1`), eines mit `float` oder `double`, Arrays von Tupeln, `Equals` und die anderen Methoden
  von `ValueTuple`. Eine Schleife ueber eine Liste von Tupeln wird bewiesen, wenn eine Klausel der Regel mit `All`, `Any` oder `Count` etwas ueber ihre Eintraege sagt oder einen an einer Position nennt (`xs[r].N`), auch `foreach` mit `Spec.Invariant`.
- Ein Parameter darf ein `IEnumerable<T>` sein, das `Any` und `All` befragen, oder ein `ImmutableArray<T>` mit `Length`, `IsEmpty`, `IsDefault`, `IsDefaultOrEmpty`, `==` und Eintraegen; das von `default` wirft wie in .NET.
  Eintraege davon und von Listen duerfen Klassen, auch offene, Structs und Tupel der Assembly sein. Hinter `IEnumerable<T>` nimmt der Beweis eine endliche Folge an, die jedes Mal dieselbe ist; eine Klasse der Assembly, die eine ist, wird abgelehnt.
  Ausserhalb liegen Arrays von Structs, Strings in einer Bedingung der Methode, das Erzeugen eines `ImmutableArray<T>` und beide als Ergebnis ([ADR-77](docs/adr/ADR-77-more-sequences-and-entries.md)).
- Ein Beweis ueber ein Objekt gilt fuer alle Werte seiner Felder, auch fuer solche, die der Konstruktor ablehnt, fuer
  `null` und fuer zwei Parameter, die dasselbe Objekt sind. Ein Feld, das keine Klausel nennt, darf sich aendern. Eine
  Regel an einer virtuellen Methode gilt fuer ihren eigenen Rumpf, nicht fuer Ueberschreibungen.
- Eine Regel wird nur mit einem Beweis freigegeben, dass ihre Vorbedingung erfuellbar ist. Die Eingabe dafuer kommt aus einer Suche; `SEL1003` beweist daher nicht, dass sich die Vorbedingung widerspricht.
- Die Suche nach Gegenbeispielen fuehrt die DLL in einem Kindprozess aus: jede `[Verify]`-Methode, auch ausserhalb
  der Automatik, in der Regel bis zu 4096-mal mit Eingaben, die ihre Vorbedingung zulaesst, und bis zu 4096-mal mit den Konstanten des Codes, samt allem, was sie
  aufruft. Fremde Assemblies nur in einer isolierten Umgebung pruefen (`eng/docker/`).

## Selvage an sich selbst

Selvage nutzt das veroeffentlichte `Selvage.Build` `1.1.2` fuer den eigenen Code: Ein Release-Build des Befehls beweist 212 Regeln ueber
seine Entscheidungen, etwa Exitcodes, Freigabebedingung und die Typregeln der Vertraege. In der CI beweist das Paket des Commits dieselben Regeln noch einmal
und muss einen eingebauten Fehler widerlegen. Die meisten Methoden liegen ausserhalb dessen, was Selvage beweisen kann, darunter alles, was LINQ nutzt oder
Roslyn aufruft, und damit die Teile, die die DLL lesen und die Beweise schreiben.
Was erfasst ist und was nicht, steht in [ADR-16](docs/adr/ADR-16-self-verification.md).

## Aufbau

| Pfad | Inhalt |
|---|---|
| `src/Selvage.Contracts` | `[Verify]`, `[Transition]` und die Spec-Aufrufe |
| `src/Selvage.Frontend` | Bindet Vertraege (IR v1), erzeugt Lean-Solltypen und die Beweise |
| `src/Selvage.Analyzers` | Meldet ungueltige Vertraege beim Tippen, an der Stelle im Ausdruck |
| `src/Selvage.CodeFixes` | Bietet im Editor die Korrektur an, wo es nur eine gibt |
| `src/Selvage.Backend.Lean` | Liest den Methodenrumpf aus der DLL, ruft Lean auf und dekodiert dessen Ausgabe |
| `src/Selvage.Evidence` | Nachweisformat, Soll-Ist-Abgleich und Freigabeentscheidung |
| `src/Selvage.Cli` | `selvage setup / init / verify / accept / approve / check / catalog / status / candidates / method / bind / result / guide / explain / mcp / emit-lean / doctor / inspect` |
| `pack/Selvage.Build` | Das Paket fuer jedes Projekt: Attribute, Analyzer, CLI, Build-Ziele und Lean-Bibliothek |
| `pack/Selvage.Sdk` | Derselbe Inhalt als MSBuild-SDK (`<Project Sdk="Selvage.Sdk" />`); die Beispiele nutzen es |
| `src/Selvage.Cli` als Paket | `Selvage`: .NET-Tool und Projektvorlage |
| `pack/Selvage.Templates` | Projektvorlage: `dotnet new selvage -n MeinProjekt` |
| `eng/release`, `eng/docker` | Bauen und Ausprobieren der Pakete; Kompilierungscontainer |
| `proofs/` | Lean-Bibliothek `Selvage` (allgemeine Hilfssaetze und Taktiken); keine Beweise einzelner Methoden |
| `samples/` | Beispielprojekte: Discounts, Starter, Examples, Objects, Enums, Programs, Payments, Reconciliation, Native, Refuted (deren fehlerhafte Varianten), Invoice, Filing |
| `tests/` | Komponenten- und End-to-End-Tests; Abnahmeskripte liegen unter `samples/*/Acceptance` |

Einstieg: [docs/quickstart.md](docs/quickstart.md). Was mit welcher Version kam und warum: [Change Log (PDF, englisch)](docs/datasheet/Selvage-Changelog-EN.pdf).

Ein falscher Beweis oder eine Schwachstelle gefunden? Bitte vertraulich melden: [SECURITY.md](SECURITY.md) (englisch).

## Lizenz

MIT, siehe [LICENSE](LICENSE): frei nutzbar, veraenderbar und weitergebbar, auch kommerziell. Lean ist ein eigenes Projekt mit eigener Lizenz (Apache 2.0).
