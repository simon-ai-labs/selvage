namespace Selvage.Tests;

/// <summary>What is said about branches and checks of a proven method: which places are asked about and which of the answers are reported.</summary>
[TestClass]
public sealed class HintsTests
{
    private static ProgramInstruction Core(int offset, CilOp op, long operand = 0) => new(offset, ProgramOp.Core, op, operand, [], offset + 1);
    private static ProgramInstruction Other(int offset, ProgramOp op, params int[] targets) => new(offset, op, default, 0, targets, offset + 1);
    private static ProgramMethod Method(params ProgramInstruction[] code) => new(1, 1, true, false, [ProgramKind.Int32], ProgramKind.Int32, 0, [], [], new ProgramCode(8, code), "M");

    /// <summary>if (a) { if (b) return; return; } throw; the nested branch is at 4.</summary>
    private static readonly ProgramMethod Nested = Method(
        Core(0, CilOp.Ldarg), Core(1, CilOp.Brfalse, 8), Core(2, CilOp.Ldarg), Core(3, CilOp.Brtrue, 6),
        Core(4, CilOp.Ldarg), Core(5, CilOp.Ret), Core(6, CilOp.Ldarg), Core(7, CilOp.Ret), Other(8, ProgramOp.Ldnull), Other(9, ProgramOp.Throw));

    private static Hints.Block Place(int offset, bool whole = true, int? line = null) => new(offset, new SourcePlace("a.cs", line ?? offset, 1, ""), whole);

    [TestMethod]
    public void OnlyBranchesThatReturnAreAskedAbout()
    {
        CollectionAssert.AreEqual(new[] { 2, 4, 6 }, Hints.Branches(Nested).ToList(), "A guard that throws is unreachable in every proven method.");
        var chosen = Method(Core(0, CilOp.Ldarg), Other(1, ProgramOp.Switch, 4, 4), Core(2, CilOp.Ldarg), Core(3, CilOp.Ret), Core(4, CilOp.Ldarg), Core(5, CilOp.Ret));
        CollectionAssert.AreEqual(new[] { 2, 4 }, Hints.Branches(chosen).ToList());
        Assert.IsEmpty(Hints.Branches(Method(Core(0, CilOp.Ldarg), Core(1, CilOp.Br, 2), Core(2, CilOp.Ret))));
    }

    [TestMethod]
    public void WhatFollowsFromAnUnreachedBranchIsNotRepeated()
    {
        CollectionAssert.AreEqual(new[] { 2 }, Hints.Outermost(Nested, [2, 4, 6]).ToList());
        CollectionAssert.AreEqual(new[] { 6 }, Hints.Outermost(Nested, [6]).ToList());
    }

    [TestMethod]
    public void MessageNamesThePlaceAndTheReason()
    {
        var hints = Hints.Of(Nested, [6], o => Place(o, whole: false), restricted: true);
        Assert.AreEqual(new Hint("SEL5001", new SourcePlace("a.cs", 6, 1, ""), "One branch of this statement is never taken under Spec.Requires."), hints.Single());
        Assert.AreEqual("This statement is never reached for any input.", Hints.Of(Nested, [6], o => Place(o), restricted: false).Single().Text);
        Assert.IsEmpty(Hints.Of(Nested, [6], _ => null, restricted: true), "Without a place there is nothing to point at.");
        Assert.IsEmpty(Hints.Of(Nested, [], o => Place(o), restricted: true));
    }

    [TestMethod]
    public void CheckedOperationsAreNamedOnceForTheMethod()
    {
        var method = Method(Core(0, CilOp.Ldarg), Core(1, CilOp.AddOvf), Core(2, CilOp.Add), Core(3, CilOp.MulOvf), Other(4, ProgramOp.ConvOvf), Core(5, CilOp.Ret));
        CollectionAssert.AreEqual(new[] { 1, 3, 4 }, Hints.Checked(method).ToList());
        var hint = Hints.Of(method, [], o => Place(o, line: o == 4 ? 9 : 7), restricted: true).Single();
        Assert.AreEqual("SEL5002", hint.Code);
        Assert.AreEqual(7, hint.Place.Line);
        StringAssert.EndsWith(hint.Text, "Lines: 7, 9.");
    }

