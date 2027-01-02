namespace Selvage.Tests;

/// <summary>Tuples as the extractor reads them out of the DLL (ADR-78).</summary>
[TestClass]
public sealed class ProgramTuplesTests // issue 579
{
    private const string Types = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        public enum Tone { Low, High = 7 }
        public readonly struct Money { public readonly int Cents; public Money(int cents) { Cents = cents; } public int Twice() => unchecked(Cents * 2); }
        public sealed class Row { public int A; public (int, int) Pair; }
        public struct Holder { public (int, int) Pair; }
        """;

    private static readonly OptimizationLevel[] Both = [OptimizationLevel.Release, OptimizationLevel.Debug];

    private static byte[] Compile(string members, OptimizationLevel optimization = OptimizationLevel.Release, string types = Types)
        => TestAssemblies.Compile("Tuples", $"{types}\npublic static class T {{ {members} }}\n", optimization: optimization);

    private static ProgramExtraction Extract(byte[] image, FieldName[] named, Func<string, BigInteger>? texts = null)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var method = md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.GetString(t.Name) == "T").GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M");
        using var file = new AssemblyImage(image);
        return ProgramExtractor.Extract(file, MetadataTokens.GetToken(method), named, texts: texts);
    }

    [TestMethod]
    [DataRow("public static int M((int A, int B) t) => t.A;", "System.ValueTuple`2<System.Int32,System.Int32>")]
    [DataRow("public static (int Count, string Problem) M(int n) => (n, null);", "System.ValueTuple`2<System.Int32,System.String>", DisplayName = "a result with a string")]
    [DataRow("public static int M((int, int, int, int, int, int, int) t) => t.Item7;", "System.ValueTuple`7<System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32>", DisplayName = "seven parts")]
    [DataRow("public static long M((Tone, int?, Row, int[], long) t) => t.Item5;", "System.ValueTuple`5<Tone,System.Nullable`1<System.Int32>,Row,System.Int32[],System.Int64>", DisplayName = "values of many kinds")]
    [DataRow("public static decimal M((decimal, Func<int, bool>) t) => t.Item1;", "System.ValueTuple`2<System.Decimal,System.Func`2<System.Int32,System.Boolean>>", DisplayName = "a decimal and a delegate")]
    [DataRow("public static int M((Row, int[,]) t) => t.Item1.A;", "System.ValueTuple`2<Row,System.Int32[,]>", DisplayName = "an array with two dimensions")]
    [DataRow("public static bool M((int A, string B) x, (int C, string D) y) => x == y;", "System.ValueTuple`2<System.Int32,System.String>", DisplayName = "a comparison, and two sets of names for one type")]
    [DataRow("public static int M(List<(int A, int B)> xs) => xs.Count > 0 ? xs[0].B : 0;", "System.ValueTuple`2<System.Int32,System.Int32>", DisplayName = "an entry of a list")]
    [DataRow("public static int M(IReadOnlyList<(int A, int B)> xs) => xs.Count > 0 ? xs[0].B : 0;", "System.ValueTuple`2<System.Int32,System.Int32>", DisplayName = "an entry behind an interface")]
    public void TupleIsAStructWithItsParts(string members, string name)
    {
        foreach (var optimization in Both)
        {
            var extraction = Extract(Compile(members, optimization), [], IrText.Number);
            Assert.IsNull(extraction.Unsupported, extraction.Unsupported);
            Assert.IsNull(extraction.Uncovered);
            var program = extraction.Image!;
            var type = program.Classes.Single(c => c.IsStruct);
            Assert.AreEqual(name, type.Name);
            Assert.Contains(type.Token, program.Structs);
            var parts = program.Fields.Where(f => f.Owner == type.Token).Select(f => f.Name).Order(StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(Enumerable.Range(1, parts.Length).Select(p => $"{name}::Item{p}").ToArray(), parts);
            Assert.DoesNotContain(i => ProgramAddresses.IsAddress(i.Op), program.Methods.SelectMany(m => m.Code.Instructions), "No address is left.");
        }
    }

    [TestMethod]
    public void NestedTupleIsATypeOfItsOwn()
    {
        foreach (var optimization in Both)
        {
            var program = Extract(Compile("public static int M((int A, (int B, long C) Inner) t) => t.Inner.B;", optimization), []).Image!;
            CollectionAssert.AreEquivalent(new[] { "System.ValueTuple`2<System.Int32,System.ValueTuple`2<System.Int32,System.Int64>>", "System.ValueTuple`2<System.Int32,System.Int64>" },
                program.Classes.Where(c => c.IsStruct).Select(c => c.Name).ToArray());
            var inner = program.Classes.Single(c => c.Name == "System.ValueTuple`2<System.Int32,System.Int64>");
            Assert.AreEqual(inner.Token, program.Fields.Single(f => f.Name.EndsWith(">>::Item2", StringComparison.Ordinal)).Kind.Class);
        }
    }

    /// <summary>A contract names a part by its number. The code uses the token of the compiler, and a part it does not use has one of the model.</summary>
    [TestMethod]
    public void ContractNamesThePartsOfATuple()
    {
        const string tuple = "System.ValueTuple`2<System.Int32,System.Int32>";
        var image = Compile("public static int M((int A, int B) t) => t.A;");
        var extraction = Extract(image, [new(tuple, "Item1"), new(tuple, "Item2")]);
        Assert.IsNull(extraction.Unsupported, extraction.Unsupported);
        Assert.AreEqual(extraction.Image!.Methods[0].Code.Instructions.Single(i => i.Op == ProgramOp.Ldfld).Operand, extraction.Named[new(tuple, "Item1")]);
        Assert.AreEqual(0x72000000, extraction.Named[new(tuple, "Item2")] & 0x7F000000);
        StringAssert.Contains(Extract(image, [new(tuple, "Item3")]).Unsupported, "the part Item3, which the contract names");
        StringAssert.Contains(Extract(image, [new("System.ValueTuple`2<System.Int64,System.Int32>", "Item1")]).Unsupported, "has no tuple");
    }

    [TestMethod]
    [DataRow("public static (int, int) M() => default;", 1, 1)]
    [DataRow("public static (int, (int, Money)) M() => default;", 1, 3, DisplayName = "a tuple and a struct in it")]
    [DataRow("public static (int, int) M(int a) { (int, int) t = default; if (a > 0) t = (1, a); return t; }", 1, 2, DisplayName = "a local variable")]
    public void DefaultTupleHoldsZeros(string members, int specifications, int methods)
    {
        foreach (var optimization in Both)
        {
            var extraction = Extract(Compile(members, optimization), []);
            Assert.IsNull(extraction.Unsupported, extraction.Unsupported);
            Assert.IsNull(extraction.Uncovered);
            var program = extraction.Image!;
            // initobj names the specification of the type and no row of its own.
            var cleared = program.Structs.Where(t => t >> 24 == (int)HandleKind.TypeSpecification).ToList();
            Assert.HasCount(specifications, cleared);
            Assert.AreEqual(methods, program.Methods.Count(m => program.Structs.Contains(m.Owner)));
            StringAssert.Contains(ProgramText.Section(extraction, "M"), ProgramText.Token(cleared.Single() + 0x78000000));
        }
    }

    [TestMethod]
    [DataRow("public static int M((int A, int B) t) { t.A = 3; return t.A; }", "T::M writes to Item1 of a tuple (IL offset 3)", DisplayName = "a part is written")]
    [DataRow("public static (int, int) M((int A, int B) t) { var u = t; u.B = 1; return u; }", "T::M writes to Item2 of a tuple", DisplayName = "a part of a copy is written")]
    [DataRow("public static int M(int a, bool b) { var t = (b ? a : 1, a); if (a > 1) t = (2, t.Item1); return t.Item1 + t.Item2; }", "T::M makes a tuple directly in a variable, with a jump", DisplayName = "made in place behind a jump")]
    [DataRow("public static (int, int, int, int, int, int, int, int) M(int n) => (n, 1, 2, 3, 4, 5, 6, 7);", "T::M", DisplayName = "eight parts")]
    [DataRow("public static int M((int, int, int, int, int, int, int, int) t) => t.Item8;", "a field of a generic type", DisplayName = "eight parts, read")]
    [DataRow("public static int M((int, TimeSpan) t) => t.Item1;", "a field of a generic type", DisplayName = "a part outside the model")]
    [DataRow("public static int M((int, double) t) => t.Item1;", "a field of a generic type", DisplayName = "a floating-point number")]
    [DataRow("public static int M((int, (int, double)) t) => t.Item1;", "a field of a generic type", DisplayName = "a nested one with a floating-point number")]
    [DataRow("public static int M(ValueTuple<int> t) => t.Item1;", "a field of a generic type", DisplayName = "one part")]
    [DataRow("public static bool M((int, int) a, (int, int) b) => a.Equals(b);", "T::M calls System.ValueTuple`2<System.Int32,System.Int32>::Equals (IL offset 3)", DisplayName = "Equals")]
    [DataRow("public static int M((int, int) a) => a.GetHashCode();", "through its type", DisplayName = "GetHashCode")]
    [DataRow("public static int M((int, int) a, (int, int) b) => a.CompareTo(b);", "T::M calls System.ValueTuple`2<System.Int32,System.Int32>::CompareTo (IL offset 3)", DisplayName = "CompareTo")]
    [DataRow("public static string M((int, int) a) => a.ToString();", "T::M", DisplayName = "ToString")]
    [DataRow("public static (int, int) M(int a) => ValueTuple.Create(a, a);", "a generic method outside the profile", DisplayName = "Create")]
    [DataRow("public static object M((int, int) a) => a;", "opcode 0x8C", DisplayName = "boxed")]
    [DataRow("public static int M((int, int)[] a) => a[0].Item1;", "opcode 0x8F", DisplayName = "an entry of an array")]
    [DataRow("public static bool M((int, int)? a) => a.HasValue;", "uses the address of a variable", DisplayName = "a Nullable of one")]
    [DataRow("public static int M((int, Money) t) => t.Item2.Twice();", "calls a member of a part of a tuple on its address (IL offset 2)", DisplayName = "a member of a part that is a struct, through its address")]
    [DataRow("public static int M(Row r) => r.Pair.Item1;", "uses the address of a variable", DisplayName = "in a field of a class")]
    [DataRow("public static (int, int) M(Row r) => r.Pair;", "one of a type outside the profile", DisplayName = "in a field of a class, taken whole")]
    [DataRow("public static (int, int) M(Holder r) => r.Pair;", "one of a type outside the profile", DisplayName = "in a field of a struct")]
    [DataRow("static int S(ref (int, int) p) => p.Item1; public static int M((int, int) p) => S(ref p);", "invalid path", DisplayName = "passed by reference")]
    [DataRow("public static bool M(List<(int, int)> a, List<(int, int)> b) => a.SequenceEqual(b);", "T::M", DisplayName = "compared with the comparer of .NET")]
    public void TupleOutsideTheModelIsRefused(string members, string reason)
    {
        foreach (var optimization in Both)
        {
            var extraction = Extract(Compile(members, optimization), []);
            Assert.IsNull(extraction.Image);
            StringAssert.Contains(extraction.Unsupported, optimization == OptimizationLevel.Release ? reason : reason.Split(" (IL")[0]);
        }
    }

    /// <summary>A struct in a part can be taken out of it: the variable then has an address of its own.</summary>
    [TestMethod]
    public void StructInAPartIsReadThroughAVariable()
    {
        foreach (var optimization in Both)
        {
            Assert.IsNull(Extract(Compile("public static int M((int, Money) t) { var (n, m) = t; return unchecked(n + m.Twice()); }", optimization), []).Unsupported);
        }
    }

    /// <summary>Another library can have a type with this name. The assembly itself does here.</summary>
    [TestMethod]
    public void OnlyTheTupleOfTheCoreLibraryCounts()
    {
        var own = Extract(Compile("public static int M(System.ValueTuple<int, int> t) => t.Item1;", types: "namespace System { public struct ValueTuple<A, B> { public A Item1; public B Item2; } } namespace Other { }").ToArray(), []);
        StringAssert.Contains(own.Unsupported, "a field of a generic type");
    }

    /// <summary>The numbers in a proof file depend on the program alone, also those of a tuple and of its zeros (ADR-68).</summary>
    [TestMethod]
    [DataRow("public static (int, (int, Money)) M(int a) { (int, (int, Money)) t = default; if (a > 0) t = (1, (a, new Money(a))); return t; }")]
    [DataRow("public static bool M((int A, string B) x, (int C, string D) y) => x == y;")]
    public void ProofFileDoesNotDependOnWhereTheMethodStands(string method)
    {
        string Portable(string before)
        {
            var extraction = Extract(Compile($"{before} {method}"), [], IrText.Number);
            Assert.IsNull(extraction.Unsupported, extraction.Unsupported);
            var portable = PortableProgram.Of(extraction.Image!)!;
            return ProgramText.Section(portable);
        }

        Assert.AreEqual(Portable(""), Portable("public static (long, long) Before(long a) => a > 0 ? (a, a) : default; public static bool Other((bool, bool) a) => a == (true, false);"));
    }
}
