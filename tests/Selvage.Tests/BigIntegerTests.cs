using System.Numerics;

namespace Selvage.Tests;

/// <summary>
/// <c>BigInteger</c> (ADR-36): which members get into the tables of a program and which are refused, and the numbers the search tries. Whether the model
/// computes what the runtime computes is shown by the end-to-end test <c>ProgramModelTests</c>.
/// </summary>
[TestClass]
public sealed class BigIntegerTests
{
    private const string Types = """
        using System; using System.Numerics; using System.Collections.Generic;
        public sealed class Box { public BigInteger N; public BigInteger? M; public static BigInteger S; }
        public struct Pair { public BigInteger N; }
        """;

    private static byte[] Compile(string members, string types = Types, params byte[][] references)
        => TestAssemblies.Compile("Numbers", $"{types}\npublic static class T {{ {members} }}\n", references: references);

    private static ProgramExtraction Extract(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        return ProgramExtractor.Extract(image, token, [], texts: IrText.Number);
    }

    [TestMethod]
    [DataRow("public static BigInteger M() => BigInteger.Zero;", ".const 0")]
    [DataRow("public static BigInteger M() => BigInteger.One;", ".const 1")]
    [DataRow("public static BigInteger M() => default;", ".const 0", DisplayName = "initobj")]
    [DataRow("public static BigInteger M(int a) => a;", ".ofInt false")]
    [DataRow("public static BigInteger M(long a) => a;", ".ofInt true")]
    [DataRow("public static int M(BigInteger a) => (int)a;", ".toInt false")]
    [DataRow("public static long M(BigInteger a) => (long)a;", ".toInt true")]
    [DataRow("public static BigInteger M(BigInteger a) => -a;", ".neg")]
    [DataRow("public static BigInteger M(BigInteger a) => a + a;", ".add")]
    [DataRow("public static BigInteger M(BigInteger a) => a - a;", ".sub")]
    [DataRow("public static BigInteger M(BigInteger a) => a * a;", ".mul")]
    [DataRow("public static bool M(BigInteger a) => a.IsZero;", ".is 0")]
    [DataRow("public static bool M(Box a) => a.N.IsOne;", ".is 1")]
    [DataRow("public static bool M(BigInteger a, BigInteger b) => a == b;", ".compare .eq false false")]
    [DataRow("public static bool M(BigInteger a, long b) => a != b;", ".compare .ne false true")]
    [DataRow("public static bool M(long a, BigInteger b) => a < b;", ".compare .lt true false")]
    [DataRow("public static bool M(BigInteger a, BigInteger b) => a <= b;", ".compare .le false false")]
    [DataRow("public static bool M(BigInteger a, long b) => a > b;", ".compare .gt false true")]
    [DataRow("public static bool M(long a, BigInteger b) => a >= b;", ".compare .ge true false")]
    public void DescribedMemberIsInTheTableWithItsOperation(string members, string operation)
    {
        var extraction = Extract(Compile(members));
        Assert.IsNull(extraction.Unsupported);
        var external = extraction.Image!.Externals.Single();
        Assert.AreEqual((ExternalKind.BigInteger, operation), (external.Kind, external.Operation));
        Assert.IsFalse(extraction.Image.Methods.SelectMany(m => m.Code.Instructions).Any(i => ProgramAddresses.IsAddress(i.Op)), "No address is left.");
        var text = ProgramText.Section(extraction, "M");
        StringAssert.Contains(text, $".big ({operation})");
        StringAssert.Contains(text, "-- System.Runtime.Numerics, ");
    }