    [TestMethod]
    public void HintIsShownWithoutInfluenceOnTheRelease()
    {
        var rule = new RuleResult { Rule = "R", Status = ResultStatus.Proven, Code = "SEL0000", Reason = "r", Hints = [new Hint("SEL5001", new SourcePlace("a.cs", 3, 1, ""), "Never.")] };
        var text = Reports.Console(new ResultDocument { Schema = ResultDocument.SchemaId, CatalogVersion = "c", Profile = "p", Released = true, Results = [rule] });
        StringAssert.Contains(text, "Hint SEL5001: a.cs:3: Never.");
        StringAssert.Contains(text, "Release: yes.");
    }

    [TestMethod]
    public void WithoutAPdbThereAreNoPlaces()
    {
        using var image = new AssemblyImage(TestAssemblies.Compile("Alone", "public static class T { public static int M() => 1; }"));
        Assert.IsNull(Hints.Places(image, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), 0x06000001)(0));
    }

    /// <summary>A hint after a refutation does without the PDB. The search ended with the exception of .NET.</summary>
    [TestMethod] // issue 480
    public void WithADamagedPdbThereAreNoPlaces()
    {
        var compilation = CSharpCompilation.Create("Sunk", [CSharpSyntaxTree.ParseText("public static class T { public static int M() => 1; }", path: "T.cs", encoding: Encoding.UTF8)], TestAssemblies.Runtime,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        Assert.IsTrue(compilation.Emit(stream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded, pdbFilePath: "Sunk.pdb")).Success);

        string? File(byte[] bytes)
        {
            using var image = new AssemblyImage(bytes);
            return Hints.Places(image, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), 0x06000001)(0)?.Place.File;
        }

        Assert.AreEqual("T.cs", File(stream.ToArray()), "Neighbouring case, the DLL of the compiler.");
        Assert.IsNull(File(TestAssemblies.WithDamagedPdbEntry(stream.ToArray())));
    }

    private const string Hull = "import Selvage.Program\nnamespace SelvageGenerated.R\nset_option maxHeartbeats 1000000 in\ntheorem required : x := by\n  sel_program 9\n";

    [TestMethod]
    public void QuestionsNameTheInputsAndEveryBlock()
    {
        var text = Hints.Questions(Hull, "R", 7, [2, 5], 9, cases: false, [["1", "true"], ["-3", "false"]]);
        StringAssert.Contains(text, "\nsel_never 7 9 \"1 true;-3 false\" [2, 5]\nend SelvageGenerated.R\n");
        StringAssert.Contains(text, "#print axioms SelvageGenerated.R.unreached5\n");
        StringAssert.EndsWith(text, LeanRunner.Asking(Hints.Theorem("R", 2), Hints.Statement("R", 7, 2)) + LeanRunner.Asking(Hints.Theorem("R", 5), Hints.Statement("R", 7, 5)));
        Assert.IsFalse(text.Contains("theorem required", StringComparison.Ordinal), "The proof of the rule is not made again.");
        Assert.IsFalse(text.Contains("set_option", StringComparison.Ordinal), "The limit belongs to the proof.");
        StringAssert.Contains(Hints.Questions(Hull, "R", 7, [2], 9, cases: true, []), "\nsel_never 7 9 \"\" cases [2]\n");
    }

    // issue 461
    [TestMethod]
    public void QuestionsOfSeveralRulesImportOnceAndStayWhole()
    {
        var first = Hints.Questions(Hull, "R", 7, [2], 9, cases: false, []);
        var second = Hints.Questions("-- A comment.\nimport Selvage.Program\nimport Selvage.Program.Threads\n" + Hull[Hull.IndexOf("namespace", StringComparison.Ordinal)..].Replace("SelvageGenerated.R", "SelvageGenerated.S", StringComparison.Ordinal), "S", 7, [5], 9, cases: false, []);
        const string import = "import Selvage.Program\n", further = "import Selvage.Program.Threads\n";

        Assert.AreEqual(import + further + first[import.Length..] + "\n" + second.Replace(import, "", StringComparison.Ordinal).Replace(further, "", StringComparison.Ordinal), Hints.Together([first, second]));
        Assert.AreEqual(first, Hints.Together([first]));
    }

    private static readonly byte[] Subject = TestAssemblies.Compile("Asked", """
        public enum Level : byte { Low, High }
        public class Asked
        {
            public static int? Number(uint a, bool b) => a > 3u ? 1 : b ? 2 : null;
            public static Level? Named(Level a) => a == Level.Low ? null : Level.High;
            public static Asked Made(long a) => a > 3L ? new Asked() : null;
            public static void Nothing(sbyte a) { }
            public static int? Optional(int? a, bool b) => a.HasValue ? 1 : b ? 2 : null;
            public static Asked Same(Asked a) => a;
            public int? OfAnObject(uint a, bool b) => a > 3u ? 1 : b ? 2 : null;
            public int Size;
            public int OfAField(int[] a) => a.Length > 1 ? Size : a[0];
        }
        public static class Held
        {
            private static readonly Asked Default = new Asked();
            private static int One(int a) => 1;
            public static int? WithAnObject(uint a, bool b) => Default is null ? null : a > 3u ? 1 : 2;
            public static int? CallsWithAnObject(uint a, bool b) => WithAnObject(a, b);
            public static int? WithNoEntries(uint a, bool b) => System.Array.Empty<int>() is null ? null : a > 3u ? 1 : 2;
            public static int? WithADelegate(uint a, bool b) { System.Func<int, int> one = One; return a > 3u ? one(3) : 2; }
        }
        """);

    /// <summary>What <see cref="Hints.Inputs"/> gives of the inputs that the search tries for the method, without those where the number at <paramref name="number"/> is below 3.</summary>
    private static (IReadOnlyList<IReadOnlyList<string>> Given, IReadOnlyList<ObjectProber.Candidate> Tried) Asked(string name, bool instance, IrSlot result, int number, params IrSlot[] parameters)
    {
        var (_, program, tried) = Searched(name, instance, result, number, parameters);
        return (Hints.Inputs(program, tried.Select(t => t.Input.Arguments).ToList()), tried);
    }

    /// <summary>What <see cref="Hints.Starts"/> gives of the same inputs.</summary>
    private static (IReadOnlyList<string> Given, IReadOnlyList<ObjectProber.Candidate> Tried) Started(string name, bool instance, IrSlot result, int number, params IrSlot[] parameters)
    {
        var (rule, program, tried) = Searched(name, instance, result, number, parameters);
        return (Hints.Starts(rule, program, tried.Select(t => t.Input).ToList()), tried);
    }

    private static (IrRule Rule, ProgramImage Program, IReadOnlyList<ObjectProber.Candidate> Tried) Searched(string name, bool instance, IrSlot result, int number, IrSlot[] parameters)
    {
        using var pe = new PEReader(new MemoryStream(Subject));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == name));
        var program = ProgramExtractor.Extract(Subject, token, [], texts: IrText.Number).Image!;
        var target = new IrTarget("Asked", "Asked", name, instance, parameters, result);
        var type = number < 0 ? default : target.Arguments[number].Scalar!.Value;
        var requires = number < 0 ? null : IrExpr.Binary(IrOp.Ge, IrType.Bool, false, IrExpr.Param(0, type), IrExpr.Const(type, "3"));
        var observed = number < 0 ? Array.Empty<IrObservation>() : [IrObservation.Value(new IrPlace(number, [], true), type)];
        var rule = new IrRule("R", target, requires, IrExpr.Bool(true), observed);
        var tried = ObjectProber.Candidates(rule, program, target.Arguments.Select((_, i) => "a" + i).ToList());
        Assert.IsNotEmpty(tried);
        return (rule, program, tried);
    }

    [TestMethod]
    public void MethodOnNumbersGivesItsInputsWhateverItReturns()
    {
        var optional = IrSlot.Class("System.Nullable`1<System.Int32>");
        var (given, tried) = Asked("Number", false, optional, 0, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool));
        Assert.HasCount(tried.Count, given);
        Assert.IsTrue(given.All(i => i.Count == 2 && uint.Parse(i[0], CultureInfo.InvariantCulture) >= 3 && i[1] is "true" or "false"), "Only inputs that the precondition admits.");
        StringAssert.Contains(Hints.Questions(Hull, "R", 7, [2], 9, cases: false, given), "4294967295 true");

        Assert.IsNotEmpty(Asked("Named", false, IrSlot.Class("System.Nullable`1<System.Byte>"), 0, IrSlot.Of(IrNumber.Byte)).Given);
        Assert.IsNotEmpty(Asked("Made", false, IrSlot.Class("Asked"), 0, IrSlot.Of(IrType.Int64)).Given);
        Assert.IsNotEmpty(Asked("Nothing", false, IrSlot.Void, 0, IrSlot.Of(IrNumber.SByte)).Given);
    }

    [TestMethod]
    public void MethodThatTakesAReferenceGivesNoInputs()
    {
        var optional = IrSlot.Class("System.Nullable`1<System.Int32>");
        var (given, tried) = Asked("Optional", false, optional, -1, optional, IrSlot.Of(IrType.Bool));
        Assert.IsEmpty(given);
        Assert.IsTrue(tried.Any(t => t.Input.Objects.Count == 0), "Not even where null leaves no object: the prover reads no null.");
        Assert.IsEmpty(Asked("OfAnObject", true, optional, 1, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool)).Given, "The object itself is the first argument.");
        Assert.IsEmpty(Asked("Same", false, IrSlot.Class("Asked"), -1, IrSlot.Class("Asked")).Given);
    }

    // issue 166
    [TestMethod]
    public void MethodThatTakesAReferenceGivesStartsWithTheObjects()
    {
        var optional = IrSlot.Class("System.Nullable`1<System.Int32>");
        var (given, tried) = Started("Optional", false, optional, -1, optional, IrSlot.Of(IrType.Bool));
        Assert.IsTrue(given.All(s => s.StartsWith("⟨[.ref ", StringComparison.Ordinal) && s.EndsWith('⟩')), given[0]);
        Assert.IsTrue(given.Any(s => s.StartsWith("⟨[.ref none, .num (.i32 1)],", StringComparison.Ordinal)), "null and true");
        Assert.IsTrue(given.Any(s => s.StartsWith("⟨[.ref (some 0), .num (.i32 0)],", StringComparison.Ordinal)), "a value and false");
        Assert.HasCount(Math.Min(tried.Count, 64), given);

        // The object is the first argument, with its field; the array lies behind it and holds its entries.
        given = Started("OfAField", true, IrSlot.Of(IrType.Int32), -1, IrSlot.Array(IrSlot.Of(IrType.Int32))).Given;
        Assert.IsTrue(given.Any(s => s.StartsWith("⟨[.ref (some 0), .ref (some 1)],\n    [(0x", StringComparison.Ordinal) && s.Contains("[(false, .int32, [.num (.i32 (", StringComparison.Ordinal)), string.Join("\n", given));
        Assert.IsTrue(given.Any(s => s.Contains(", .num (.i32 (1)))])]", StringComparison.Ordinal)), "Size = 1");
        Assert.IsTrue(Started("Same", false, IrSlot.Class("Asked"), -1, IrSlot.Class("Asked")).Given.Any(s => s.StartsWith("⟨[.ref none],", StringComparison.Ordinal)));
    }

    // issue 166
    [TestMethod]
    public void StaticObjectIsPartOfTheStart()
    {
        var (given, _) = Started("WithAnObject", false, IrSlot.Class("System.Nullable`1<System.Int32>"), 0, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool));
        Assert.IsNotEmpty(given);
        Assert.IsTrue(given.All(s => s.Contains(", .ref (some 0))], [],", StringComparison.Ordinal)), given[0]);
        Assert.IsTrue(Started("WithNoEntries", false, IrSlot.Class("System.Nullable`1<System.Int32>"), 0, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool)).Given
            .All(s => s.Contains(", .ref (some 0))], [(false, .int32, [])],", StringComparison.Ordinal)), "The array of Array.Empty.");
        Assert.IsEmpty(Started("Number", false, IrSlot.Class("System.Nullable`1<System.Int32>"), 0, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool)).Given, "Numbers are enough here.");
    }

    // issue 166
    [TestMethod]
    [DataRow(64, 1, DisplayName = "as many as are run")]
    [DataRow(65, 2, DisplayName = "one more")]
    [DataRow(192, 5, DisplayName = "three times as many")]
    [DataRow(4096, 89, DisplayName = "as many as the search gives")]
    public void ManyStartsAreTakenEvenly(int count, int widest)
    {
        var (rule, program, _) = Searched("OfAnObject", true, IrSlot.Class("System.Nullable`1<System.Int32>"), 1, [IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool)]);
        ObjectProber.Input Number(int i, bool flag = true) => new([new("Asked", [])], ["#0", i.ToString(CultureInfo.InvariantCulture), flag ? "true" : "false"]);
        var given = Hints.Starts(rule, program, Enumerable.Range(0, count).Select(i => Number(i)).ToList());
        Assert.HasCount(64, given);
        var taken = given.Select(s => int.Parse(s.Split("(.i32 (")[1].Split(')')[0], CultureInfo.InvariantCulture)).Order().ToList();
        Assert.IsLessThanOrEqualTo(widest, taken.Prepend(-1).Zip(taken.Append(count), (a, b) => b - a).Max(), string.Join(" ", taken));

        // The only one with another truth value is among them, wherever it stands.
        given = Hints.Starts(rule, program, Enumerable.Range(0, count).Select(i => Number(i, i != count - 2)).ToList());
        Assert.HasCount(64, given);
        Assert.AreEqual(1, given.Count(s => s.Contains(".num (.i32 0)]", StringComparison.Ordinal)));
    }

    // issue 166
    [TestMethod]
    public void QuestionsNameTheStartsInPlaceOfTheInputs()
    {
        StringAssert.Contains(Hints.Questions(Hull, "R", 7, [2, 5], 9, cases: false, [], ["⟨a⟩", "⟨b⟩"]), "\nsel_never 7 9 from [⟨a⟩,\n  ⟨b⟩] [2, 5]\nend SelvageGenerated.R\n");
        StringAssert.Contains(Hints.Questions(Hull, "R", 7, [2], 9, cases: true, [], ["⟨a⟩"]), "\nsel_never 7 9 from [⟨a⟩] cases [2]\n");
        StringAssert.Contains(Hints.Questions(Hull, "R", 7, [2], 9, cases: false, [], []), "\nsel_never 7 9 \"\" [2]\n");
    }

    /// <summary>The prover starts with null in every static field. Where the program never finds null there, its runs say nothing about the method.</summary>
    [TestMethod]
    [DataRow("WithAnObject", DisplayName = "an object in a static readonly field")]
    [DataRow("CallsWithAnObject", DisplayName = "the same in a called method")]
    [DataRow("WithNoEntries", DisplayName = "the array of Array.Empty")]
    public void MethodThatReadsAStaticObjectGivesNoInputs(string method)
        => Assert.IsEmpty(Asked(method, false, IrSlot.Class("System.Nullable`1<System.Int32>"), 0, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool)).Given);

    [TestMethod]
    public void CacheOfADelegateCanBeNullAndCostsNoInputs()
    {
        var (given, tried) = Asked("WithADelegate", false, IrSlot.Class("System.Nullable`1<System.Int32>"), 0, IrSlot.Of(IrType.UInt32), IrSlot.Of(IrType.Bool));
        Assert.HasCount(tried.Count, given);
    }

    [TestMethod]
    [DataRow(256, "0;1;2;", "254;255\"", DisplayName = "as many as are run")]
    [DataRow(512, "0;2;4;", "508;510\"", DisplayName = "twice as many: every second one")]
    public void ManyInputsAreTakenEvenly(int count, string first, string last)
    {
        var text = Hints.Questions(Hull, "R", 7, [2], 9, cases: false, Enumerable.Range(0, count).Select(i => (IReadOnlyList<string>)[i.ToString(System.Globalization.CultureInfo.InvariantCulture)]).ToList());
        StringAssert.Contains(text, "\"" + first);
        StringAssert.Contains(text, last);
        Assert.AreEqual(255, text.Count(c => c == ';'));
    }
}
