namespace Selvage.Tests;

/// <summary>Which rules hold although other threads write (ADR-47). Lean checks the same with the theorem in the proof file; here it is what goes into it, and the second read. Issue 352.</summary>
[TestClass]
public sealed class ThreadReadsTests
{
    private const string Types = """
        using System; using System.Numerics; using System.Collections.Generic;
        public struct Point { public int X; public int Y; public int Sum() => X + Y; public int Twice() => X + X; }
        public class Base { public int Kind; }
        public sealed class Box : Base
        {
            public int N; public long L; public int? Maybe; public Point At; public BigInteger Big; public string Name; public Box Next; public int[] Items;
            public int Half => N / 2;
            public int First() => N; public int Second() => N; public int Other() => (int)(L % 7);
            public int Again() => First() + Second();
            public int Deep(int d) => d <= 0 ? N : Deep(d - 1);
        }
        """;

    private static ThreadReads Of(string member, out ProgramImage program)
    {
        var image = TestAssemblies.Compile("Threads", $"{Types}\npublic static class T {{ {member} }}\n");
        program = Extract(image, "T", "M");
        return ThreadReads.Of(program);
    }

    private static string Text(ProgramImage p) => string.Join("\n", p.Methods.Select(m => $"{m.Token:X} {m.Name} virtual {m.IsVirtual}: " + string.Join("; ", m.Code.Instructions.Select(i => $"{i.Offset} {i.Op} {i.Core} {i.Operand:X}")))) + "\n" + string.Join("\n", p.Externals.Select(e => $"{e.Token:X} {e.Name} {e.Kind}").Concat(p.Fields.Select(f => $"{f.Token:X} {f.Name} {f.Kind.Shape} {f.Kind.Class:X} of {f.Owner:X}")).Concat(p.Structs.Select(t => $"struct {t:X}"))) + "\n";

