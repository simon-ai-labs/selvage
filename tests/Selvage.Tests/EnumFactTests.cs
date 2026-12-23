using Selvage.Cli.Identity;
using Selvage.Cli.Pipeline;
using Selvage.Frontend.Ir;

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
    public void EnumsOverIntAndLongAreReadFromTheDll()
    {
        var facts = AssemblyInspector.Inspect(_dll);

        CollectionAssert.AreEquivalent(new[] { "N.Color", "N.Wide", "N.Outer/Inner" }, facts.Enums.Keys.ToArray(), "An enum over byte is not in the profile.");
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
        var parsed = VerifyPipeline.ParseSignature(signature, AssemblyInspector.Inspect(_dll).Enums);

        CollectionAssert.AreEqual(new[] { IrType.Int64, IrType.Int32 }, parsed.Parameters!.ToArray());
        Assert.AreEqual(IrType.Int64, parsed.Returns);
        Assert.IsNull(VerifyPipeline.ParseSignature(signature).Parameters, "Without the DLL an enum name is no known type.");
        Assert.IsNull(VerifyPipeline.ParseSignature("System.Boolean N.T::M(N.Small)", AssemblyInspector.Inspect(_dll).Enums).Parameters);
    }

    private static async Task<string> ProbeAsync(string method, string[] types, params string[][] inputs)
    {
        var (outcomes, error) = await Prober.ExecuteAsync(_dll, "N.T", method, types, inputs, _directory, TimeSpan.FromMinutes(1), CancellationToken.None);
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

        Assert.IsTrue(inputs.Any(i => i[0] == "4711"), "The member is tried although no contract mentions it.");
        Assert.IsTrue(inputs.Any(i => i[0] == "2147483647"));
        Assert.IsFalse(inputs.Any(i => i[1] == "4711"), "It belongs to the first parameter only.");
    }
}
