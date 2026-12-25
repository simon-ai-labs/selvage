namespace Selvage.Tests;

/// <summary>Files the pipeline is handed: the approval of the contracts and the compiler inputs of a build.</summary>
[TestClass]
public sealed class ApprovalAndInputsTests
{
    private static string Approval(string schema, string profile, string rule)
        => $$"""{ "schema": "{{schema}}", "profile": "{{profile}}", "rules": [ { "id": "A1", "signature": "S", "title": "T"{{rule}} } ] }""";

    [TestMethod]
    public void ApprovalIsReadOnlyInItsSchemaForItsProfileAndWithEveryContract()
    {
        const string digest = ", \"contractSha256\": \"ab\", \"clauses\": [\"c\"]";
        Assert.AreEqual("ab", ApprovedContracts.Read(Approval("selvage.required/2", "p", digest), "f", "p").Set!.Rules.Single().ContractSha256);
        Assert.IsNotNull(ApprovedContracts.Read(Approval("selvage.required/3", "p", digest), "f", "p").Set);
        Assert.IsNotNull(ApprovedContracts.Read(Approval("selvage.required/1", "p", ""), "f", "p").Set, "The old schema still protects the presence of the rules.");
        foreach (var (json, reason) in new[]
        {
            (Approval("selvage.required/4", "p", digest), "unknown schema"), (Approval("selvage.required/2", "q", digest), "profile 'q'"),
            (Approval("selvage.required/2", "p", ""), "no contract for T"), (Approval("selvage.required/3", "p", ""), "no contract for T"), ("{", "not readable"),
        })
        {
            var (set, problem) = ApprovedContracts.Read(json, "f", "p");
            Assert.IsNull(set);
            StringAssert.StartsWith(problem, Codes.CatalogInvalid);
            StringAssert.Contains(problem, reason);
        }
    }

    [TestMethod]
    [DataRow("", DisplayName = "missing")]
    [DataRow(""", "rules": null""", DisplayName = "null")]
    [DataRow(""", "rules": []""", DisplayName = "empty")]
    public void ApprovalWithoutRulesIsRejected(string rules)
    {
        var (set, problem) = ApprovedContracts.Read($$"""{ "schema": "selvage.required/2", "profile": "p"{{rules}} }""", "f", "p");
        Assert.IsNull(set, "An approval that requires nothing would release everything.");
        StringAssert.StartsWith(problem, Codes.CatalogInvalid);
    }

