using System.Reflection;
using System.Text.Json;
using Sizzle.Filing;
using Sizzle.Filing.Encoding;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sizzle.Filing.Tests;

/// <summary>Zugriff auf den Korpus und die Sollwerte des Python-Referenzmodells.</summary>
internal static class Reference
{
    public static readonly string[] ActionNames = ["approve_A", "approve_B", "edit", "cancel", "send", "send_other"];

    public static string Data(string name) => Path.Combine(AppContext.BaseDirectory, "Data", name);

    public static JsonElement Corpus { get; } = JsonDocument.Parse(File.ReadAllText(Data("edges.json"))).RootElement;

    public static JsonElement Expected { get; } = JsonDocument.Parse(File.ReadAllText(Data("expected.json"))).RootElement;

    public static IEnumerable<(int State, int Action, int Output)> Edges()
        => Corpus.GetProperty("edges").EnumerateArray()
            .Select(e => (e.GetProperty("state").GetInt32(), e.GetProperty("action").GetInt32(), e.GetProperty("output").GetInt32()));

    public static IEnumerable<(int State, int Action)> Invalid()
        => Corpus.GetProperty("invalid").EnumerateArray()
            .Select(e => (e.GetProperty("state").GetInt32(), e.GetProperty("action").GetInt32()));
}

/// <summary>LS-35: Jede Kante und jede ungueltige Eingabe des Referenzkorpus gegen die kompilierte Methode.</summary>
[TestClass]
public sealed class CorpusTests
{
    [TestMethod]
    public void CorpusHasThePlannedSize()
    {
        Assert.AreEqual(60, Reference.Edges().Count());
        Assert.AreEqual(76, Reference.Invalid().Count());
        Assert.AreEqual(10, Reference.Expected.GetProperty("states").GetInt32());
        Assert.AreEqual(2, Reference.Expected.GetProperty("sendEdges").GetInt32());
        Assert.AreEqual(18, Reference.Expected.GetProperty("rejectedSends").GetInt32());
        Assert.AreEqual(6, Reference.Expected.GetProperty("variantsDetected").GetInt32());
        Assert.AreEqual(0, Reference.Expected.GetProperty("problems").GetArrayLength());
    }

    [TestMethod]
    public void EveryEdgeMatchesTheCompiledMethod()
    {
        foreach (var (state, action, output) in Reference.Edges())
        {
            Assert.AreEqual(output, global::Filing.Core.Decide(state, action), $"Decide({state}, {action})");
        }
    }

    [TestMethod]
    public void EveryInvalidInputYieldsTheErrorValue()
    {
        foreach (var (state, action) in Reference.Invalid())
        {
            Assert.AreEqual(-1, global::Filing.Core.Decide(state, action), $"Decide({state}, {action})");
        }
    }
}

/// <summary>LS-36: Kodierung, Dekodierung und die typisierte Huelle.</summary>
[TestClass]
public sealed class EdgeTests
{
    private static IEnumerable<FilingState> AllStates()
        => from version in new[] { 1, 2 }
           from approved in new[] { false, true }
           from phase in Enum.GetValues<FilingPhase>()
           let state = new FilingState(version, approved, phase)
           where FilingCodec.IsValid(state)
           select state;

    /// <summary>Das Fachmodell, unabhaengig von der Ganzzahlfunktion in C# formuliert.</summary>
    private static FilingDecision Model(FilingState s, FilingAction a)
    {
        if (s.Phase != FilingPhase.Open)
        {
            return new(s, 0);
        }

        return a switch
        {
            FilingAction.ApproveB => new(s with { Approved = true }, 0),
            FilingAction.Edit when s.Version == 1 => new(new FilingState(2, false, FilingPhase.Open), 0),
            FilingAction.Cancel => new(s with { Phase = FilingPhase.Cancelled }, 0),
            FilingAction.Send when s.Approved => new(s with { Phase = FilingPhase.Sent }, s.Version),
            _ => new(s, 0),
        };
    }

