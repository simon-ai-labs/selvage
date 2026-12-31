namespace Selvage.Tests;

/// <summary>
/// <c>decimal</c> (ADR-48): which members get into the tables of a program and which are refused, and the numbers the search tries. Whether the model
/// computes what the runtime computes is shown by the end-to-end test <c>ProgramModelTests</c>. Issue 350.
/// </summary>
[TestClass]
public sealed class DecimalTests
{
    private const string Types = """
        using System; using System.Collections.Generic;
        public sealed class Box { public decimal N; public decimal? M; public static decimal S; public static readonly decimal R = 1.5m; }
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

    // issue 350
    [TestMethod]
    [DataRow("public static decimal M() => 0m;", ".decConst 0")]
    [DataRow("public static decimal M() => decimal.One;", ".decConst 10000000000000000000000000000")]
    [DataRow("public static decimal M() => -1m;", ".decConst (-10000000000000000000000000000)")]
    [DataRow("public static decimal M() => default;", ".decConst 0")]
    [DataRow("public static decimal M(decimal a) { a = default; return a; }", ".decConst 0", DisplayName = "default for a parameter")]
    [DataRow("public static decimal M(Box a) { a.N = default; return a.N; }", ".decConst 0", DisplayName = "default for a field")]
    [DataRow("public static decimal M(int a) => a;", ".decOf false")]
    [DataRow("public static decimal M(long a) => a;", ".decOf true")]
    [DataRow("public static decimal M() => 100m;", ".decNew false false", DisplayName = "constant of an int")]
    [DataRow("public static decimal M() => 100000000000m;", ".decNew true false", DisplayName = "constant of a long")]
    [DataRow("public static decimal M() => 4000000000m;", ".decNew false true", DisplayName = "constant of a uint")]
    [DataRow("public static decimal M() => 18000000000000000000m;", ".decNew true true", DisplayName = "constant of a ulong")]
    [DataRow("public static decimal M() => 19.99m;", ".decParts", DisplayName = "constant with digits behind the point")]
    [DataRow("public static decimal M() => decimal.MaxValue;", ".decParts")]
    [DataRow("public static decimal M(decimal a) => -a;", ".decNeg")]
    [DataRow("public static decimal M(decimal a) => a + a;", ".decAdd")]
    [DataRow("public static decimal M(decimal a) => a - a;", ".decSub")]
    [DataRow("public static bool M(decimal a, decimal b) => a == b;", ".decCompare .eq")]
    [DataRow("public static bool M(decimal a, decimal b) => a != b;", ".decCompare .ne")]
    [DataRow("public static bool M(decimal a, decimal b) => a < b;", ".decCompare .lt")]
    [DataRow("public static bool M(decimal a, decimal b) => a <= b;", ".decCompare .le")]
    [DataRow("public static bool M(decimal a, decimal b) => a > b;", ".decCompare .gt")]
    [DataRow("public static bool M(decimal a, decimal b) => a >= b;", ".decCompare .ge")]
    public void DescribedMemberIsInTheTableWithItsOperation(string members, string operation)
    {
        var extraction = Extract(Compile(members));
        Assert.IsNull(extraction.Unsupported);
        var external = extraction.Image!.Externals.Single();
        Assert.AreEqual((ExternalKind.Decimal, operation), (external.Kind, external.Operation));
        Assert.IsFalse(extraction.Image.Methods.SelectMany(m => m.Code.Instructions).Any(i => ProgramAddresses.IsAddress(i.Op)), "No address is left.");
        var text = ProgramText.Section(extraction, "M");
        StringAssert.Contains(text, $".big ({operation})");
        StringAssert.Contains(text, "-- System.Private.CoreLib, ");
    }

    /// <summary>C# makes a constant for a variable in place, on its address.</summary>
    // issue 350
    [TestMethod]
    public void ConstantOfAVariableIsMadeInPlace()
    {
        var extraction = Extract(Compile("public static bool M(decimal a) { decimal limit = 19.99m; for (var i = 0; i < 3; i++) { limit = limit + a; } return limit < a; }"));
        Assert.IsNull(extraction.Unsupported);
        CollectionAssert.AreEquivalent(new[] { ".decParts", ".decAdd", ".decCompare .lt" }, extraction.Image!.Externals.Select(e => e.Operation).ToArray());
        Assert.IsTrue(extraction.Image.Methods.Single().Code.Instructions.Any(i => i.Op == ProgramOp.Newobj));
        StringAssert.Contains(ProgramText.Section(extraction, "M"), ".dec");
    }

    // issue 350
    [TestMethod]
    [DataRow("public static decimal M(decimal a) => a * 2;", "uses System.Decimal::op_Multiply, which is not part of the assembly", DisplayName = "product")]
    [DataRow("public static decimal M(decimal a) => a / 2;", "uses System.Decimal::op_Division, which is not part of the assembly", DisplayName = "division")]
    [DataRow("public static decimal M(decimal a) => a % 2;", "uses System.Decimal::op_Modulus, which is not part of the assembly", DisplayName = "remainder")]
    [DataRow("public static decimal M(decimal a) => Math.Round(a, 2);", "uses System.Math::Round, which is not part of the assembly", DisplayName = "rounding")]
    [DataRow("public static decimal M(decimal a) { a++; return a; }", "uses System.Decimal::op_Increment, which is not part of the assembly", DisplayName = "increment")]
    [DataRow("public static decimal M(uint a) => a;", "uses System.Decimal::op_Implicit, which is not part of the assembly", DisplayName = "conversion from uint")]
    [DataRow("public static decimal M(double a) => (decimal)a;", "has an invalid path", DisplayName = "conversion from double")]
    [DataRow("public static decimal M(double a) => new decimal(a);", "uses System.Decimal::.ctor, but its type is a struct in .NET", DisplayName = "constructor for double")]
    [DataRow("public static int M(decimal a) => (int)a;", "uses System.Decimal::op_Explicit, which is not part of the assembly", DisplayName = "conversion to int")]
    [DataRow("public static bool M(decimal a) => a.Equals(a);", "or making a decimal (IL offset", DisplayName = "Equals")]
    [DataRow("public static byte M(decimal a) => a.Scale;", "or making a decimal (IL offset", DisplayName = "scale")]
    [DataRow("public static string M(decimal a) => a.ToString();", "outside the profile", DisplayName = "ToString")]
    [DataRow("public static decimal M(decimal? a) => a ?? 0m;", "outside the profile", DisplayName = "Nullable")]
    [DataRow("public static decimal M(decimal[] a) => a[0];", "opcode 0xA3", DisplayName = "array")]
    [DataRow("public static decimal M(List<decimal> a) => a[0];", "is not part of the assembly", DisplayName = "list")]
    [DataRow("public static decimal M() => Box.S;", "uses the static field Box::S", DisplayName = "static field")]
    [DataRow("public static decimal M() => Box.R;", "uses the static field Box::R", DisplayName = "static readonly field")]
    [DataRow("public static object M(decimal a) => a;", "opcode 0x8C", DisplayName = "boxed")]
    public void NeighbourIsRefusedByItsName(string members, string reason)
    {
        var extraction = Extract(Compile(members));
        Assert.IsNull(extraction.Image);
        StringAssert.Contains(extraction.Unsupported, reason);
    }

    // issue 350
    [TestMethod]
    public void MemberNeedsItsWholeSignature()
    {
        static string? Operation(string name, bool instance, ProgramShape? returns, params ProgramShape[] parameters) => ProgramDecimal.Member(name, instance, returns, parameters)?.Operation;
        const ProgramShape dec = ProgramShape.Decimal;
        Assert.AreEqual(".decAdd", Operation("op_Addition", false, dec, dec, dec));
        Assert.IsNull(Operation("op_Addition", false, dec, dec, ProgramShape.Int64));
        Assert.IsNull(Operation("op_Addition", true, dec, dec, dec));
        Assert.IsNull(Operation("op_Explicit", false, ProgramShape.Int32, dec));
        Assert.IsNull(Operation(".ctor", false, null, ProgramShape.Int32));
        Assert.IsNull(Operation(".ctor", true, null, dec));
        Assert.IsNull(Operation("op_LessThan", false, ProgramShape.Bool, ProgramShape.Int64, dec));
        Assert.IsNull(Operation("op_LessThan", false, dec, dec, dec));
        Assert.IsNull(Operation("Equals", false, ProgramShape.Bool, dec, dec));
        Assert.IsNull(ProgramDecimal.Field(1, "MaxValue"));
        Assert.IsTrue(ProgramDecimal.Makes(ProgramDecimal.Member(".ctor", true, null, [ProgramShape.Int32])!));
        Assert.IsFalse(ProgramDecimal.Makes(ProgramDecimal.Member("op_Implicit", false, dec, [ProgramShape.Int32])!));
        Assert.IsFalse(ProgramDecimal.Makes(ProgramDecimal.Empty(1)));
    }

    /// <summary>A path on which a decimal meets a number or a BigInteger.</summary>
    // issue 350
    [TestMethod]
    public void DecimalIsNoNumberOfTheStack()
    {
        static string? Invalid(ProgramKind parameter, ProgramKind returns, params byte[] il)
        {
            byte[] body = [(byte)(il.Length << 2 | 2), .. il];
            var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [parameter], returns, 0, [], body, ProgramDecoder.Decode(body, false).Code!, "T::M");
            return ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], [])).Invalid;
        }

        var dec = new ProgramKind(ProgramShape.Decimal);
        Assert.IsNotNull(Invalid(dec, ProgramKind.Int32, 0x02, 0x02, 0xFE, 0x01, 0x2A), "ceq");
        Assert.IsNotNull(Invalid(dec, new ProgramKind(ProgramShape.BigInteger), 0x02, 0x2A));
        Assert.IsNull(Invalid(dec, dec, 0x02, 0x2A));
    }

    /* The search */

    private static IrRule Rule(IrExpr? requires, params IrType[] parameters) => new("R", new IrTarget("A", "T", "M", parameters, IrType.Decimal), requires, IrExpr.Bool(true));

    // issue 350
    [TestMethod]
    public void AmountsBesideTheConstantsAndTheLimitsAreTried()
    {
        var limit = IrExpr.Const(IrType.Decimal, IrDecimal.Units(19.99m).ToString(CultureInfo.InvariantCulture));
        var rule = Rule(IrExpr.Binary(IrOp.Lt, IrType.Bool, false, IrExpr.Param(0, IrType.Decimal), limit), IrType.Decimal);
        var tried = Prober.Candidates(rule, [], code: [4711]).Select(c => c[0]).ToList();
        CollectionAssert.IsSubsetOf(new[] { "0m", "1m", "-1m", "0.01m", "0.5m", "0.0000000000000000000000000001m", "19.98m", "4711m", "-79228162514264337593543950335m" }, tried);
        Assert.AreEqual("0m", tried[0], "The smallest amount comes first.");
        CollectionAssert.AllItemsAreUnique(tried);
        var above = Rule(IrExpr.Binary(IrOp.Ge, IrType.Bool, false, IrExpr.Param(0, IrType.Decimal), limit), IrType.Decimal);
        CollectionAssert.IsSubsetOf(new[] { "19.99m", "20m", "79228162514264337593543950335m" }, Prober.Candidates(above, []).Select(c => c[0]).ToList());
        Assert.IsNull(SmallRanges.Of(rule), "Too many numbers to try each.");
        CollectionAssert.AreEqual(new[] { "0m", "true" }, Prober.Suggested(new Dictionary<int, ulong> { [1] = 1 }, [IrSlot.Of(IrType.Decimal), IrSlot.Of(IrType.Bool)])!.ToArray(), "The solver says nothing about it.");
    }

    // issue 350
    [TestMethod]
    [DataRow("19.99m", "-3m", true)]
    [DataRow("1,5m", "0m", false)]
    [DataRow("0m", "1.50m", false)]
    [DataRow("0m", "1", false)]
    [DataRow("true", "0m", false)]
    public void ExampleNeedsAPlainNumber(string argument, string expect, bool readable)
        => Assert.AreEqual(readable, Prober.UnreadableExample(new IrTarget("A", "T", "M", [IrType.Decimal], IrType.Decimal), [new CatalogExample { Args = [argument], Expect = expect }]) is null);

    // issue 350
    [TestMethod]
    [DoNotParallelize]
    public void ChildProcessReadsAndWritesDecimals()
    {
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "probe-decimals")).FullName;
        var dll = Path.Combine(directory, "Numbers.dll");
        File.WriteAllBytes(dll, Compile("public static decimal Next(decimal a) => a + 1.50m;"));
        var input = Path.Combine(directory, "input.txt");
        File.WriteAllLines(input, ["0m", "-0.25m", "79228162514264337593543950335m"]);
        using var state = new ProcessState();
        Assert.AreEqual(0, Prober.RunChild([dll, "T", "Next", "Decimal", input]), state.Error);
        Assert.AreEqual("ok 1.5m\nok 1.25m\nthrow System.OverflowException\n", state.Out.ReplaceLineEndings("\n"));
    }

    // issue 350
    [TestMethod]
    public void FieldIsFilledWithDecimals()
    {
        var image = Compile("public static bool M(Box b, decimal a) => b.N > a;", "public sealed class Box { public decimal N; }");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        var program = ProgramExtractor.Extract(image, token, [new FieldName("Box", "N")]).Image!;
        Assert.AreEqual(ProgramShape.Decimal, program.Fields.Single().Kind.Shape);
        var rule = new IrRule("R", new IrTarget("Numbers", "T", "M", false, [IrSlot.Class("Box"), IrSlot.Of(IrType.Decimal)], IrSlot.Of(IrType.Bool)),
            IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)), IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Param(1, IrType.Decimal), IrExpr.WidenDec(IrExpr.Int32(3))),
            [IrObservation.IsNull(new IrPlace(0, [], true)), IrObservation.Value(new IrPlace(0, [new IrField("Box", "N")], true), IrType.Decimal)]);
        var values = ObjectProber.Candidates(rule, program, ["b", "a"]).Select(c => c.Input.Objects[0].Fields["Box::N"]).Distinct().ToList();
        CollectionAssert.IsSubsetOf(new[] { "0m", "0.01m", "79228162514264337593543950335m" }, values);
    }

    /* The approved contract */

    // issue 350
    [TestMethod]
    public void RecordedContractWithADecimalIsReadBack()
    {
        var sum = IrExpr.Binary(IrOp.Add, IrType.Decimal, false, IrExpr.Param(0, IrType.Decimal), IrExpr.WidenDec(IrExpr.Param(1, IrType.Int64)));
        var rule = new IrRule("R", new IrTarget("A", "T", "M", [IrType.Decimal, IrType.Int64], IrType.Decimal), null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Decimal), sum));
        var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule))!;
        Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read));
        Assert.IsTrue(read.HasExact);
        Assert.AreEqual(IrType.Decimal, read.Target.Declared[0].Scalar);
        var less = new IrRule("R", rule.Target, null, IrExpr.Binary(IrOp.Ge, IrType.Bool, false, IrExpr.Result(IrType.Decimal), sum));
        StringAssert.StartsWith(ContractComparison.Weaker(rule, less, ["a", "b"]), "It is weaker: for the input (a = 0m, b = ");
        Assert.IsNull(ContractComparison.Weaker(less, rule, ["a", "b"]));
    }

    // issue 350
    [TestMethod]
    public void SignatureOfTheDllNamesTheType()
    {
        var (parameters, returns, _, method) = VerifyPipeline.ParseSignature("System.Decimal T::M(System.Decimal,System.Int32)");
        CollectionAssert.AreEqual(new[] { IrType.Decimal, IrType.Int32 }, parameters!.ToArray());
        Assert.AreEqual((IrType.Decimal, "M"), (returns, method));
        Assert.IsNull(VerifyPipeline.ParseSignature("System.Boolean T::M(System.DateTime)").Parameters);
    }
}