    [TestMethod]
    [DataRow("public static BigInteger M(BigInteger a) => a / 2;", "uses System.Numerics.BigInteger::op_Division, which is not part of the assembly", DisplayName = "division")]
    [DataRow("public static BigInteger M(BigInteger a) => a % 2;", "uses System.Numerics.BigInteger::op_Modulus, which is not part of the assembly", DisplayName = "remainder")]
    [DataRow("public static BigInteger M(BigInteger a) => a << 1;", "uses System.Numerics.BigInteger::op_LeftShift, which is not part of the assembly", DisplayName = "shift")]
    [DataRow("public static BigInteger M(BigInteger a) => BigInteger.Pow(a, 2);", "uses System.Numerics.BigInteger::Pow, which is not part of the assembly", DisplayName = "Pow")]
    [DataRow("public static BigInteger M(string a) => BigInteger.Parse(a);", "uses System.Numerics.BigInteger::Parse, which is not part of the assembly", DisplayName = "Parse")]
    [DataRow("public static BigInteger M() => BigInteger.MinusOne;", "uses System.Numerics.BigInteger::get_MinusOne, which is not part of the assembly", DisplayName = "another constant")]
    [DataRow("public static BigInteger M(BigInteger a) { a++; return a; }", "uses System.Numerics.BigInteger::op_Increment, which is not part of the assembly", DisplayName = "increment")]
    [DataRow("public static BigInteger M(int a) => new BigInteger(a);", "uses System.Numerics.BigInteger::.ctor, but its type is a struct in .NET", DisplayName = "constructor")]
    [DataRow("public static bool M(BigInteger a, ulong b) => a == b;", "uses System.Numerics.BigInteger::op_Equality, which is not part of the assembly", DisplayName = "comparison with ulong")]
    [DataRow("public static BigInteger M(uint a) => a;", "uses System.Numerics.BigInteger::op_Implicit, which is not part of the assembly", DisplayName = "conversion from uint")]
    [DataRow("public static uint M(BigInteger a) => (uint)a;", "uses System.Numerics.BigInteger::op_Explicit, which is not part of the assembly", DisplayName = "conversion to uint")]
    [DataRow("public static short M(BigInteger a) => (short)a;", "uses System.Numerics.BigInteger::op_Explicit, which is not part of the assembly", DisplayName = "conversion to short")]
    [DataRow("public static string M(BigInteger a) => a.ToString();", "through its type (constrained.", DisplayName = "ToString")]
    [DataRow("public static int M(BigInteger a) => a.GetHashCode();", "through its type (constrained.", DisplayName = "GetHashCode")]
    [DataRow("public static bool M(BigInteger a) => a.IsEven;", "for something else than reading a struct of the assembly or a Nullable<T> of an integer type, bool or an enum, asking a BigInteger for IsZero or IsOne, or making a decimal (IL offset 0)", DisplayName = "another property")]
    [DataRow("public static bool M(BigInteger a) => a.Equals(a);", "asking a BigInteger for IsZero or IsOne, or making a decimal (IL offset 0)", DisplayName = "Equals")]
    [DataRow("public static BigInteger M(BigInteger? a) => a ?? 0;", "outside the profile", DisplayName = "Nullable")]
    [DataRow("public static BigInteger M(BigInteger[] a) => a[0];", "opcode 0xA3", DisplayName = "array")]
    [DataRow("public static BigInteger M(List<BigInteger> a) => a[0];", "is not part of the assembly", DisplayName = "list")]
    [DataRow("public static BigInteger M() => Box.S;", "uses the static field Box::S", DisplayName = "static field")]
    [DataRow("public static object M(BigInteger a) => a;", "opcode 0x8C", DisplayName = "boxed")]
    public void NeighbourIsRefusedByItsName(string members, string reason)
    {
        var extraction = Extract(Compile(members));
        Assert.IsNull(extraction.Image);
        StringAssert.Contains(extraction.Unsupported, reason);
    }

    /// <summary>The assembly has the name of the one of .NET but not its key.</summary>
    [TestMethod]
    public void TypeOfTheSameNameFromAnotherAssemblyIsNoBigInteger()
    {
        var platform = TestAssemblies.Runtime.Where(r => Path.GetFileName(r.Display) != "System.Runtime.Numerics.dll").ToList();
        byte[] Emit(string name, string source, params MetadataReference[] others)
        {
            using var stream = new MemoryStream();
            var result = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], [.. platform, .. others], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(stream);
            Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
            return stream.ToArray();
        }

