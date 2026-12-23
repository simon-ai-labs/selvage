using Selvage.Cli.Pipeline;
using Selvage.Evidence;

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
        StringAssert.Contains(changes[1], "a constant they use has another value");
        StringAssert.Contains(changes[2], "not recorded before");
        StringAssert.Contains(changes[3], "is new");
        StringAssert.Contains(changes[4], "no longer required");
    }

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
}