    [TestMethod]
    public void ThereAreExactlyTenValidStates()
    {
        var codes = AllStates().Select(FilingCodec.Encode).Order().ToArray();
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 6, 7, 8, 9, 10, 11 }, codes);
    }

    [TestMethod]
    public void StateRoundtrip()
    {
        foreach (var state in AllStates())
        {
            Assert.IsTrue(FilingCodec.TryDecodeState(FilingCodec.Encode(state), out var back));
            Assert.AreEqual(state, back);
        }
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(12)]
    [DataRow(int.MinValue)]
    [DataRow(int.MaxValue)]
    public void InvalidStateCodesAreRejected(int code)
        => Assert.IsFalse(FilingCodec.TryDecodeState(code, out _));

    [TestMethod]
    [DataRow(-1)]
    [DataRow(4)]
    [DataRow(16)]
    [DataRow(18)]
    [DataRow(23)]
    [DataRow(38)]
    [DataRow(54)]
    [DataRow(int.MaxValue)]
    public void InvalidOutputsAreRejected(int output)
        => Assert.IsFalse(FilingCodec.TryDecodeOutput(output, out _));

    [TestMethod]
    public void InvalidStatesCannotBeEncoded()
    {
        Assert.ThrowsExactly<ArgumentException>(() => FilingCodec.Encode(new FilingState(1, false, FilingPhase.Sent)));
        Assert.ThrowsExactly<ArgumentException>(() => FilingCodec.Encode(new FilingState(3, false, FilingPhase.Open)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => FilingCodec.Encode((FilingAction)6));
    }

    [TestMethod]
    public void KernelAgreesWithTheModelOnAllSixtyEdges()
    {
        int edges = 0, emissions = 0;
        foreach (var state in AllStates())
        {
            foreach (var action in Enum.GetValues<FilingAction>())
            {
                var decision = FilingKernel.Decide(state, action);
                Assert.AreEqual(Model(state, action), decision, $"{state} / {action}");
                edges++;
                emissions += decision.Emits ? 1 : 0;
            }
        }

        Assert.AreEqual(60, edges);
        Assert.AreEqual(2, emissions);
    }

    [TestMethod]
    public void KernelRefusesStatesOutsideTheModel()
        => Assert.ThrowsExactly<ArgumentException>(() => FilingKernel.Decide(new FilingState(2, false, FilingPhase.Sent), FilingAction.Send));
}

/// <summary>
/// LS-39 als Laufzeitgegenprobe: Die kompilierte Methode stimmt auf einem Gitter um den gueltigen
/// Bereich und an den Raendern von Int32 mit der Ganzzahlfunktion des Lean-Modells ueberein. Der
/// Lean-Satz <c>FilingCil.Decide.implements</c> deckt alle Eingaben ab; dieser Test ist nur eine
/// unabhaengige Stichprobe auf der laufenden Runtime.
/// </summary>
[TestClass]
public sealed class RefinementTests
{
    /// <summary>Abschrift von <c>Filing.decideInt</c> aus proofs/Filing/Encoding.lean.</summary>
    private static long DecideInt(long state, long action)
    {
        if (state < 0 || state > 11 || action < 0 || action > 5)
        {
            return -1;
        }

        if (state == 4 || state == 5)
        {
            return -1;
        }

        if (state >= 4)
        {
            return state;
        }

        return action switch
        {
            1 => state < 2 ? state + 2 : state,
            2 => state == 0 || state == 2 ? 1 : state,
            3 => state + 8,
            4 => state >= 2 ? state + 4 + 16 * (state - 1) : state,
            _ => state,
        };
    }

    [TestMethod]
    public void GridAroundTheValidRange()
    {
        for (int state = -70; state <= 70; state++)
        {
            for (int action = -70; action <= 70; action++)
            {
                Assert.AreEqual(DecideInt(state, action), global::Filing.Core.Decide(state, action), $"Decide({state}, {action})");
            }
        }
    }

