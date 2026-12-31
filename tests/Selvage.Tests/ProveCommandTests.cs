using Selvage.Cli.Commands;

namespace Selvage.Tests;

// issue 207
/// <summary>Which method <c>selvage prove</c> means, and in which project. What it proves is shown by the end-to-end tests.</summary>
[TestClass]
public sealed class ProveCommandTests
{
    private static CatalogRule Rule(string id, string signature)
        => new() { Id = id, Title = id, ContractVersion = 1, Target = new CatalogTarget { Assembly = "Shop", Signature = signature }, Statement = new CatalogStatement { Kind = "contract" } };

    private static readonly CatalogRule[] Rules =
    [
        Rule("SIGN1", "System.Int32 Shop.P3.Checks::Sign(System.Int32)"),
        Rule("SIGN2", "System.Int32 Shop.P3.Checks::Sign(System.Int32,System.Int64)"),
        Rule("SIGN3", "System.Int32 Shop.P4.Checks/Inner::Sign(System.Int32)"),
        Rule("DESIGN", "System.Int32 Shop.P3.Checks::Design(System.Int32)"),
    ];

    [TestMethod]
    [DataRow("SIGN1", "SIGN1")]
    [DataRow("System.Int32 Shop.P3.Checks::Sign(System.Int32,System.Int64)", "SIGN2")]
    [DataRow("Shop.P3.Checks.Sign(System.Int32, System.Int64)", "SIGN2")]
    [DataRow("Sign", "SIGN1 SIGN2 SIGN3")]
    [DataRow("Checks.Sign", "SIGN1 SIGN2")]
    [DataRow("Shop.P3.Checks.Sign", "SIGN1 SIGN2")]
    [DataRow("Checks::Sign", "SIGN1 SIGN2")]
    [DataRow("Inner.Sign", "SIGN3")]
    [DataRow("Checks.Inner.Sign", "SIGN3")]
    [DataRow("Design", "DESIGN")]
    [DataRow("sign", "")]
    [DataRow("ecks.Sign", "", DisplayName = "part of a name")]
    [DataRow("Sign(System.String)", "")]
    public void MethodIsNamedAsShortAsItIsUnique(string method, string expected)
        => Assert.AreEqual(expected, string.Join(' ', ProveCommand.Choose(method, Rules).Select(r => r.Id)));

    [TestMethod]
    public void RefusalSaysWhatIsWrongWithTheName()
    {
        var several = ProveCommand.Refusal("Checks.Sign", ProveCommand.Choose("Checks.Sign", Rules), unmarked: false);
        foreach (var rule in Rules[..2])
        {
            StringAssert.Contains(several, rule.Id);
            StringAssert.Contains(several, rule.Target.Signature);
            Assert.AreEqual(rule.Id, ProveCommand.Choose(rule.Target.Signature, Rules).Single().Id, "What the message lists selects the method.");
        }

        StringAssert.Contains(ProveCommand.Refusal("Twice", [], unmarked: true), "has no [Verify]");
        StringAssert.Contains(ProveCommand.Refusal("Twice", [], unmarked: false), "no method 'Twice'");
    }

    [TestMethod]
    public void MethodWithoutARuleIsFoundInTheAssembly()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("selvage-prove").FullName, "Shop.dll");
        File.WriteAllBytes(file, TestAssemblies.Compile("Shop", "namespace Shop; public static class Outer { public static class Inner { public static int Twice(int a) => a; } }"));
        Assert.IsTrue(ProveCommand.HasMethod("Twice", file));
        Assert.IsTrue(ProveCommand.HasMethod("Outer.Inner.Twice(System.Int32)", file));
        Assert.IsFalse(ProveCommand.HasMethod("wice", file));
        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
    }

    [TestMethod]
    public void WithoutAProjectTheOnlyOneHereIsTaken()
    {
        var directory = Directory.CreateTempSubdirectory("selvage-prove").FullName;
        StringAssert.Contains(Assert.ThrowsExactly<UsageException>(() => ProveCommand.OnlyProject(directory)).Message, "no project file");
        var project = Path.Combine(directory, "Shop.csproj");
        File.WriteAllText(project, "");
        Assert.AreEqual(project, ProveCommand.OnlyProject(directory));
        File.WriteAllText(Path.Combine(directory, "Other.csproj"), "");
        StringAssert.Contains(Assert.ThrowsExactly<UsageException>(() => ProveCommand.OnlyProject(directory)).Message, "Other.csproj, Shop.csproj");
        Directory.Delete(directory, recursive: true);
    }

    [TestMethod]
    public void AnswerOfMsBuildNamesThePlaces()
    {
        Assert.AreEqual(new ProjectPlaces("l", "", "o"), ProjectPlaces.Read("""warning { "Properties": { "SelvageLock": "l", "SelvageProofs": "", "SelvageOutput": "o" } }"""[8..]).Places);
        foreach (var text in new[] { "", "nothing", "{}", """{ "Properties": 1 }""" })
        {
            var (places, problem) = ProjectPlaces.Read(text);
            Assert.IsNull(places);
            StringAssert.Contains(problem, "not readable");
        }
    }

    [TestMethod]
    public void AnswerIsAboutOneMethodAndNoRelease()
    {
        var proven = Reports.One(new RuleResult { Rule = "SIGN1", Title = "Sign", Status = ResultStatus.Proven, Reason = "r" });
        Assert.AreEqual("Sign  Proven\nThis holds for this method only. It is no release: run a Release build for the whole project.\n", proven);
        var refuted = Reports.One(new RuleResult { Rule = "SIGN1", Title = "Sign", Status = ResultStatus.Refuted, Code = "SEL2001", Reason = "r", Counterexample = new Counterexample { Args = ["1"], Actual = "2" } });
        StringAssert.Contains(refuted, "SEL2001  r");
        StringAssert.Contains(refuted, "Counterexample: (1) -> 2");
        StringAssert.Contains(refuted, "Next step:");
        StringAssert.EndsWith(refuted, "Release build for the whole project.\n");
    }
}
