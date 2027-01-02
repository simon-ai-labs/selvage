namespace Selvage.Tests;

/// <summary>New arrays in the tables of a program (ADR-29), and the token ranges they share with everything else the model invents.</summary>
[TestClass]
public sealed class ProgramArraysTests
{
    private const string Types = """
        using System; using System.Collections.Generic; using System.Linq;
        public enum Tone : ushort { Low, High }
        public struct Point { public int X; public int Y; }
        public class Cell { public int A; }
        public sealed class Leaf : Cell { }
        public sealed class Box { public string[] Names; public Cell[] Cells; public Leaf[] Leaves; public char[] Letters; public uint[] Large; public short[] Shorts; public object[] Any; }
        """;

    private static ProgramExtraction Extract(string members, FieldName[]? named = null, OptimizationLevel optimization = OptimizationLevel.Release, bool texts = true)
    {
        return Read(TestAssemblies.Compile("Extract", $"{Types}\npublic static class T {{ {members} }}\n", optimization: optimization), named, texts);
    }

    private static ProgramExtraction Read(byte[] image, FieldName[]? named = null, bool texts = true)
    {
        var token = TestImage.Method(image);
        return ProgramExtractor.Extract(image, token, named ?? [], foreign: new Dictionary<string, ProgramKind> { ["System.DayOfWeek"] = ProgramKind.Int32 }, texts: texts ? IrText.Number : null);
    }

    private static ProgramImage Program(string members, params FieldName[] named)
    {
        var extraction = Extract(members, named);
        Expect.Accepted(extraction.Unsupported);
        return extraction.Image!;
    }

    [TestMethod]
    public void EveryRangeOfTokensHasAHighByteOfItsOwn()
    {
        var starts = SyntheticTokens.Ranges.Select(r => r.Start).ToList();
        CollectionAssert.AllItemsAreUnique(starts.Select(s => s >> 24).ToList());
        Assert.IsTrue(starts.All(s => (s & 0xFFFFFF) == 0 && unchecked((uint)s) >> 24 > 0x2C), "The tables of an assembly end at 0x2C (ECMA-335 II.22).");
        int Range(int token) => token >> 24 << 24;

        Assert.AreEqual(SyntheticTokens.Zeros, Range(ProgramStruct.Zero(0x02000001)));
        Assert.AreEqual(SyntheticTokens.Zeros, Range(ProgramStruct.Zero(0x02FFFFFF)));
        Assert.AreEqual(SyntheticTokens.Questions, Range(ProgramQuestions.Kept.Token));
        Assert.AreEqual(SyntheticTokens.Exceptions, Range(DescribedExceptions.MissingKey.Token));
        Assert.AreEqual(SyntheticTokens.Strings, Range(ProgramStrings.Class));
        Assert.AreEqual(SyntheticTokens.Strings, Range(ProgramStrings.Field));
        Assert.AreEqual(SyntheticTokens.Strings, Range(ProgramStrings.Made.Token));
        Assert.AreEqual(SyntheticTokens.Strings, Range(ProgramStrings.Measure.Token));
        Assert.AreEqual(SyntheticTokens.Strings, Range(ProgramStrings.Character(ProgramStrings.MaxIndex).Token));
        Assert.AreEqual(SyntheticTokens.Exceptions, Range(DescribedExceptions.NoValue.Token));
        Assert.AreEqual(SyntheticTokens.Exceptions, Range(DescribedExceptions.NoCharacter.Token));
        Assert.AreEqual(SyntheticTokens.OptionalClasses, Range(ProgramOptional.Class(ProgramShape.UInt64)));
        Assert.AreEqual(SyntheticTokens.OptionalFields, Range(ProgramOptional.Field(ProgramOptional.Class(ProgramShape.UInt64)).Token));
        Assert.AreEqual(SyntheticTokens.Steps, Range(ProgramArrays.Length));
        Assert.AreEqual(SyntheticTokens.Steps, Range(ProgramArrays.Entry(ProgramArrays.MaxIndex)));
        Assert.AreEqual(SyntheticTokens.Each, Range(ProgramEach.Count.Token));
        Assert.AreEqual(SyntheticTokens.Each, Range(ProgramEach.Item(ProgramKind.Int32 with { Type = 0xFFFFFE }).Token));
        Assert.AreNotEqual(ProgramImmutable.Class, ProgramEach.Count.Token);
        Assert.AreNotEqual(SyntheticTokens.Queries, ProgramEach.Item(ProgramKind.Int32 with { Type = 1 }).Token);
        var fixedOnes = Enumerable.Range(0, ProgramArrays.MaxIndex + 1).Select(ProgramArrays.Entry).Append(ProgramArrays.Length)
            .Concat(Enumerable.Range(1, ProgramStrings.MaxIndex).Select(i => ProgramStrings.Character(i).Token))
            .Concat([ProgramStrings.Class, ProgramStrings.Field, ProgramStrings.Made.Token, ProgramStrings.Measure.Token])
            .Concat(DescribedExceptions.All.Select(e => e.Token))
            .Concat(Enum.GetValues<ProgramShape>().Where(ProgramOptional.HasValue).Select(ProgramOptional.Class).SelectMany(c => new[] { c, ProgramOptional.Field(c).Token })).ToList();
        CollectionAssert.AllItemsAreUnique(fixedOnes);
        Assert.IsTrue(fixedOnes.All(t => starts.Contains(Range(t))));
        Assert.DoesNotContain(t => Range(t) is SyntheticTokens.Zeros or SyntheticTokens.Literals, fixedOnes, "Every row of a type and every place of the heap of strings can stand there.");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ProgramArrays.Entry(ProgramArrays.MaxIndex + 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ProgramArrays.Entry(-1));
    }