    [TestMethod]
    [DataRow(""""{ "id": "A1", "signature": "", "title": "T", "contractSha256": "ab" }"""", DisplayName = "no signature")]
    [DataRow(""""null"""", DisplayName = "null entry")]
    [DataRow(""""{ "id": "A1", "signature": "S", "title": "T", "contractSha256": "ab" }, { "id": "A2", "signature": "S", "title": "T", "contractSha256": "cd" }"""", DisplayName = "twice")]
    public void ApprovalNeedsEverySignatureOnce(string rules)
    {
        var (set, problem) = ApprovedContracts.Read($$"""{ "schema": "selvage.required/2", "profile": "p", "rules": [ {{rules}} ] }""", "f", "p");
        Assert.IsNull(set);
        StringAssert.StartsWith(problem, Codes.CatalogInvalid);
    }

    [TestMethod]
    public async Task NewApprovalNamesEveryChange()
    {
        static RequiredRule Rule(string signature, string? digest, params string[] clauses) => new() { Id = signature, Signature = signature, Title = signature, ContractSha256 = digest, Clauses = [.. clauses] };
        var previous = new RequiredSet { Rules = [Rule("same", "1", "x"), Rule("changed", "1", "x", "y"), Rule("constant", "1", "x"), Rule("old", null), Rule("gone", "1")] };

        var changes = await ApprovedContracts.ChangesAsync(previous, [Rule("same", "1", "x"), Rule("changed", "2", "x", "z"), Rule("constant", "2", "x"), Rule("old", "1"), Rule("new", "1")], (before, _) => Task.FromResult("Verdict on " + before.Title + "."));

        Assert.HasCount(5, changes, string.Join("\n", changes));
        Assert.AreEqual("changed (changed). Approved and now missing: y Not approved: z Verdict on changed.", changes[0]);
        // The digests alone do not say why, and an upgrade of Selvage can be the reason (issue 131): none is claimed.
        Assert.AreEqual("constant (constant). The clauses read the same. What changed is their order, something they use, for example the value or type of a constant "
            + "or the overflow check of the project, or the way this version of Selvage reads them. Verdict on constant.", changes[1]);
        StringAssert.Contains(changes[2], "not recorded before");
        StringAssert.Contains(changes[3], "is new");
        StringAssert.Contains(changes[4], "no longer required");
    }

    [TestMethod]
    public void RulesThatNobodyApprovedYetAreNamedAndNotCountedAsApproved()
    {
        static CatalogRule Rule(string id, string signature) => new() { Id = id, Title = "Title of " + id, Target = new CatalogTarget { Signature = signature } };
        var catalog = new Catalog { Rules = [Rule("A1", "S1"), Rule("A2", "S2"), Rule("A3", "S3")] };
        var result = new ResultDocument { Results = [new RuleResult { Rule = "A1" }, new RuleResult { Rule = "A2" }] };
        // The signature decides, not the ID. A3 is a rule of the catalog, but none of this result.
        var some = new RequiredSet { Rules = [new RequiredRule { Id = "A2", Signature = "S1" }] };
        var all = new RequiredSet { Rules = [.. some.Rules, new RequiredRule { Id = "X", Signature = "S2" }] };

        CollectionAssert.AreEqual(new[] { "Title of A2" }, ApprovedContracts.NotYetApproved(some, catalog, result));
        Assert.IsEmpty(ApprovedContracts.NotYetApproved(all, catalog, result));
    }

    [TestMethod]
    [DataRow(1, null, "1 rule proven.")]
    [DataRow(25, 0, "25 rules proven, all approved in f.json.")]
    [DataRow(25, 6, "25 rules proven, 19 of them approved in f.json.")]
    [DataRow(1, 1, "1 rule proven, 0 of them approved in f.json.")]
    public void SummaryCountsTheApprovedRules(int proven, int? open, string expected)
        => Assert.AreEqual(expected, ApprovedContracts.Summary(proven, open, "f.json"));

    [TestMethod]
    public void CompilerInputsMustBeCompleteAndExist()
    {
        var directory = Directory.CreateTempSubdirectory("selvage-inputs-").FullName;
        try
        {
            var source = Path.Combine(directory, "A=B.cs");
            File.WriteAllText(source, "");
            string[] lines = ["project=" + Path.Combine(directory, "A.csproj"), "assemblyName=A", "targetPath=A.dll", "langVersion=", "checked=true", "sdk=11.0.100",
                "define=STRICT", "define=", "compile=" + source, "reference=" + source];
            var file = Path.Combine(directory, "compilation.txt");
            (CompilationInputs? Inputs, string? Problem) Read(params string[] content)
            {
                File.WriteAllLines(file, content);
                return CompilationInputs.Read(file);
            }

            var read = Read(lines).Inputs!;
            CollectionAssert.AreEqual(new[] { "STRICT" }, read.Defines.ToList());
            CollectionAssert.AreEqual(new[] { source }, read.Sources.ToList());
            Assert.AreEqual("true", read.CheckedArithmetic);
            Assert.AreEqual("11.0.100", read.SdkVersion);
            foreach (var key in new[] { "project", "assemblyName", "targetPath", "langVersion", "checked", "sdk", "compile", "reference" })
            {
                Assert.IsNotNull(Read([.. lines.Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal))]).Problem, key);
            }

            StringAssert.Contains(Read([.. lines, "checked=false"]).Problem, "2 times");
            StringAssert.Contains(Read([.. lines, "compile=" + source + ".gone"]).Problem, "does not exist");
            StringAssert.Contains(CompilationInputs.Read(file + ".gone").Problem, "not found");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>As the Csc task takes the value apart: split at comma, semicolon and space, nothing trimmed, and only what is an identifier.</summary>
    [TestMethod]
    [DataRow("A;B", "A|B")]
    [DataRow("A,B", "A|B")]
    [DataRow("A B", "A|B")]
    [DataRow(";A;, B ", "A|B")]
    [DataRow("A;B;C=1", "A|B")]
    [DataRow("1A", "")]
    [DataRow("A\t", "")]
    [DataRow("A;\n  B\n", "A")]
    [DataRow("A;B\r\n;C", "A|C")]
    [DataRow("\"A\";B", "B")]
    [DataRow("", "")]
    public void SymbolsAreTakenApartAsTheCompilerTaskDoes(string constants, string expected)
        => Assert.AreEqual(expected, string.Join('|', CompilationInputs.Symbols(constants)));

    [TestMethod]
    public void WholeValueOfDefineConstantsOnOneLineIsRead()
    {
        var directory = Directory.CreateTempSubdirectory("selvage-inputs-").FullName;
        try
        {
            var file = Path.Combine(directory, "compilation.txt");
            File.WriteAllLines(file, ["project=A.csproj", "assemblyName=A", "targetPath=A.dll", "langVersion=", "checked=", "sdk=11.0.100",
                "define=TRACE;A,B C=1;||      DRAFT|", "compile=" + file, "reference=" + file]);

            CollectionAssert.AreEqual(new[] { "TRACE", "A", "B" }, CompilationInputs.Read(file).Inputs!.Defines.ToList());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("true", true)]
    [DataRow("True", true)]
    [DataRow("on", true)]
    [DataRow("YES", true)]
    [DataRow("!false", true)]
    [DataRow("!off", true)]
    [DataRow("!no", true)]
    [DataRow("false", false)]
    [DataRow("off", false)]
    [DataRow("!true", false)]
    [DataRow("", false)]
    public void SwitchIsReadAsMSBuildReadsIt(string value, bool expected) => Assert.AreEqual(expected, CompilationInputs.IsTrue(value));
}