        var library = Emit("System.Runtime.Numerics", "namespace System.Numerics { public struct BigInteger { public int A; public static BigInteger operator +(BigInteger a, BigInteger b) => a; } }");
        const string add = "using System.Numerics; public static class T { public static BigInteger M(BigInteger a) => a + a; }";
        var extraction = Extract(Emit("Foreign", add, MetadataReference.CreateFromImage(library)));
        Assert.IsNull(extraction.Image);
        StringAssert.Contains(extraction.Unsupported, "one of a type outside the profile");
        Assert.IsNotNull(Extract(Emit("Foreign", add, MetadataReference.CreateFromFile(typeof(BigInteger).Assembly.Location))).Image, "Neighbouring case: that of .NET.");
    }

    [TestMethod]
    public void MemberNeedsItsWholeSignature()
    {
        static string? Operation(string name, bool instance, ProgramShape returns, params ProgramShape[] parameters) => ProgramBigInteger.Member(name, instance, returns, parameters)?.Operation;
        const ProgramShape big = ProgramShape.BigInteger;
        Assert.AreEqual(".add", Operation("op_Addition", false, big, big, big));
        Assert.IsNull(Operation("op_Addition", false, big, big, ProgramShape.Int64));
        Assert.IsNull(Operation("op_Addition", true, big, big, big));
        Assert.IsNull(Operation("op_Explicit", false, ProgramShape.Bool, big));
        Assert.IsNull(Operation("get_IsZero", false, ProgramShape.Bool));
        Assert.IsNull(Operation("op_LessThan", false, ProgramShape.Bool, ProgramShape.Int64, ProgramShape.Int64));
        Assert.IsNull(Operation("op_LessThan", false, big, big, big));
        Assert.IsNull(Operation("op_BitwiseAnd", false, ProgramShape.Bool, big, big));
        CollectionAssert.AreEqual(new[] { ProgramShape.BigInteger }, ProgramBigInteger.Member("get_IsOne", true, ProgramShape.Bool, [])!.Parameters.Select(p => p.Shape).ToArray(), "The value it is asked on.");
    }

    /// <summary>A path on which a BigInteger meets a long, and an address that is not used at once.</summary>
    [TestMethod]
    public void BigIntegerIsNoNumberOfTheStack()
    {
        ProgramAnalysis Analyze(ProgramKind parameter, params byte[] il)
        {
            byte[] body = [(byte)(il.Length << 2 | 2), .. il];
            var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [parameter], ProgramKind.Int32, 0, [], body, ProgramDecoder.Decode(body, false).Code!, "T::M");
            return ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], []));
        }

        var big = new ProgramKind(ProgramShape.BigInteger);
        Assert.IsNotNull(Analyze(big, 0x02, 0x02, 0xFE, 0x01, 0x2A).Invalid, "ceq");
        Assert.IsNull(Analyze(ProgramKind.Int64, 0x02, 0x02, 0xFE, 0x01, 0x2A).Invalid);
        Assert.IsNotNull(Analyze(big, 0x02, 0x69, 0x2A).Invalid, "conv.i4");
        Assert.IsNotNull(Analyze(big, 0x02, 0x2D, 0x00, 0x16, 0x2A).Invalid, "brtrue");
        Assert.IsNull(Analyze(big, 0x02, 0x26, 0x16, 0x2A).Invalid, "pop takes every value.");
    }

    /* The search */

    private static IrRule Rule(IrExpr? requires, params IrType[] parameters) => new("R", new IrTarget("A", "T", "M", parameters, IrType.BigInteger), requires, IrExpr.Bool(true));

    [TestMethod]
    public void NumbersBehindTheLimitsOfIntAndLongAreTried()
    {
        var a = IrExpr.Param(0, IrType.BigInteger);
        var far = BigInteger.One << 70;
        var rule = Rule(IrExpr.Binary(IrOp.Lt, IrType.Bool, false, a, IrExpr.Const(IrType.BigInteger, far.ToString(CultureInfo.InvariantCulture))), IrType.BigInteger);
        var tried = Prober.Candidates(rule, [], code: [4711]).Select(c => BigInteger.Parse(c[0], CultureInfo.InvariantCulture)).ToList();
        CollectionAssert.IsSubsetOf(new[] { 0, 1, -1, int.MaxValue, int.MaxValue + 1L, int.MinValue, int.MinValue - 1L, long.MaxValue, long.MaxValue + BigInteger.One, long.MinValue, long.MinValue - BigInteger.One, far, far - 1, far + 1, 4711 }, tried);
        Assert.AreEqual(BigInteger.Zero, tried[0], "The smallest amount comes first.");
        CollectionAssert.AllItemsAreUnique(tried);
        Assert.IsNull(SmallRanges.Of(rule), "There is no end to the numbers.");
        Assert.IsNull(SmallRanges.Of(Rule(null, IrType.Bool, IrType.BigInteger)));
        Assert.IsNotNull(SmallRanges.Of(Rule(null, IrType.Bool)));
    }

    [TestMethod]
    [DataRow("1267650600228229401496703205377", "-3", true)]
    [DataRow("1,5", "0", false)]
    [DataRow("+1", "0", false)]
    [DataRow("0", "-0", false)]
    [DataRow("true", "0", false)]
    public void ExampleNeedsAPlainNumber(string argument, string expect, bool readable)
        => Assert.AreEqual(readable, Prober.UnreadableExample(new IrTarget("A", "T", "M", [IrType.BigInteger], IrType.BigInteger), [new CatalogExample { Args = [argument], Expect = expect }]) is null);

    [TestMethod]
    public void SolverSaysNothingAboutABigInteger()
    {
        IrSlot[] parameters = [IrSlot.Of(IrType.BigInteger), IrSlot.Of(IrType.Bool), IrSlot.Of(IrType.Int32)];
        CollectionAssert.AreEqual(new[] { "0", "true", "5" }, Prober.Suggested(new Dictionary<int, ulong> { [1] = 1, [2] = 5 }, parameters)!.ToArray());
        Assert.IsNull(Prober.Suggested(new Dictionary<int, ulong> { [1] = 2 }, parameters), "Neighbouring case: 2 is no bool.");
    }

    [TestMethod]
    [DoNotParallelize]
    public void ChildProcessReadsAndWritesNumbersWithoutAWidth()
    {
        // The DLL stays loaded in this process, and Windows deletes no loaded file: a fixed place that the next run overwrites.
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "probe-numbers")).FullName;
        var dll = Path.Combine(directory, "Numbers.dll");
        File.WriteAllBytes(dll, Compile("public static BigInteger Next(BigInteger a) => a - 1; public static int Cut(BigInteger a) => (int)a;"));
        var input = Path.Combine(directory, "input.txt");
        File.WriteAllLines(input, ["0", "-9223372036854775809", "9223372036854775807"]);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            // A culture that writes the sign another way changes nothing.
            var other = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            other.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = other;
            string Run(string name)
            {
                using var state = new ProcessState();
                Assert.AreEqual(0, Prober.RunChild([dll, "T", name, "Numerics.BigInteger", input]), state.Error);
                return state.Out;
            }

            Assert.AreEqual("ok -1\nok -9223372036854775810\nok 9223372036854775806\n", Run("Next").ReplaceLineEndings("\n"));
            Assert.AreEqual("ok 0\nthrow System.OverflowException\nthrow System.OverflowException\n", Run("Cut").ReplaceLineEndings("\n"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>A rule about an object: the field gets numbers beyond long where the precondition asks for them.</summary>
    [TestMethod]
    public void FieldIsFilledWithNumbersBeyondLong()
    {
        var image = Compile("public static bool M(Box b, BigInteger a) => b.N > a;");
        var field = new IrField("Box", "N");
        var token = 0;
        using (var pe = new PEReader(new MemoryStream(image, writable: false)))
        {
            var md = pe.GetMetadataReader();
            token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        }

        var program = ProgramExtractor.Extract(image, token, [new FieldName("Box", "N")]).Image!;
        Assert.AreEqual(ProgramShape.BigInteger, program.Fields.Single().Kind.Shape);
        var above = IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Param(1, IrType.BigInteger), IrExpr.Const(IrType.BigInteger, "9223372036854775807"));
        var there = IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool));
        var rule = new IrRule("R", new IrTarget("Numbers", "T", "M", false, [IrSlot.Class("Box"), IrSlot.Of(IrType.BigInteger)], IrSlot.Of(IrType.Bool)),
            IrExpr.Binary(IrOp.And, IrType.Bool, false, there, above), IrExpr.Bool(true),
            [IrObservation.IsNull(new IrPlace(0, [], true)), IrObservation.Value(new IrPlace(0, [field], true), IrType.BigInteger)]);
        var values = ObjectProber.Candidates(rule, program, ["b", "a"]).Select(c => c.Input.Objects[0].Fields["Box::N"]).Distinct().ToList();
        CollectionAssert.Contains(values, "9223372036854775808");
        Assert.IsTrue(values.All(v => BigInteger.Parse(v, CultureInfo.InvariantCulture) > long.MaxValue));
    }

    /* The approved contract */

    [TestMethod]
    public void RecordedContractWithABigIntegerIsReadBack()
    {
        var sum = IrExpr.Binary(IrOp.Add, IrType.BigInteger, false, IrExpr.Param(0, IrType.BigInteger), IrExpr.WidenBig(IrExpr.Param(1, IrType.Int64)));
        var rule = new IrRule("R", new IrTarget("A", "T", "M", [IrType.BigInteger, IrType.Int64], IrType.BigInteger), null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.BigInteger), sum));
        var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule))!;
        Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read));
        Assert.IsTrue(read.HasExact);
        Assert.AreEqual(IrType.BigInteger, read.Target.Declared[0].Scalar);

        var less = new IrRule("R", rule.Target, null, IrExpr.Binary(IrOp.Ge, IrType.Bool, false, IrExpr.Result(IrType.BigInteger), sum));
        StringAssert.StartsWith(ContractComparison.Weaker(rule, less, ["a", "b"]), "It is weaker: for the input (a = 0, b = ");
        Assert.IsNull(ContractComparison.Weaker(less, rule, ["a", "b"]));
    }

    [TestMethod]
    public void SignatureOfTheDllNamesTheType()
    {
        var (parameters, returns, _, method) = MethodSignature.Parse("System.Boolean T::M(System.Numerics.BigInteger,System.Int32)");
        CollectionAssert.AreEqual(new[] { IrType.BigInteger, IrType.Int32 }, parameters!.ToArray());
        Assert.AreEqual((IrType.Bool, "M"), (returns, method));
        Assert.IsNull(MethodSignature.Parse("System.Boolean T::M(System.Numerics.Complex)").Parameters);
    }
}