    /// <summary>The numbers stand in Lean and in C#; a clause would ask for another place if they differed.</summary>
    [TestMethod]
    public void LeanUsesTheSameTokens()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Selvage.slnx")) && !Directory.Exists(Path.Combine(root, "proofs")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        string Lean(string file) => File.ReadAllText(Path.Combine(root, "proofs", "Selvage", "Program", file));
        string Hex(int value) => "0x" + value.ToString("X8", CultureInfo.InvariantCulture);
        StringAssert.Contains(Lean("Rule.lean"), $"def lengthStep : Nat := {Hex(ProgramArrays.Length)}");
        StringAssert.Contains(Lean("Rule.lean"), $"def entryStep (index : Nat) : Nat := {Hex(ProgramArrays.Entry(0))} + index");
        StringAssert.Contains(Lean("Decode.lean"), $"def zeroOf (type : Nat) : Nat := type + {Hex(ProgramStruct.Zero(0x02000001) - 0x02000001)}");
        // Read from the two DLLs. The compiler would write the constants into this test, and then compare them itself.
        static object Constant(Type type, string name) => type.GetField(name)!.GetRawConstantValue()!;
        Assert.AreEqual(Constant(typeof(ProgramArrays), nameof(ProgramArrays.MaxIndex)), Constant(typeof(IrArray), nameof(IrArray.MaxIndex)));
        Assert.AreEqual(Constant(typeof(ProgramArrays), nameof(ProgramArrays.Name)), Constant(typeof(IrArray), nameof(IrArray.Name)));
        Assert.AreEqual(ProgramArrays.LengthName, IrArray.Length.Name);
    }

    /// <summary>The struct of zeros in row 3 of the types had the token of the constructor of a string, and one of the two took the place of the other.</summary>
    [TestMethod]
    public void AStructInRowThreeAndAStringAreTwoMethods()
    {
        var extraction = Extract("public static bool M(string a) { Point p = default; return a == \"x\" && p.X == 0; }");
        Expect.Accepted(extraction.Unsupported);
        var tokens = extraction.Image!.Methods.Select(m => m.Token).ToList();
        CollectionAssert.AllItemsAreUnique(tokens);
        Assert.Contains(ProgramStruct.Zero(0x02000003), tokens, "The struct has row 3: <Module>, Tone, Point.");
        Assert.Contains(ProgramStrings.Made.Token, tokens);
    }

    [TestMethod]
    [DataRow("bool", ProgramShape.Bool, ProgramOp.Stelem)]
    [DataRow("sbyte", ProgramShape.SByte, ProgramOp.Stelem)]
    [DataRow("byte", ProgramShape.Byte, ProgramOp.Stelem)]
    [DataRow("short", ProgramShape.Int16, ProgramOp.Stelem)]
    [DataRow("ushort", ProgramShape.UInt16, ProgramOp.Stelem)]
    [DataRow("char", ProgramShape.UInt16, ProgramOp.Stelem)]
    [DataRow("int", ProgramShape.Int32, ProgramOp.Stelem)]
    [DataRow("uint", ProgramShape.Int32, ProgramOp.Stelem, DisplayName = "uint has the kind of int")]
    [DataRow("long", ProgramShape.Int64, ProgramOp.Stelem)]
    [DataRow("ulong", ProgramShape.Int64, ProgramOp.Stelem, DisplayName = "ulong has the kind of long")]
    [DataRow("Tone", ProgramShape.UInt16, ProgramOp.Stelem)]
    [DataRow("Cell", ProgramShape.Reference, ProgramOp.StelemRef)]
    [DataRow("string", ProgramShape.Reference, ProgramOp.StelemRef)]
    public void ANewArrayHasTheKindOfItsEntries(string type, ProgramShape shape, ProgramOp store)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var extraction = Extract($"public static int M({type} a) {{ var x = new[] {{ a, a }}; return x.Length; }}", optimization: optimization);
            Expect.Accepted(extraction.Unsupported);
            var image = extraction.Image!;
            var code = image.Methods[0].Code.Instructions;
            Assert.AreEqual(2, code.Count(i => i.Op == store));
            Assert.AreEqual(shape, image.Entries.Single(e => e.Key == (int)code.Single(i => i.Op == ProgramOp.Newarr).Operand).Value.Shape);
            Assert.AreEqual(type == "string", image.Entries.Single().Value.Class == ProgramStrings.Class);
            StringAssert.Contains(ProgramText.Section(extraction, "M"), "  entries := [(");
        }
    }

    /// <summary>The compiler stores no zero, no false and no null, because a new array holds them already.</summary>
    [TestMethod]
    [DataRow("public static int[] M(int a) => new[] { 0, a };", 1)]
    [DataRow("public static int[] M(int a) => new[] { 0, 1, 2 };", 2)]
    [DataRow("public static Cell[] M(Cell a) => new[] { a, null };", 1)]
    [DataRow("public static int[] M(int a) => new int[256];", 0)]
    [DataRow("public static int[] M(int a) => new int[0];", 0)]
    public void DefaultValuesAreNotStored(string members, int stores)
        => Assert.AreEqual(stores, Program(members).Methods[0].Code.Instructions.Count(i => i.Op is ProgramOp.Stelem or ProgramOp.StelemRef));

    [TestMethod]
    [DataRow("public static int[] M(int a) => new int[a];", "T::M creates an array whose length is no constant from 0 to 256 (IL offset 1)")]
    [DataRow("public static int[] M(int a) => new int[257];", "T::M creates an array whose length is no constant from 0 to 256 (IL offset 5)")]
    [DataRow("public static int M(int a) => new int[2, 2].Length;", "uses an array with several dimensions::.ctor")]
    [DataRow("public static int[] M(int a) => new[] { 1, 2, 3 };", "The opcode 0xD0 at IL offset 7 is outside the profile. It stands for typeof or for a new array with three or more constants other than 0, false and null.")]
    [DataRow("public static bool[] M(int a) => new[] { true, true, true };", "a new array with three or more constants")]
    [DataRow("public static int M(int[] a) { a[0]++; return a[0]; }", "The opcode 0x8F at IL offset 2 is outside the profile. It takes the address of an entry of an array")]
    [DataRow("public static Point[] M(Point a) => new[] { a };", "The opcode 0xA4 at IL offset 9 is outside the profile. It reads or stores an entry of an array whose type is a struct.")]
    [DataRow("public static int?[] M(int a) => new int?[2];", "T::M creates an array of arrays or generic types (IL offset 1)")]
    [DataRow("public static Point[] M(int a) => new Point[2];", "T::M creates an array of Point (IL offset 1); a new array holds integers, bool, enums, strings or objects of a class of the assembly.")]
    [DataRow("public static double[] M(int a) => new double[2];", "T::M creates an array of System.Double (IL offset 1)")]
    [DataRow("public static object[] M(int a) => new object[2];", "T::M creates an array of System.Object (IL offset 1)")]
    [DataRow("public static Version[] M(int a) => new Version[2];", "T::M creates an array of System.Version (IL offset 1)")]
    [DataRow("public static DayOfWeek[] M(int a) => new DayOfWeek[2];", "T::M creates an array of System.DayOfWeek (IL offset 1)", DisplayName = "enum of another assembly")]
    [DataRow("public static int[][] M(int a) => new int[2][];", "T::M creates an array of arrays or generic types (IL offset 1)")]
    [DataRow("public static int[] M(IEnumerable<int> a) => [1, .. a];", "which is not part of the assembly", DisplayName = "spread behind an entry")]
    [DataRow("public static IReadOnlyList<int> M(int a) => [a, a];", "which is not part of the assembly", DisplayName = "collection expression for an interface")]
    [DataRow("public static List<int> M(int a) => [a, a];", "outside the profile", DisplayName = "collection expression for a list")]
    [DataRow("public static double[] M(int a) => [];", "uses a generic method outside the profile", DisplayName = "Array.Empty of a type that is not described")]
    [DataRow("public static Version[] M(int a) => [];", "uses a generic method outside the profile", DisplayName = "Array.Empty of a type of .NET")]
    [DataRow("public static DayOfWeek[] M(int a) => [];", "uses a generic method outside the profile", DisplayName = "Array.Empty of an enum of another assembly")]
    [DataRow("public static bool M(int[] a) => a.Length > 0;", "finds other values than it needs, a length of an array that is not converted to int; C# compares it with 0 like that, so write a.Length < 1 or a.Length >= 1 (IL offset 3)")]
    [DataRow("public static int M(int[] a) => a.Length != 0 ? 1 : 2;", "write a.Length < 1 or a.Length >= 1 (IL offset 2)")]
    [DataRow("public static bool M(int[] a) => a.Length == 0;", "write a.Length < 1 or a.Length >= 1 (IL offset 3)")]
    public void OtherWaysToAnArrayAreRefused(string members, string reason)
    {
        var extraction = Extract(members);
        Assert.IsNull(extraction.Image);
        StringAssert.Contains(extraction.Unsupported, reason);
    }

    [TestMethod]
    [DataRow("a.Length < 1")]
    [DataRow("a.Length >= 1")]
    [DataRow("0 == (long)a.Length", DisplayName = "converted")]
    public void ALengthThatIsConvertedIsANumber(string condition) => Program($"public static bool M(int[] a) => {condition};");

    /// <summary>
    /// A string that comes out of an array is a string, so that nobody compares references to it: .NET shares the literals, the model makes an object for each. An array of
    /// strings goes nowhere where its entries would lose that.
    /// </summary>
    [TestMethod]
    [DataRow("public static bool M(int a) { var x = new[] { \"a\", \"a\" }; return (object)x[0] == (object)x[1]; }", DisplayName = "references to entries compared")]
    [DataRow("static bool S(object[] x) => x[0] == x[1]; public static bool M(string a) => S(new[] { a, a });", DisplayName = "as object[] in a call that reads the entries")]
    [DataRow("static bool S(Leaf[] x) => x[0] == null; public static object M(Box a, bool b) { if (b) return a.Names; return S(a.Leaves) ? a : null; }", DisplayName = "handed on by a program that reads entries of another array")]
    [DataRow("public static bool M(int a) { object[] x = new Cell[1]; x[0] = \"a\"; return true; }", DisplayName = "a string into another array")]
    [DataRow("public static object M(string[] a) => a[0];", DisplayName = "an entry as an object")]
    public void AStringStaysAStringInAnArray(string members)
    {
        // The contract names a string, so that strings are described.
        StringAssert.Contains(Extract(members, [ProgramStrings.Value]).Unsupported, "finds other values than it needs, or one of a type outside the profile");
    }

    /// <summary>The array itself is an object like any other: it may be handed on and compared, as long as the program reads no entry of an array of other objects.</summary>
    [TestMethod]
    [DataRow("public static object[] M(string a) { object[] x = new[] { a, a }; return x; }", DisplayName = "as object[]")]
    [DataRow("public static bool M(string a) { var c = new Box(); c.Any = new[] { a }; return true; }", DisplayName = "as object[] in a field")]
    [DataRow("static bool S(IReadOnlyList<string> x) => x == null; public static bool M(Box a) => S(a.Names);", DisplayName = "as an interface in a call")]
    [DataRow("public static object M(string[] a) => a;", DisplayName = "as object")]
    [DataRow("public static bool M(Box a, Box b) => ReferenceEquals(a.Names, b.Names);", DisplayName = "two of them compared")]
    [DataRow("public static int M(Box a, Box b) { if ((object)a.Names != b.Names) return 1; return 2; }", DisplayName = "two of them compared for a jump")]
    [DataRow("public static bool M(Leaf a) { var x = new[] { a }; var y = new[] { \"a\" }; return (object)x == (object)y; }", DisplayName = "compared with another array")]
    [DataRow("public static bool M(string[] a) => a == Array.Empty<string>();", DisplayName = "compared with Array.Empty")]
    [DataRow("static bool S(string[] x) => x == null; public static bool M(string[] a) { Func<string[], bool> f = S; return f(a); }", DisplayName = "through a delegate")]
    public void AnArrayOfStringsIsAnObject(string members)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            Expect.Accepted(Extract(members, [ProgramStrings.Value], optimization).Unsupported);
        }
    }

    /// <summary>
    /// The runtime asks for access to the type arguments as well. C# does not write such code; here a nested type becomes private afterwards.
    /// </summary>
    [TestMethod]
    [DataRow("a > 7 && Array.Empty<Outer.P>() == null", DisplayName = "Array.Empty")]
    [DataRow("a > 7 && Array.Empty<Holder<Outer.P>>() == null", DisplayName = "argument of an argument")]
    [DataRow("a > 7 && new Outer.P[1] == null", DisplayName = "new array")]
    [DataRow("a > 7 && new List<Outer.P>(a).Count == 7", DisplayName = "member of a generic type")]
    [DataRow("a > 7 && Enumerable.SequenceEqual<Outer.P>(null, null, null)", DisplayName = "SequenceEqual")]
    public void ATypeWithoutAccessIsRefused(string expression)
    {
        var image = TestAssemblies.Compile("Extract", $"{Types}\npublic class Holder<X> {{ }}\npublic class Outer {{ public sealed class P {{ }} }}\npublic static class T {{ public static bool M(int a) => {expression}; }}\n");
        var hidden = ImageChanges.WithTypeFlag(image, "P", TypeAttributes.NestedPrivate);

        StringAssert.Contains(Read(hidden).Unsupported, "T::M has no access to Outer/P (IL offset ");
        Assert.DoesNotContain("has no access", Read(image).Unsupported ?? "", "Neighbouring case.");
        var thrown = Assert.ThrowsExactly<TargetInvocationException>(() => Assembly.Load(hidden).GetType("T")!.GetMethod("M")!.Invoke(null, [8]));
        Assert.IsTrue(thrown.InnerException is MethodAccessException or TypeAccessException, thrown.InnerException?.Message);
    }

    [TestMethod]
    public void OneArrayEmptyIsOneStatic()
    {
        var image = Program("public static int[] M(bool a) => a ? [] : Array.Empty<int>();");
        var empty = image.Statics.Single();
        Assert.AreEqual(ProgramKind.Int32, empty.Empty);
        Assert.AreEqual(2, image.Methods[0].Code.Instructions.Count(i => i.Op == ProgramOp.Ldsfld && i.Operand == empty.Token));
        Assert.AreEqual(ProgramStrings.Class, Program("public static string[] M(bool a) => [];").Statics.Single().Empty!.Value.Class);
        Assert.AreEqual(ProgramKind.Int64, Program("public static ulong[] M(bool a) => [];").Statics.Single().Empty);
    }

    /// <summary>What the signature and a field say about an array: only what every array that can stand there has in common (ECMA-335 I.8.7.1).</summary>
    [TestMethod]
    public void AnArrayFromOutsideHasOnlyTheKindEveryOneOfItsTypeHas()
    {
        FieldName Box(string name) => new("Box", name);
        var extraction = Extract("public static int M(Box a) => 1;", [Box("Names"), Box("Cells"), Box("Leaves"), Box("Letters"), Box("Large"), Box("Shorts"), Box("Any")]);
        ProgramKind Kind(string name) => extraction.Image!.Fields.Single(f => f.Token == extraction.Named[Box(name)]).Kind;
        Assert.AreEqual(ProgramKind.ArrayOf(ProgramKind.Of(ProgramStrings.Class)), Kind("Names"));
        Assert.AreEqual(ProgramKind.Object, Kind("Cells"), "It may be a Leaf[].");
        Assert.AreEqual(ProgramShape.Array, Kind("Leaves").Shape);
        Assert.AreEqual(ProgramShape.UInt16, Kind("Letters").Element.Shape);
        Assert.AreEqual(ProgramKind.ArrayOf(ProgramKind.Int32), Kind("Large"));
        Assert.AreEqual(ProgramKind.Object, Kind("Shorts"), "It may be a ushort[].");
        Assert.AreEqual(ProgramKind.Object, Kind("Any"));
    }

    [TestMethod]
    public void AStepNeedsNoField()
    {
        var extraction = Extract("public static int[] M(int a) => new[] { a };", [new FieldName("[]", "Length"), new FieldName("[]", "7")]);
        Expect.Accepted(extraction.Unsupported);
        Assert.IsEmpty(extraction.Image!.Fields);
        Assert.AreEqual(ProgramArrays.Length, extraction.Named[new FieldName("[]", "Length")]);
        Assert.AreEqual(ProgramArrays.Entry(7), extraction.Named[new FieldName("[]", "7")]);
    }

    /// <summary>A program that makes an array is not proven by going through the values of its parameters: its run depends on the heap.</summary>
    [TestMethod]
    public void AProgramWithANewArrayIsNotTheSameOnEveryHeap()
    {
        Assert.IsFalse(SmallRanges.IsFree(Program("public static bool M(bool a) { var x = new[] { a }; return x[0]; }")));
        Assert.IsFalse(SmallRanges.IsFree(Program("public static int M(bool a) => new int[2].Length;")));
        Assert.IsTrue(SmallRanges.IsFree(Program("public static bool M(bool a) => !a;")), "Neighbouring case.");
    }
}
