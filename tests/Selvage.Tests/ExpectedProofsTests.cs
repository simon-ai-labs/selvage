namespace Selvage.Tests;

// issue 183
[TestClass]
public sealed class ExpectedProofsTests
{
    private static DeliveredDll Dll(string name, string source) => new(name + ".dll", Path.GetTempPath(), new AssemblyImage(TestAssemblies.Compile(name, source)));

    private static SourceRule Rule(string assembly, string method, string signature = "System.Int32")
    {
        var target = new IrTarget(assembly, "T", method, [IrType.Int32], IrType.Int32);
        var id = assembly.ToUpperInvariant() + method.ToUpperInvariant();
        return new SourceRule(
            new CatalogRule { Id = id, Title = id, ContractVersion = 1, Target = new CatalogTarget { Assembly = assembly, Signature = $"{signature} T::{method}(System.Int32)" }, Statement = new CatalogStatement { Kind = "contract" }, Proof = new CatalogProof { Module = "", Theorem = "" }, Profiles = [] },
            new IrRule(id, target, null, IrExpr.Bool(true)),
            new CodeRule { Id = id, IsContract = true, Assembly = assembly, Signature = target.Signature });
    }

    private const string Many = """
        public static class T
        {
            public static int A(int a) => a; public static int B(int a) => 1; public static int C(int a) => a > 3 ? 1 : 2; public static int D(int a) => A(a);
            public static int E(int a) => a & 7; public static int F(int a) => B(a) + 1; public static int G(int a) => -a; public static int H(int a) => a == 0 ? 0 : 5;
            public static int Outside(int a) => System.Environment.TickCount;
        }
        """;

    [TestMethod]
    public async Task RulesSideBySideGiveTheFilesOfTheRulesOneByOne()
    {
        using var image = Dll("One", Many).Image;
        var delivered = new Dictionary<string, DeliveredDll> { ["One"] = new("One.dll", Path.GetTempPath(), image) };
        var rules = "HGFEDCBA".Select(m => Rule("One", m.ToString())).ToList();
        var together = await ExpectedProofs.GenerateAsync(rules, delivered, CancellationToken.None);
        CollectionAssert.AreEqual(rules.ConvertAll(r => r.Rule.Id), together.Keys.ToList(), "The order is that of the rules.");
        foreach (var rule in rules)
        {
            var alone = (await ExpectedProofs.GenerateAsync([rule], delivered, CancellationToken.None)).Single().Value;
            var other = together[rule.Rule.Id];
            Assert.AreEqual((alone.Theorem, alone.HullSha256, alone.ProofSha256), (other.Theorem, other.HullSha256, other.ProofSha256));
        }

        Assert.HasCount(rules.Count, together.Values.Select(p => p.ProofSha256).Distinct());
    }

    [TestMethod]
    public async Task RuleWithoutAFileIsMissingAndLeavesTheOthersUntouched()
    {
        var one = Dll("One", Many);
        var delivered = new Dictionary<string, DeliveredDll>
        {
            ["One"] = one,
            ["Garbage"] = new("Garbage.dll", Path.GetTempPath(), new AssemblyImage([1, 2, 3])),
            ["Changed"] = Dll("Changed", "public static class T { public static int Other(int a) => a; }"),
        };
        SourceRule[] rules = [Rule("Garbage", "A"), Rule("One", "Outside"), Rule("Gone", "A"), Rule("Changed", "A"), Rule("One", "A")];
        var proofs = await ExpectedProofs.GenerateAsync(rules, delivered, CancellationToken.None);
        Assert.AreEqual("ONEA", proofs.Single().Key);
        foreach (var dll in delivered.Values)
        {
            dll.Image.Dispose();
        }
    }

    [TestMethod]
    public async Task CancelledTokenEndsTheStep()
    {
        using var image = Dll("One", Many).Image;
        await Assert.ThrowsAsync<OperationCanceledException>(() => ExpectedProofs.GenerateAsync([Rule("One", "A")], new Dictionary<string, DeliveredDll> { ["One"] = new("One.dll", Path.GetTempPath(), image) }, new CancellationToken(canceled: true)));
    }
}