    [TestMethod]
    public void Int32Boundaries()
    {
        int[] edge = [int.MinValue, int.MinValue + 1, -1, 0, 1, 5, 6, 11, 12, int.MaxValue - 1, int.MaxValue];
        foreach (int state in edge)
        {
            foreach (int action in edge)
            {
                Assert.AreEqual(DecideInt(state, action), global::Filing.Core.Decide(state, action), $"Decide({state}, {action})");
            }
        }
    }
}

/// <summary>
/// LS-34: Jede der sechs Fehlervarianten wird aus derselben Quelldatei mit dem jeweiligen
/// Uebersetzungssymbol gebaut. Die kuerzeste Ereignisfolge des Referenzmodells muss an ihrem
/// letzten Schritt vom Korpus abweichen.
/// </summary>
[TestClass]
public sealed class VariantTests
{
    private static Func<int, int, int> Compile(string? variant)
    {
        var options = CSharpParseOptions.Default.WithPreprocessorSymbols(variant is null ? Array.Empty<string>() : new[] { "MUTANT_" + variant });
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Reference.Data("Decide.cs")), options);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "netstandard.dll")
            .Select(p => MetadataReference.CreateFromFile(p))
            // Die Quelldatei traegt ihre Regel als [Verify] und Spec-Aufrufe aus Sizzle.Contracts.
            .Append(MetadataReference.CreateFromFile(typeof(Sizzle.VerifyAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create(
            "Filing.Variant." + (variant ?? "Base"),
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var method = Assembly.Load(image.ToArray()).GetType("Filing.Core")!.GetMethod("Decide")!;
        return method.CreateDelegate<Func<int, int, int>>();
    }

    private static Dictionary<(int, int), int> CorpusMap() => Reference.Edges().ToDictionary(e => (e.State, e.Action), e => e.Output);

    [TestMethod]
    public void TheUnmodifiedSourceMatchesTheCorpus()
    {
        var decide = Compile(null);
        foreach (var (state, action, output) in Reference.Edges())
        {
            Assert.AreEqual(output, decide(state, action));
        }
    }

    [TestMethod]
    [DataRow("M1")]
    [DataRow("M2")]
    [DataRow("M3")]
    [DataRow("M4")]
    [DataRow("M5")]
    [DataRow("M6")]
    public void VariantDeviatesOnItsShortestSequence(string variant)
    {
        var decide = Compile(variant);
        var corpus = CorpusMap();
        var entry = Reference.Expected.GetProperty("variants").GetProperty(variant);
        foreach (var rule in entry.GetProperty("planned").EnumerateArray())
        {
            var sequence = entry.GetProperty("shortest").GetProperty(rule.GetString()!).EnumerateArray()
                .Select(a => Array.IndexOf(Reference.ActionNames, a.GetString())).ToArray();

            // Die Folge wird auf der Variante ausgefuehrt; verglichen wird jeder Schritt mit dem Korpus.
            int state = 0;
            bool deviated = false;
            foreach (int action in sequence)
            {
                int output = decide(state, action);
                Assert.AreNotEqual(-1, output, $"{variant}: Fehlerwert in ({state}, {action})");
                if (output != corpus[(state, action)])
                {
                    deviated = true;
                    break;
                }

                state = output & 15;
            }

            Assert.IsTrue(deviated, $"{variant} weicht auf der Folge fuer {rule} nicht vom Korpus ab.");
        }
    }

    [TestMethod]
    [DataRow("M1")]
    [DataRow("M2")]
    [DataRow("M3")]
    [DataRow("M4")]
    [DataRow("M5")]
    [DataRow("M6")]
    public void VariantKeepsTheErrorValueForInvalidInputs(string variant)
    {
        var decide = Compile(variant);
        foreach (var (state, action) in Reference.Invalid())
        {
            Assert.AreEqual(-1, decide(state, action));
        }
    }
}
