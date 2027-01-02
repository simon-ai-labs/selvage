namespace Selvage.Tests;

/// <summary>What the DLL itself says about enums, and how the search for counterexamples uses it.</summary>
[TestClass]
public sealed class EnumFactTests
{
    private const string Source = """
        namespace N
        {
            public enum Color { Red, Green = 5, Low = -2 }
            public enum Wide : long { Zero, Far = 10000000000 }
            public enum Small : byte { A }
            public class Outer { public enum Inner { One = 1 } }
            public static class T
            {
                public static Color Next(Color c) => c == Color.Red ? Color.Green : c;
                public static Wide Same(Wide w, Outer.Inner i) => w;
            }
        }
        """;

    private static string _directory = "";
    private static string _dll = "";

    [ClassInitialize]
    public static void Initialize(TestContext context)
    {
        _directory = Directory.CreateTempSubdirectory("selvage-enum").FullName;
        _dll = Path.Combine(_directory, "Enums.dll");
        File.WriteAllBytes(_dll, TestAssemblies.Compile("Enums", Source));
    }

    [ClassCleanup]
    public static void Cleanup() => Directory.Delete(_directory, recursive: true);

    [TestMethod]
    public void EnumsAreReadFromTheDll()
    {
        var facts = AssemblyInspector.Inspect(_dll);

        CollectionAssert.AreEquivalent(new[] { "N.Color", "N.Wide", "N.Outer/Inner", "N.Small" }, facts.Enums.Keys.ToArray());
        Assert.AreEqual("System.Byte", facts.Enums["N.Small"].Underlying);
        Assert.AreEqual("System.Int32", facts.Enums["N.Color"].Underlying);
        CollectionAssert.AreEqual(new[] { 0L, 5L, -2L }, facts.Enums["N.Color"].Values.ToArray());
        Assert.AreEqual("System.Int64", facts.Enums["N.Wide"].Underlying);
        CollectionAssert.AreEqual(new[] { 0L, 10_000_000_000L }, facts.Enums["N.Wide"].Values.ToArray());
        Assert.IsNotNull(AssemblyInspector.Resolve(facts, "N.Color N.T::Next(N.Color)").Subject);
    }

    [TestMethod]
    public void SignatureUsesTheUnderlyingTypeOfTheDll()
    {
        const string signature = "N.Wide N.T::Same(N.Wide,N.Outer/Inner)";
        var parsed = MethodSignature.Parse(signature, AssemblyInspector.Inspect(_dll).Enums);

        CollectionAssert.AreEqual(new[] { IrType.Int64, IrType.Int32 }, parsed.Parameters!.ToArray());
        Assert.AreEqual(IrType.Int64, parsed.Returns);
        Assert.IsNull(MethodSignature.Parse(signature).Parameters, "Without the DLL an enum name is no known type.");
        Assert.AreEqual(IrType.Int32, MethodSignature.Parse("System.Boolean N.T::M(N.Small)", AssemblyInspector.Inspect(_dll).Enums).Parameters!.Single(), "A contract computes with a byte as int.");
    }

    private static async Task<string> ProbeAsync(string method, string[] types, params string[][] inputs)
    {
        var (outcomes, error, _) = await Prober.ExecuteAsync(_dll, "N.T", method, types, inputs, _directory, TimeSpan.FromMinutes(1), CancellationToken.None);
        return error ?? string.Join(" ", outcomes!.Select(o => o.Text));
    }

    [TestMethod]
    public async Task ProbeRunsMethodsWithEnumsAlsoForValuesWithoutAName()
    {
        Assert.AreEqual("5 5 77", await ProbeAsync("Next", ["N.Color"], ["0"], ["5"], ["77"]));
        Assert.AreEqual("10000000000", await ProbeAsync("Same", ["N.Wide", "N.Outer/Inner"], ["10000000000", "1"]));
        StringAssert.Contains(await ProbeAsync("Next", ["N.T"], ["0"]), "Unknown type N.T");
    }

    [TestMethod]
    public void TrialInputsContainEveryMemberAndValuesWithoutAName()
    {
        var rule = new IrRule("R01", new IrTarget("Enums", "N.T", "M", [IrType.Int32, IrType.Int32], IrType.Int32), null, IrExpr.Bool(true));

        var inputs = Prober.Candidates(rule, [], members: [[0, 4711, -2], []]);

        Assert.Contains(i => i[0] == "4711", inputs, "The member is tried although no contract mentions it.");
        Assert.Contains(i => i[0] == "2147483647", inputs);
        Assert.DoesNotContain(i => i[1] == "4711", inputs, "It belongs to the first parameter only.");
    }

    private const string Domain = "namespace D { public enum Outcome { Ok, Missing = 5 } public enum Small : byte { A } public enum Both { X } public class Order { public enum Kind : long { Big = 10000000000 } } }";

