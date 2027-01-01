namespace Selvage.Tests;

/// <summary>Where the loops of a method are in the IL, and which slots hold their variables.</summary>
[TestClass]
public sealed class LoopPlacesTests
{
    private static string Write(string body, OptimizationLevel optimization, bool pdb)
    {
        var directory = Directory.CreateTempSubdirectory("selvage-loops-").FullName;
        var source = CSharpSyntaxTree.ParseText("public static class T { public static int M(int n) { " + body + " } }", path: "T.cs", encoding: System.Text.Encoding.UTF8);
        var compilation = CSharpCompilation.Create("Looping", [source], TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization));
        var dll = Path.Combine(directory, "Looping.dll");
        using var image = File.Create(dll);
        using var symbols = pdb ? File.Create(Path.ChangeExtension(dll, ".pdb")) : null;
        var emitted = compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: Path.ChangeExtension(dll, ".pdb")));
        Assert.IsTrue(emitted.Success, string.Join("; ", emitted.Diagnostics));
        return dll;
    }

    private static ProgramMethod Method(string dll)
    {
        var image = File.ReadAllBytes(dll);
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        var extraction = ProgramExtractor.Extract(image, token, [], loops: true);
        Assert.IsNotNull(extraction.Image, extraction.Unsupported);
        return extraction.Image.Methods[0];
    }

    private static IrLoop Loop(params string[] locals) => new([], locals, IrExpr.Bool(true), IrExpr.Int64(0));

    [TestMethod]
    [DataRow("int i = 0; while (i < n) { i++; } return i;", true, true)]
    [DataRow("int i = 0; for (; i < n; i++) { if (i == 5) continue; n--; } return i;", true, true)]
    [DataRow("int i = 0; do { i++; } while (i < n); return i;", false, false)]
    [DataRow("int i = 0; while (true) { if (i >= n) break; i++; } return i;", false, true, DisplayName = "unoptimised code jumps to the constant condition")]
    public void HeadIsWhereTheLoopDecidesOrWhereItsBodyStarts(string body, bool entered, bool enteredInDebug)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var dll = Write(body, optimization, pdb: true);
            var method = Method(dll);
            var (places, problem) = LoopPlaces.Find(dll, method, [Loop("i")], "the DLL");
            Assert.IsNull(problem);
            var head = places!.Single().Head;
            var jumps = method.Code.Instructions.Any(i => i is { Op: ProgramOp.Core, Core: CilOp.Br } && i.Operand == head && i.Offset < head);
            Assert.AreEqual(optimization == OptimizationLevel.Release ? entered : enteredInDebug, jumps, $"{optimization}: {head}");
            Assert.AreEqual(0, places!.Single().Slots.Single());
        }
    }

    [TestMethod]
    public void VariablesOfTheSameNameAreTakenFromTheLoopTheyBelongTo()
    {
        var dll = Write("var r = 0; for (int i = 0; i < n; i++) r++; for (int i = 0; i < n; i++) r++; return r;", OptimizationLevel.Debug, pdb: true);
        var (places, _) = LoopPlaces.Find(dll, Method(dll), [Loop("i", "r"), Loop("i")], "the DLL");
        Assert.IsLessThan(places![1].Head, places[0].Head);
        Assert.AreEqual(0, places[0].Slots[1]);
        Assert.AreNotEqual(places[0].Slots[0], places[1].Slots[0]);
    }

    [TestMethod]
    public void WhatCannotBeFoundIsSaid()
    {
        const string up = "int i = 0; while (i < n) { i++; } return i;";
        var without = Write(up, OptimizationLevel.Release, pdb: false);
        StringAssert.Contains(LoopPlaces.Find(without, Method(without), [Loop("i")], "the DLL").Problem, "there is no PDB");
        Assert.HasCount(1, LoopPlaces.Find(without, Method(without), [Loop()], "the DLL").Places!, "Without local variables no PDB is needed.");
        var symbols = Write(up, OptimizationLevel.Release, pdb: true);
        StringAssert.Contains(LoopPlaces.Find(symbols, Method(symbols), [Loop("gone")], "the DLL").Problem, "the DLL does not keep the variable gone");
        StringAssert.Contains(LoopPlaces.Find(symbols, Method(symbols), [Loop("gone")], "the optimised form").Problem, "the optimised form does not keep the variable gone"); // issue 364
        StringAssert.Contains(LoopPlaces.Find(symbols, Method(symbols), [Loop("i"), Loop("i")], "the DLL").Problem, "made 1 loops of the 2");
    }

    private static IrLoop Each(params string[] locals) => Loop([IrLoop.Entries, IrLoop.Position, .. locals]);

    // issue 572
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public void TheVariablesOfForeachWithoutANameAreInItsCondition(OptimizationLevel optimization)
    {
        const string twice = "var a = new int[2]; var r = 0; foreach (var x in a) r += x; foreach (var x in a) r += x; return r;";
        var method = Method(Write(twice, optimization, pdb: true));
        var (places, problem) = LoopPlaces.Find(Write(twice, optimization, pdb: true), method, [Each("r"), Each("a")], "the DLL");
        Assert.IsNull(problem);
        foreach (var (place, named) in places!.Zip([1, 0]))
        {
            Assert.AreEqual(named, place.Slots[2], "A variable with a name is where the PDB says.");
            Assert.AreEqual(ProgramShape.Array, method.Locals[place.Slots[0]].Shape);
            Assert.AreEqual(ProgramShape.Int32, method.Locals[place.Slots[1]].Shape);
            CollectionAssert.DoesNotContain(new[] { 0, 1 }, place.Slots[0], "It is a copy of a.");
            CollectionAssert.DoesNotContain(new[] { 0, 1 }, place.Slots[1]);
        }

        var without = Write(twice, optimization, pdb: false);
        Assert.HasCount(2, LoopPlaces.Find(without, Method(without), [Each(), Each()], "the DLL").Places!, "Without a variable of the user no PDB is needed.");
        StringAssert.Contains(LoopPlaces.Find(without, Method(without), [Each("r"), Each()], "the DLL").Problem, "there is no PDB");
        var other = Write("int i = 0; while (i < n) { i++; } return i;", optimization, pdb: true);
        StringAssert.Contains(LoopPlaces.Find(other, Method(other), [Each()], "the DLL").Problem, "the DLL does not have the condition C# writes for foreach");
    }

    // issue 572
    [TestMethod]
    [DataRow(OptimizationLevel.Release, "List<int>")]
    [DataRow(OptimizationLevel.Debug, "List<int>")]
    [DataRow(OptimizationLevel.Release, "IReadOnlyList<int>")]
    [DataRow(OptimizationLevel.Debug, "IReadOnlyList<int>")]
    public void TheEnumeratorOfAListIsTheListAndANumberBehindTheVariables(OptimizationLevel optimization, string type)
    {
        var text = $"System.Collections.Generic.{type} a = null; var r = 0; foreach (var x in a) r += x; foreach (var x in a) r += x; return r;";
        var dll = Write(text, optimization, pdb: true);
        var method = Method(dll);
        var (places, problem) = LoopPlaces.Find(dll, method, [Each("r"), Each("r")], "the DLL");
        Assert.IsNull(problem);
        Assert.HasCount(2, places!);
        foreach (var place in places!)
        {
            Assert.AreEqual(ProgramShape.List, method.Locals[place.Slots[0]].Shape);
            Assert.AreEqual(ProgramShape.Int32, method.Locals[place.Slots[1]].Shape);
            Assert.IsGreaterThan(place.Slots[2], place.Slots[1]);
        }
    }
}
