namespace Selvage.Tests;

/// <summary><c>foreach</c> over a list (ADR-80): what stands in the place of the enumerator, and every other use of one, which is refused. Issue 572.</summary>
[TestClass]
public sealed class ProgramEachTests
{
    private static ProgramExtraction Of(string members, OptimizationLevel optimization = OptimizationLevel.Release)
    {
        var source = "using System.Collections.Generic; public enum Tone { Low, High } public sealed class Item { public int V; } public class Open { } public static class T { " + members + " }";
        var compilation = CSharpCompilation.Create("Each", [CSharpSyntaxTree.ParseText(source)], TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization));
        var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.IsTrue(emitted.Success, string.Join("; ", emitted.Diagnostics));
        var image = stream.ToArray();
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        return ProgramExtractor.Extract(image, token, [], texts: IrText.Number, loops: true);
    }

    private static string Count(string type) => $"public static int M({type} a) {{ var n = 0; foreach (var x in a) n++; return n; }}";

    [TestMethod]
    [DataRow("List<int>", OptimizationLevel.Release)]
    [DataRow("List<int>", OptimizationLevel.Debug)]
    [DataRow("List<long>", OptimizationLevel.Release)]
    [DataRow("List<Tone>", OptimizationLevel.Release)]
    [DataRow("List<Item>", OptimizationLevel.Release)]
    [DataRow("List<string>", OptimizationLevel.Release)]
    [DataRow("List<string>", OptimizationLevel.Debug)]
    [DataRow("IReadOnlyList<int>", OptimizationLevel.Release)]
    [DataRow("IReadOnlyList<int>", OptimizationLevel.Debug)]
    [DataRow("IReadOnlyList<Item>", OptimizationLevel.Release)]
    [DataRow("IReadOnlyList<string>", OptimizationLevel.Release)]
    public void TheEnumeratorIsTheListAndANumber(string type, OptimizationLevel optimization)
    {
        var extraction = Of(Count(type), optimization);
        Assert.IsNull(extraction.Unsupported);
        Assert.IsNull(extraction.Uncovered);
        var image = extraction.Image!;
        var method = image.Methods[0];
        Assert.AreEqual(1, method.Locals.Count(l => l.Shape == ProgramShape.List));
        Assert.IsTrue(method.Locals is [.., { Shape: ProgramShape.Int32 }, { Shape: ProgramShape.Int32 }], "The number of entries gone through, and the length at the start.");
        CollectionAssert.AreEquivalent(new[] { ExternalKind.EachStart, ExternalKind.EachNext, ExternalKind.EachEntry, ExternalKind.EachEnd, ExternalKind.ListCount, ExternalKind.ReadOnlyItem, ExternalKind.Exception },
            image.Externals.Select(e => e.Kind).ToArray());
        Assert.IsTrue(image.Externals.All(e => e.OnlyBeforeThrow == (e.Kind == ExternalKind.Exception)));
        Assert.IsFalse(method.Code.Instructions.Any(i => i.Op is ProgramOp.Ldloca or ProgramOp.Constrained));
        var text = ProgramText.Section(extraction, "M");
        foreach (var part in new[] { ".eachStart)", ".eachNext)", ".eachEntry)", ".eachEnd)", ".listCount)" })
        {
            StringAssert.Contains(text, part);
        }
    }

    [TestMethod]
    public void TwoLoopsHaveTwoNumbersUnlessTheyShareTheEnumerator()
    {
        const string nested = "public static int M(List<int> a) { var n = 0; foreach (var x in a) foreach (var y in a) n++; return n; }";
        Assert.AreEqual(2, Of(nested).Image!.Methods[0].Locals.Count(l => l.Shape == ProgramShape.List));
        const string after = "public static int M(List<int> a) { var n = 0; foreach (var x in a) n++; foreach (var x in a) n++; return n; }";
        Assert.AreEqual(1, Of(after).Image!.Methods[0].Locals.Count(l => l.Shape == ProgramShape.List), "With optimization the second loop has the variables of the first.");
        Assert.AreEqual(2, Of(after, OptimizationLevel.Debug).Image!.Methods[0].Locals.Count(l => l.Shape == ProgramShape.List));
    }

    private const string Otherwise = "uses the enumerator of a list in another way than foreach does";

    [TestMethod]
    [DataRow("public static int M(List<int> a) { var e = a.GetEnumerator(); return e.MoveNext() ? e.Current : 0; }", Otherwise, DisplayName = "one step")]
    [DataRow("public static int M(List<int> a) { var e = a.GetEnumerator(); return e.Current; }", Otherwise, DisplayName = "before the first")]
    [DataRow("public static int M(List<int> a) { var e = a.GetEnumerator(); var n = 0; while (e.MoveNext()) n++; e.MoveNext(); return n; }", Otherwise, DisplayName = "beyond the end")]
    [DataRow("public static int M(List<int> a) { using var e = a.GetEnumerator(); var n = 0; while (e.MoveNext()) { n += e.Current; e.MoveNext(); } return n; }", Otherwise, DisplayName = "two at a time")]
    [DataRow("public static int M(List<int> a) { using var e = a.GetEnumerator(); var n = 0; do { n += e.Current; } while (e.MoveNext()); return n; }", Otherwise, DisplayName = "the entry first")]
    [DataRow("public static int M(List<int> a) { using var e = a.GetEnumerator(); var f = e; var n = 0; while (e.MoveNext()) n += f.Current; return n; }", Otherwise, DisplayName = "a copy")]
    [DataRow("public static int M(IReadOnlyList<int> a) { using var e = a.GetEnumerator(); var n = 0; while (e.MoveNext()) n += e.Current; while (e.MoveNext()) n++; return n; }", Otherwise, DisplayName = "asked again after the end")]
    [DataRow("public static int M(IReadOnlyList<int> a) { using var e = a.GetEnumerator(); return Next(e); } static int Next(IEnumerator<int> e) => e.MoveNext() ? 1 : 0;", "", DisplayName = "given to a method")]
    public void OnlyForeachHasAMeaning(string members, string refused)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var extraction = Of(members, optimization);
            Assert.IsNull(extraction.Image, optimization.ToString());
            StringAssert.Contains(extraction.Unsupported, refused);
        }
    }

    /// <summary>It is the code that counts, and not the word in the source text.</summary>
    [TestMethod]
    public void UsingWithTheSameCodeIsForeach()
        => Assert.IsNull(Of("public static int M(List<int> a) { var n = 0; using (var e = a.GetEnumerator()) { while (e.MoveNext()) { var x = e.Current; n += x; } } return n; }").Unsupported);

    /// <summary>What the sequence is has to be known: a list, whose entries have one type.</summary>
    [TestMethod]
    [DataRow("IEnumerable<int>", "")]
    [DataRow("IReadOnlyCollection<int>", "")]
    [DataRow("List<Open>", "")]
    [DataRow("List<object>", "")]
    [DataRow("List<bool>", "")]
    [DataRow("HashSet<int>", "")]
    [DataRow("IReadOnlyList<int>", "public sealed class Own : IReadOnlyList<int> { public int Count => 1; public int this[int i] => 7; public IEnumerator<int> GetEnumerator() { yield return 1; yield return 2; } "
        + "System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator(); }", DisplayName = "a class of the assembly is such a list")]
    [DataRow("IReadOnlyList<int>", "public class Own : List<int>, IEnumerable<int> { IEnumerator<int> IEnumerable<int>.GetEnumerator() { yield return 7; } }", DisplayName = "a class of the assembly gives other entries than its indexer")]
    public void OtherSequencesAreRefused(string type, string more)
    {
        var extraction = Of(Count(type) + more);
        Assert.IsTrue(extraction.Image is null || extraction.Uncovered is not null || extraction.Image.Externals.Any(e => e.OnlyBeforeThrow), "The loop has no meaning.");
        if (type is "List<Open>" or "List<object>" or "List<bool>")
        {
            StringAssert.Contains(extraction.Unsupported, "T::M goes through a list with foreach (IL offset 3) whose entries are outside the profile.");
        }
        Assert.IsFalse(extraction.Image?.Externals.Any(e => e.Kind == ExternalKind.EachStart) ?? false);
    }

    [TestMethod]
    public void AnIteratorInTheAssemblyIsNoSuchList()
        => Assert.IsNull(Of(Count("IReadOnlyList<int>") + " public static IEnumerable<int> Seven() { yield return 7; }").Unsupported);

    /// <summary>The code of <c>eachImage</c> in <c>ConformanceExamples.lean</c> with the same changes. Lean refuses the same.</summary>
    [TestMethod]
    [DataRow(new int[] { }, true, DisplayName = "as C# writes it")]
    [DataRow(new[] { 10, 0x00 }, false, DisplayName = "the entry before the first MoveNext")]
    [DataRow(new[] { 31, 0xF5 }, false, DisplayName = "MoveNext again after the end")]
    [DataRow(new[] { 10, 0x0C }, false, DisplayName = "a jump to the call behind the address")]
    [DataRow(new[] { 20, 0x0D }, false, DisplayName = "a store to the variable for the number")]
    [DataRow(new[] { 19, 0x09 }, false, DisplayName = "a load of it")]
    [DataRow(new[] { 19, 0x07 }, false, DisplayName = "a load of the enumerator")]
    [DataRow(new[] { 3, 0, 4, 0, 5, 0, 6, 0, 7, 0 }, false, DisplayName = "no new enumerator")]
    public void CodeThatNoCompilerWritesIsRefusedAsInLean(int[] changes, bool valid)
    {
        byte[] il = [0x16, 0x0A, 0x02, 0x6F, 1, 0, 0, 0x0A, 0x0B, 0x2B, 0x0A, 0x12, 1, 0x28, 2, 0, 0, 0x0A, 0x0C, 0x08, 0x0A, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xED, 0xDE, 0x0E,
            0x12, 1, 0xFE, 0x16, 1, 0, 0, 0x1B, 0x6F, 4, 0, 0, 0x0A, 0xDC, 0x06, 0x2A];
        foreach (var change in changes.Chunk(2))
        {
            il[change[0]] = (byte)change[1];
        }

        byte[] body = [0x1B, 0x30, 1, 0, 48, 0, 0, 0, 1, 0, 0, 0x11, .. il, 0x01, 0x10, 0, 0, 2, 0, 9, 0, 23, 32, 0, 14, 0, 0, 0, 0];
        var externals = new[] { ExternalKind.EachStart, ExternalKind.EachEntry, ExternalKind.EachNext, ExternalKind.EachEnd }
            .Select((kind, at) => new ProgramExternal(0x0A000001 + at, kind, [], null, kind.ToString()) { Index = 1 }).ToDictionary(e => e.Token);
        var code = ProgramDecoder.Decode(body, true).Code!;
        var found = ProgramEach.Variables(code, externals);
        var (resolved, left) = ProgramEach.Resolve(code, found.ToDictionary(v => v, _ => (3, 4, true)), externals);
        Assert.AreEqual(valid, left is null, left?.ToString());
        if (valid)
        {
            Assert.AreEqual(1, resolved.MaxStack);
            // Behind the address of the enumerator stand the two numbers, MoveNext, and the first number again.
            CollectionAssert.AreEqual(new[] { ProgramOp.Ldloc, ProgramOp.Ldloc, ProgramOp.Ldloc, ProgramOp.Call, ProgramOp.Core, ProgramOp.Stloc }, resolved.Instructions.Where(i => i.Offset is >= 21 and < 28).Select(i => i.Op).ToArray());
            CollectionAssert.AreEquivalent(new[] { 4, 5, 6, 7, 14, 24, 25, 26, 27 }, resolved.Between.ToArray());
        }
    }

    private static (ProgramCode Code, ProgramInstruction? Left) Resolved(byte[] il, byte[] clauses, int enumerators)
    {
        byte[] body = [0x1B, 0x30, 1, 0, (byte)il.Length, 0, 0, 0, 1, 0, 0, 0x11, .. il, .. new byte[(4 - (il.Length % 4)) % 4], 0x01, 0x1C, 0, 0, .. clauses];
        var externals = new[] { ExternalKind.EachStart, ExternalKind.EachEntry, ExternalKind.EachNext, ExternalKind.EachEnd }
            .Select((kind, at) => new ProgramExternal(0x0A000001 + at, kind, [], null, kind.ToString()) { Index = 1 }).ToDictionary(e => e.Token);
        var code = ProgramDecoder.Decode(body, true).Code!;
        Assert.IsTrue(ProgramRegions.IsTidy(code), "Nothing but the enumerator is wrong.");
        var found = ProgramEach.Variables(code, externals);
        Assert.HasCount(enumerators, found);
        return ProgramEach.Resolve(code, found.Select((v, at) => (v, at)).ToDictionary(v => v.v, v => (1 + enumerators + v.at, 1 + (2 * enumerators) + v.at, true)), externals);
    }

    /// <summary>An enumerator that has come to its end stays there. The same code is in <c>ConformanceExamples.lean</c>.</summary>
    [TestMethod]
    public void NobodyAsksAnEnumeratorAfterItsEnd()
    {
        static (ProgramCode, ProgramInstruction? Left) Inside(byte inner) => Resolved([0x02, 0x6F, 1, 0, 0, 0x0A, 0x0B, 0x2B, 0x25, 0x12, 1, 0x28, 2, 0, 0, 0x0A, 0x26, 0x02, 0x6F, 1, 0, 0, 0x0A, (byte)(0x0A + inner), 0x2B, 0x08,
            0x12, inner, 0x28, 2, 0, 0, 0x0A, 0x26, 0x12, inner, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xEF, 0xDE, 0x01, 0xDC, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xD2, 0xDE, 0x01, 0xDC, 0x16, 0x2A],
            [2, 0, 24, 0, 21, 45, 0, 1, 0, 0, 0, 0, 2, 0, 7, 0, 50, 57, 0, 1, 0, 0, 0, 0], inner);
        Assert.IsNull(Inside(2).Left, "A loop in another one.");
        Assert.IsNotNull(Inside(1).Left, "The inner loop has the variable of the outer one.");
        Assert.IsNotNull(Resolved([0x02, 0x6F, 1, 0, 0, 0x0A, 0x0B, 0x00, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xF7, 0xDE, 0x01, 0xDC, 0x12, 1, 0x28, 3, 0, 0, 0x0A, 0x2D, 0xF7, 0xDE, 0x01, 0xDC, 0x16, 0x2A],
            [2, 0, 7, 0, 12, 19, 0, 1, 0, 0, 0, 0, 2, 0, 7, 0, 24, 31, 0, 1, 0, 0, 0, 0], 1).Left, "Two regions that begin at one place.");
    }

    /// <summary>The IL that stands for <c>MoveNext</c>, run by .NET next to the enumerator itself. An entry is added before one of the questions, the first and the last one among them, or never.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void MoveNextEndsWhereTheListGotLongerAsInDotNet(bool isInterface)
    {
        var il = ProgramEach.Next(1, ProgramKind.ListOf(ProgramKind.Int32), isInterface, "MoveNext").Body[1..];
        var method = new System.Reflection.Emit.DynamicMethod("Next", typeof(int), [typeof(List<int>), typeof(int), typeof(int)], typeof(List<int>).Module, skipVisibility: true);
        var info = method.GetDynamicILInfo();
        void Put(int old, RuntimeMethodHandle handle, RuntimeTypeHandle type) => BitConverter.GetBytes(info.GetTokenFor(handle, type)).CopyTo(il, il.AsSpan().IndexOf(BitConverter.GetBytes(old)));
        Put(ProgramEach.Count.Token, typeof(List<int>).GetProperty("Count")!.GetMethod!.MethodHandle, typeof(List<int>).TypeHandle);
        Put(ProgramOptional.NoValue, typeof(InvalidOperationException).GetConstructor([])!.MethodHandle, typeof(InvalidOperationException).TypeHandle);
        info.SetCode(il, 8);
        info.SetLocalSignature([0x07, 0x00]);
        var next = method.CreateDelegate<Func<List<int>, int, int, int>>();

        static string Run(List<int> list, int added, Func<bool> moves)
        {
            var steps = "";
            for (var step = 0; ; step++)
            {
                if (step == added)
                {
                    list.Add(7);
                }

                try
                {
                    if (!moves())
                    {
                        return steps + "end";
                    }
                }
                catch (InvalidOperationException)
                {
                    return steps + "throws";
                }

                steps += "entry ";
            }
        }

        var ends = new HashSet<string>();
        for (var count = 0; count < 4; count++)
        {
            for (var added = -1; added <= count; added++)
            {
                var (real, model) = (Enumerable.Range(0, count).ToList(), Enumerable.Range(0, count).ToList());
                IEnumerator<int> enumerator = isInterface ? ((IReadOnlyList<int>)real).GetEnumerator() : real.GetEnumerator();
                var (passed, length) = (0, model.Count);
                var expected = Run(real, added, enumerator.MoveNext);
                Assert.AreEqual(expected, Run(model, added, () => (passed = next(model, passed, length)) != 0), $"{count} entries, one more before question {added}");
                ends.Add($"{count} {added} {expected}");
            }
        }

        Assert.Contains("2 2 entry entry throws", ends, "Also at the end.");
        Assert.Contains(isInterface ? "0 0 end" : "0 0 throws", ends, "Behind an interface the enumerator of an empty list knows nothing of the list.");
    }

    /// <summary>.NET ends such a loop in an exception. A kind that nobody has said anything about counts as one that changes a list.</summary>
    [TestMethod]
    public void AProgramThatCanChangeAListAndGoesThroughOneIsRefused()
    {
        var image = Of(Count("List<int>")).Image!;
        Assert.IsNull(ProgramEach.Changed(image));
        var changing = new ProgramExternal(0x0A0000FF, (ExternalKind)999, [], null, "System.Collections.Generic.List`1::RemoveAt");
        var changed = image with { Externals = [.. image.Externals, changing] };
        StringAssert.Contains(ProgramEach.Changed(changed), "can change one with System.Collections.Generic.List`1::RemoveAt");
        Assert.IsNull(ProgramEach.Changed(changed with { Externals = [.. changed.Externals.Where(e => e.Kind != ExternalKind.EachStart)] }), "Without foreach it is no matter of this check.");
        StringAssert.Contains(ProgramEach.Changed(image with { Externals = [.. image.Externals, changing with { Kind = ExternalKind.ListSet }] }), "can change one with ");
        foreach (var kind in Enum.GetValues<ExternalKind>().Where(k => k != ExternalKind.ListSet))
        {
            Assert.IsNull(ProgramEach.Changed(image with { Externals = [.. image.Externals, changing with { Kind = kind }] }), $"{kind} leaves every list as it is. One that changes a list belongs to the exceptions of this test.");
        }
    }

    // issue 573
    [TestMethod]
    [DataRow("public static int M(List<int> a) { var b = new List<int>(); foreach (var x in a) b.Add(x); return b.Count; }", null, DisplayName = "Add to another list")]
    [DataRow("public static int M(List<int> a) { foreach (var x in a) a.Add(x); return 0; }", null, DisplayName = "Add to the same list")]
    [DataRow("public static int M(List<int> a) { var b = new List<int> { 1 }; foreach (var x in a) b[0] = x; return b.Count; }", "can change one with System.Collections.Generic.List`1::set_Item", DisplayName = "replaces an entry")]
    [DataRow("public static int M(IReadOnlyList<int> a) { foreach (var x in a) Put(); return 0; } static void Put() { var b = new List<long> { 1 }; b[0] = 2; }", "can change one with System.Collections.Generic.List`1::set_Item", DisplayName = "replaces an entry in a called method")]
    public void AddGoesTogetherWithForeachAndReplacingAnEntryDoesNot(string members, string? refused)
    {
        var extraction = Of(members);
        if (refused is null)
        {
            Assert.IsNull(extraction.Unsupported);
            Assert.IsNull(extraction.Uncovered);
        }
        else
        {
            StringAssert.Contains(extraction.Unsupported, refused);
        }
    }
}