    private const string User = """
        namespace N
        {
            public static class T
            {
                public static D.Outcome Next(D.Outcome o, D.Order.Kind k) => o == D.Outcome.Ok ? D.Outcome.Missing : o;
                public static bool Tiny(D.Small s) => true;
                public static bool Day(System.DayOfWeek d) => true;
            }
        }
        """;

    /// <summary>A DLL that takes its enums from Domain.dll, which lies next to it or not.</summary>
    private static string WithDomain(byte[]? neighbour, string source = User)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_directory, Guid.NewGuid().ToString("N"))).FullName;
        var dll = Path.Combine(directory, "User.dll");
        File.WriteAllBytes(dll, TestAssemblies.Compile("User", source, references: [TestAssemblies.Compile("Domain", Domain)]));
        if (neighbour is not null)
        {
            File.WriteAllBytes(Path.Combine(directory, "Domain.dll"), neighbour);
        }

        return dll;
    }

    [TestMethod]
    public void EnumsOfAReferencedAssemblyAreReadFromTheDllNextToIt()
    {
        var facts = AssemblyInspector.Inspect(WithDomain(TestAssemblies.Compile("Domain", Domain)));

        CollectionAssert.AreEquivalent(new[] { "D.Outcome", "D.Order/Kind", "D.Small" }, facts.Enums.Keys.ToArray(), "None of .NET itself.");
        Assert.AreEqual("Domain.dll", facts.Enums["D.Outcome"].File);
        Assert.AreEqual("System.Int64", facts.Enums["D.Order/Kind"].Underlying);
        CollectionAssert.AreEqual(new[] { "Ok", "Missing" }, facts.Enums["D.Outcome"].Names.ToArray());
        CollectionAssert.AreEqual(new[] { 0L, 5L }, facts.Enums["D.Outcome"].Values.ToArray());
        Assert.IsNull(AssemblyInspector.Inspect(_dll).Enums["N.Color"].File, "An own enum needs no other file.");
    }

    [TestMethod]
    public void WithoutAReadableDllNextToItAnEnumStaysUnknown()
    {
        Assert.IsEmpty(AssemblyInspector.Inspect(WithDomain(null)).Enums);
        Assert.IsEmpty(AssemblyInspector.Inspect(WithDomain(TestAssemblies.NativeImage())).Enums);
        Assert.IsEmpty(AssemblyInspector.Inspect(WithDomain(TestAssemblies.Compile("Domain", "public class Empty { }"))).Enums);
    }

    [TestMethod]
    public void NameThatAlsoStandsForAnOwnTypeIsNotUsed()
    {
        const string both = "namespace D { public enum Both { Own } } namespace N { public static class T { public static D.Both M(D.Both b) => b; } }";
        var facts = AssemblyInspector.Inspect(WithDomain(TestAssemblies.Compile("Domain", Domain), both));
        Assert.IsNull(facts.Enums["D.Both"].File, "Only the own one is referred to.");
    }

    [TestMethod]
    public async Task ProbeFindsAnEnumInTheDllNextToIt()
    {
        var dll = WithDomain(TestAssemblies.Compile("Domain", Domain));

        var (outcomes, error, _) = await Prober.ExecuteAsync(dll, "N.T", "Next", ["D.Outcome", "D.Order/Kind"], [["0", "1"], ["7", "1"]], Path.GetDirectoryName(dll)!, TimeSpan.FromMinutes(1), CancellationToken.None);

        Assert.IsNull(error);
        Assert.AreEqual("5 7", string.Join(" ", outcomes!.Select(o => o.Text)));
    }

    [TestMethod]
    public void ProofTakesTheUnderlyingTypeOfAForeignEnumOnlyIfItIsGiven()
    {
        var dll = WithDomain(TestAssemblies.Compile("Domain", Domain));
        var image = File.ReadAllBytes(dll);
        var token = Convert.ToInt32(AssemblyInspector.Inspect(dll).Methods.Single(m => m.Signature.Contains("::Next(", StringComparison.Ordinal)).Token[2..], 16);

        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 0)", ProgramExtractor.Extract(image, token, [], beside: Path.GetDirectoryName(dll)).Unsupported);
        var known = ProgramExtractor.Extract(image, token, [], new Dictionary<string, ProgramKind> { ["D.Outcome"] = ProgramKind.Int32, ["D.Order/Kind"] = ProgramKind.Int64, ["D.Unused"] = ProgramKind.Int32 }, beside: Path.GetDirectoryName(dll));
        Expect.Accepted(known.Unsupported);
        CollectionAssert.AreEqual(new[] { "D.Order/Kind", "D.Outcome" }, known.ForeignEnums.ToArray(), "Only the enums the tables use.");
    }
}