    private static ProgramImage Extract(byte[] image, string type, string method)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.GetString(t.Name) == type).GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == method));
        var extraction = ProgramExtractor.Extract(image, token, [], texts: IrText.Number);
        Assert.IsNull(extraction.Unsupported, extraction.Unsupported);
        return extraction.Image!;
    }

    // issue 352
    [TestMethod]
    [DataRow("public static int M(Box b) => b.N;", DisplayName = "one field")]
    [DataRow("public static long M(Box b) => b.L - b.N;", DisplayName = "each field once")]
    [DataRow("public static int M(Box b) { var n = b.N; return n + n; }", DisplayName = "one read, used twice")]
    [DataRow("public static int M(Box b, bool c) => c ? b.N : -b.N;", DisplayName = "one read on each path")]
    [DataRow("public static int M(Box b) => b.First() + b.Other();", DisplayName = "in called methods")]
    [DataRow("public static int M(Box b) => b.Half;", DisplayName = "a property")]
    [DataRow("public static bool M(Box b) => b.Next == null;", DisplayName = "a reference")]
    [DataRow("public static int M(Point p) => p.X + p.X + p.Twice();", DisplayName = "a struct of its own")]
    [DataRow("public static int M(int? n) => n.HasValue ? n.Value : 0;", DisplayName = "a Nullable of its own")]
    [DataRow("public static bool M(string s, string t) => s == t || s.Length == t.Length;", DisplayName = "strings do not change")]
    [DataRow("public static bool M(string s) => s[0] == 'y' || s[0] == 'z' || s.StartsWith('a');", DisplayName = "the first character stands in the number of the text")] // issue 574
    [DataRow("public static bool M(string s) => s[1] == 'y';", false, DisplayName = "not: another character")]
    [DataRow("public static int M(Box b) { if (b == null) throw new ArgumentNullException(\"b\"); return b.N; }", DisplayName = "an exception")]
    [DataRow("public static int M(int[] a) => a.Length + a.Length;", DisplayName = "the length of an array")]
    [DataRow("public static bool M(Base b) => b is Box;", DisplayName = "the class of an object")]
    [DataRow("public static int M(Box b) => b.Again() - b.Again() + 0 * b.N; public static int Unused(Box b) => b.N;", false, DisplayName = "not: twice in a called method")]
    public void EachFieldReadOnceNeedsNoAssumption(string member, bool independent = true)
    {
        var reads = Of(member, out var program);
        Assert.AreEqual(independent, reads.Order is not null, Text(program));
        if (independent)
        {
            Assert.IsNull(reads.Second);
            Assert.IsTrue(reads.Order!.Count == 0 || reads.Order[0] == program.Entry, "The method of the rule comes before the ones it calls.");
            CollectionAssert.AllItemsAreUnique(reads.Order.ToList());
        }
    }

    /// <summary>The filter of a type starts with a test of the exception, which Lean keeps in the code and counts as a read.</summary>
    // issue 352
    [TestMethod]
    [DataRow("catch when (n > 0)", true, DisplayName = "a filter on a value")]
    [DataRow("catch (OverflowException) when (n > 0)", false, DisplayName = "a filter on a type")]
    public void FilterOnATypeNeedsTheAssumption(string handler, bool independent)
        => Assert.AreEqual(independent, Of("public static int M(int n) { try { return checked(n + 1); } " + handler + " { return 0; } }", out var program).Order is not null, Text(program));

    // issue 352
    [TestMethod]
    public void AProgramWithoutObjectsMayHaveLoopsAndExceptions()
    {
        var reads = Of("public static int M(int n) { if (n < 0) throw new ArgumentException(\"n\"); var s = 0; for (var i = 0; i < n; i++) s += Step(i); return s; } static int Step(int i) => i % 3;", out _);
        Assert.IsNotNull(reads.Order);
        Assert.IsEmpty(reads.Order);
        Assert.IsNull(reads.Second);
        Assert.IsNull(Of("public static int M(Box b, int n) { var k = b.N; var s = 0; for (var i = 0; i < n; i++) s += k; return s; }", out _).Order, "With a field a loop is beyond the criterion.");
    }

    // issue 352
    [TestMethod]
    [DataRow("public static int M(Box b) => b.N + b.N;", "N", DisplayName = "twice")]
    [DataRow("public static int M(Box b, Box c) => b.N + c.N;", "N", DisplayName = "of two objects, which can be the same")]
    [DataRow("public static int M(Box b) => b.N > 0 ? b.N : 0;", "N", DisplayName = "check, then use")]
    [DataRow("public static int M(Box b) => b.L > 0 ? b.First() + b.Second() : 0;", "N", DisplayName = "in two called methods")]
    [DataRow("public static int M(Box b) { var s = 0; for (var i = 0; i < 3; i++) s += b.N; return s; }", "N", DisplayName = "in a loop")]
    public void ASecondReadIsNamedAtItsPlace(string member, string field)
    {
        var reads = Of(member, out var program);
        Assert.IsNull(reads.Order);
        Assert.IsNotNull(reads.Second);
        Assert.AreEqual(program.Entry, reads.Second.Method);
        StringAssert.EndsWith(reads.Second.Field, "::" + field);
        var code = program.Methods.Single(m => m.Token == program.Entry).Code.Instructions;
        var touching = code.Where(i => i.Op == ProgramOp.Ldfld && program.Fields.Any(f => f.Token == i.Operand && f.Name.EndsWith("::N", StringComparison.Ordinal))
            || i.Op is ProgramOp.Call or ProgramOp.Callvirt).Select(i => i.Offset).ToList();
        Assert.AreEqual(touching[^1], reads.Second.Offset, "The last one of them is the second read.");
    }

    // issue 352
    [TestMethod]
    public void ASecondReadInACalledMethodIsNamedThere()
    {
        var reads = Of("public static int M(Box b) => b.Again();", out var program);
        Assert.IsNull(reads.Order);
        var called = program.Methods.Single(m => m.Name.EndsWith("::Again", StringComparison.Ordinal));
        Assert.AreEqual(called.Token, reads.Second!.Method);
        Assert.AreEqual(called.Code.Instructions.Last(i => i.Op is ProgramOp.Call or ProgramOp.Callvirt).Offset, reads.Second.Offset);
    }

    // issue 352
    [TestMethod]
    [DataRow("public static void M(Box b) { b.N = 1; }", DisplayName = "writes")]
    [DataRow("public static void M(Box b) { b.N = b.N + b.N; }", DisplayName = "writes, with two reads")]
    [DataRow("public static bool M(string s) => s == \"ab\";", DisplayName = "a literal, which the model makes anew")]
    [DataRow("public static Box M() => new Box();", DisplayName = "makes an object")]
    [DataRow("public static int M(int[] a) => a[0];", DisplayName = "an entry of an array")]
    [DataRow("public static int M(Box b) => b.Maybe.GetValueOrDefault();", DisplayName = "a Nullable is not read in one step")]
    [DataRow("public static bool M(Box b) => b.Big > 0;", DisplayName = "a BigInteger is not read in one step")]
    [DataRow("public static int M(Box b, int d) => b.Deep(d);", DisplayName = "recursion")]
    [DataRow("public static int M(Box b) { lock (b) { return b.N; } }", DisplayName = "a lock")]
    [DataRow("public static int M(Box b) { try { return b.N; } catch (NullReferenceException) { return 0; } }", DisplayName = "a handler")]
    public void WhateverElseIsBeyondTheCriterionNeedsTheAssumption(string member)
    {
        var reads = Of(member, out var program);
        Assert.IsNull(reads.Order, Text(program));
        Assert.IsNull(reads.Second, Text(program) + "One read less would not change the verdict.");
    }

    // issue 352
    [TestMethod]
    public void AStructInAnObjectAndAVirtualMethodAreBeyondTheCriterion()
    {
        Assert.IsNotNull(Of("public static bool M(Box b) => b.Next == null;", out var reference).Order);
        const int value = 0x02000099;
        var holds = new ProgramImage(reference.Entry, reference.Methods, reference.Externals,
            [.. reference.Fields.Select(f => f.Name.EndsWith("::Next", StringComparison.Ordinal) ? f with { Kind = ProgramKind.Of(value) } : f)],
            [.. reference.Classes, new ProgramClass(value, [value], true, "V") { IsStruct = true }], reference.Overrides, reference.Statics);
        Assert.AreEqual(new ThreadReads(null, (SecondRead?)null), ThreadReads.Of(holds), "A struct is not read in one step.");

        Assert.IsNotNull(Of("public static int M(Box b) => b.First();", out var called).Order);
        Assert.IsNull(ThreadReads.Of(called with { Methods = [.. called.Methods.Select(m => m with { IsVirtual = m.Token != called.Entry })] }).Order);
    }

    // issue 352
    [TestMethod]
    public void TheValueOfAStructMethodCanLieInAnObject()
    {
        var image = TestAssemblies.Compile("Threads", Types + "\npublic static class T { public static int M(Point p) => p.Twice(); }\n");
        Assert.IsNotNull(ThreadReads.Of(Extract(image, "T", "M")).Order, "The method works on its own copy.");
        Assert.IsNotNull(ThreadReads.Of(Extract(image, "Point", "Sum")).Order);
        var twice = ThreadReads.Of(Extract(image, "Point", "Twice"));
        Assert.IsNull(twice.Order, "A caller can hand over the address of a field.");
        StringAssert.EndsWith(twice.Second!.Field, "::X");
    }

    // issue 352
    [TestMethod]
    public void TheMessageNamesTheFieldAndWhatToDo()
    {
        Hints.Block Place(int offset) => new(offset, new SourcePlace("a.cs", offset, 1, ""), true);
        var hint = Hints.Of(new SecondRead(1, 7, "Box::N"), Place)!;
        Assert.AreEqual("SEL5003", hint.Code);
        Assert.AreEqual(7, hint.Place.Line);
        StringAssert.StartsWith(hint.Text, "The method may read N here a second time.");
        StringAssert.Contains(Hints.Of(new SecondRead(1, 7, "Box::<Total>k__BackingField"), Place)!.Text, " Total ");
        Assert.IsNull(Hints.Of(new SecondRead(1, 7, "Box::N"), _ => null));
    }
}
