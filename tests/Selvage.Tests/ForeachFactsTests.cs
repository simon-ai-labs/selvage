namespace Selvage.Tests;

/// <summary>What ADR-80 builds on: the code C# writes for <c>foreach</c>, which of its variables the PDB names, and when .NET says that a list was changed. Issue 572.</summary>
[TestClass]
public sealed class ForeachFactsTests
{
    private static (List<string> Code, int Regions, IReadOnlyDictionary<int, string> Named, int Locals) Compiled(string source, OptimizationLevel optimization)
    {
        var tree = CSharpSyntaxTree.ParseText($"using System.Collections.Generic; public static class T {{ public static int M({source} xs) {{ var n = 0; foreach (var x in xs) n += x; return n; }} }}",
            path: "T.cs", encoding: Encoding.UTF8);
        var (image, symbols) = (new MemoryStream(), new MemoryStream());
        var emitted = CSharpCompilation.Create("Each", [tree], TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization))
            .Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        Assert.IsTrue(emitted.Success, string.Join("; ", emitted.Diagnostics));
        (image.Position, symbols.Position) = (0, 0);
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        var handle = md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M");
        var body = pe.GetMethodBody(md.GetMethodDefinition(handle).RelativeVirtualAddress);
        string Called(int token) => md.GetString(md.GetMemberReference((MemberReferenceHandle)MetadataTokens.EntityHandle(token)).Name);
        var code = new List<string>();
        for (var il = body.GetILReader(); il.RemainingBytes > 0;)
        {
            var first = il.ReadByte();
            var value = first == 0xFE ? (0xFE << 8) | il.ReadByte() : first;
            var op = typeof(OpCodes).GetFields().Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!).Single(o => (ushort)o.Value == value);
            var operand = op.OperandType switch
            {
                OperandType.InlineNone => (int?)null,
                OperandType.ShortInlineI or OperandType.ShortInlineVar or OperandType.ShortInlineBrTarget => il.ReadByte(),
                _ => il.ReadInt32(),
            };
            if (op != OpCodes.Nop)
            {
                code.Add(op.OperandType == OperandType.InlineMethod ? op.Name + " " + Called(operand!.Value) : op.Name!);
            }
        }

        using var provider = MetadataReaderProvider.FromPortablePdbStream(symbols);
        var pdb = provider.GetMetadataReader();
        var named = pdb.GetLocalScopes(handle).SelectMany(s => pdb.GetLocalScope(s).GetLocalVariables()).Select(pdb.GetLocalVariable).ToDictionary(v => v.Index, v => pdb.GetString(v.Name));
        var locals = md.GetBlobReader(md.GetStandaloneSignature(body.LocalSignature).Signature);
        locals.ReadByte();
        return (code, body.ExceptionRegions.Length, named, locals.ReadCompressedInteger());
    }

    private static void Has(List<string> code, params string[] part)
        => Assert.IsTrue(Enumerable.Range(0, code.Count).Any(at => code.Skip(at).Take(part.Length).SequenceEqual(part)), $"{string.Join(", ", part)}\nin {string.Join(", ", code)}");

    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public void ForeachOverAnArrayIsALoopWithAnIndexAndTwoVariablesWithoutAName(OptimizationLevel optimization)
    {
        var (code, regions, named, locals) = Compiled("int[]", optimization);
        Has(code, "ldarg.0", "stloc.1", "ldc.i4.0", "stloc.2", "br.s", "ldloc.1", "ldloc.2", "ldelem.i4", "stloc.3");
        Has(code, "ldloc.2", "ldc.i4.1", "add", "stloc.2", "ldloc.2", "ldloc.1", "ldlen", "conv.i4", "blt.s");
        Assert.AreEqual(0, regions);
        CollectionAssert.AreEquivalent(new[] { "0 n", "3 x" }, named.Select(v => v.Key + " " + v.Value).ToArray(), "1 is the array and 2 the index.");
        Assert.AreEqual(optimization == OptimizationLevel.Release ? 4 : 5, locals);
    }

    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public void ForeachOverAListHasAnEnumeratorWithoutANameAndAFinally(OptimizationLevel optimization)
    {
        var (code, regions, named, _) = Compiled("List<int>", optimization);
        Has(code, "ldarg.0", "callvirt GetEnumerator", "stloc.1", "br.s", "ldloca.s", "call get_Current", "stloc.2");
        Has(code, "ldloca.s", "call MoveNext", "brtrue.s", "leave.s", "ldloca.s", "constrained.", "callvirt Dispose", "endfinally");
        Assert.AreEqual(1, regions);
        CollectionAssert.AreEquivalent(new[] { "0 n", "2 x" }, named.Select(v => v.Key + " " + v.Value).ToArray());

        (code, regions, named, _) = Compiled("IReadOnlyList<int>", optimization);
        Has(code, "ldarg.0", "callvirt GetEnumerator", "stloc.1", "br.s", "ldloc.1", "callvirt get_Current", "stloc.2");
        Has(code, "ldloc.1", "callvirt MoveNext", "brtrue.s", "leave.s", "ldloc.1", "brfalse.s", "ldloc.1", "callvirt Dispose", "endfinally");
        Assert.AreEqual(1, regions);
        CollectionAssert.AreEquivalent(new[] { "0 n", "2 x" }, named.Select(v => v.Key + " " + v.Value).ToArray());
    }

    private static string Ends(Action run)
    {
        try
        {
            run();
            return "returns";
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException)
        {
            return e.GetType().Name;
        }
    }

    /// <summary>
    /// The list notices a change through its counter, not through what it holds. So the number of entries alone tells only <c>Add</c> apart from no change.
    /// </summary>
    [TestMethod]
    [DataRow("Add", true, 1)]
    [DataRow("Set", true, 0)]
    [DataRow("SetTheSame", true, 0)]
    [DataRow("AddAndRemove", true, 0)]
    [DataRow("Reverse", true, 0)]
    [DataRow("Clear", true, -2)]
    [DataRow("AddNothing", false, 0)]
    [DataRow("Capacity", false, 0)]
    public void AListThatIsChangedInForeachEndsInAnExceptionAtTheNextEntry(string change, bool throws, int more)
    {
        void Change(List<int> list)
        {
            switch (change)
            {
                case "Add": list.Add(1); break;
                case "Set": list[0] = 7; break;
                case "SetTheSame": list[0] = list[0]; break;
                case "AddAndRemove": list.Add(1); list.RemoveAt(list.Count - 1); break;
                case "Reverse": list.Reverse(); break;
                case "Clear": list.Clear(); break;
                case "AddNothing": list.AddRange([]); break;
                default: list.Capacity += 5; break;
            }
        }

        foreach (var behind in new[] { false, true })
        {
            List<int> list = [3, 4];
            var passes = 0;
            var end = Ends(() =>
            {
                if (behind)
                {
                    foreach (var _ in (IReadOnlyList<int>)list) { passes++; if (passes == 2) { Change(list); } }
                }
                else
                {
                    foreach (var _ in list) { passes++; if (passes == 2) { Change(list); } }
                }
            });
            Assert.AreEqual(throws ? nameof(InvalidOperationException) : "returns", end, "The change stands in the last pass, and the question for another entry still notices it.");
            Assert.AreEqual(2, passes);
            Assert.HasCount(2 + more, list);

            list = [3, 4];
            Assert.AreEqual("returns", Ends(() => { foreach (var _ in list) { Change(list); break; } }), "Nobody asks for another entry.");
        }
    }

    [TestMethod]
    public void NullEndsBeforeTheFirstPassAndAnArrayIsReadAsItIs()
    {
        (int[] array, List<int> list, IReadOnlyList<int> view) = (null!, null!, null!);
        Assert.AreEqual(nameof(NullReferenceException), Ends(() => { foreach (var _ in array) { } }));
        Assert.AreEqual(nameof(NullReferenceException), Ends(() => { foreach (var _ in list) { } }));
        Assert.AreEqual(nameof(NullReferenceException), Ends(() => { foreach (var _ in view) { } }));

        int[] numbers = [1, 2, 3];
        var changed = numbers;
        var seen = new List<int>();
        foreach (var x in changed)
        {
            seen.Add(x);
            changed[2] = 9;
            changed = [];
            changed = numbers;
        }

        CollectionAssert.AreEqual(new[] { 1, 2, 9 }, seen, "A store into the array is no change that .NET notices.");
    }
}
