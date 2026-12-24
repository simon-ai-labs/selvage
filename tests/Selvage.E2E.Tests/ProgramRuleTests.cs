namespace Selvage.E2E.Tests;

/// <summary>
/// Rules about objects from the source to the release decision (ADR-05): proven by the real prover, refuted with concrete objects, and rejected
/// when the evidence belongs to another program. The samples in samples/Programs show the constructs; here it is the pipeline around them.
/// </summary>
[TestClass]
public sealed class ProgramRuleTests
{
    private const string Right = "_total = checked(_total + amount); Last = new Entry(amount, Last);";

    /// <summary>The postconditions of Add are on lines 16 and 17, its body starts on line 19.</summary>
    private static string Source(string body = Right, string last = "Last != null && Last.Amount == amount && ReferenceEquals(Last.Before, Spec.Old(Last))") => $$"""
        using Selvage;

        namespace Book;

        public sealed record Entry(long Amount, Entry? Before);

        public sealed class Ledger
        {
            private long _total;
            public Entry? Last { get; private set; }

            [Verify]
            public void Add(long amount)
            {
                Spec.Requires(amount > 0L && amount < 1000L && _total >= 0L && _total < 1000L);
                Spec.Ensures(() => _total == checked(Spec.Old(_total) + amount));
                Spec.Ensures(() => {{last}});

                {{body}}
            }

            [Verify]
            public static long Of(Entry? entry)
            {
                Spec.Ensures((long r) => entry == null ? r == 0L : r == entry.Amount);
                return entry?.Amount ?? 0L;
            }
        }
        """;

    private static readonly Lazy<Task<ProvenProject>> Proven = new(async () =>
    {
        var fixture = Fixture.Create("Book", Source());
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        return run.ExitCode == 0 ? new ProvenProject(fixture, outDir, run) : throw new InvalidOperationException("The project about objects was not proven:\n" + run);
    });

    private static RuleResult Result(string outDir, string title) => E2E.ReadResult(outDir).Results.Single(r => r.Title == title);

    [TestMethod]
    public async Task RulesAboutObjectsAreProvenAndTheEvidenceIsAccepted()
    {
        var sample = await Proven.Value;
        var outDir = sample.CopyEvidence("check");

        var check = await sample.Fixture.RunAsync("check", outDir);

        Assert.AreEqual(0, check.ExitCode, check.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.IsTrue(result.Released);
        Assert.HasCount(2, result.Results);
        Assert.IsTrue(result.Results.All(r => r.Status == ResultStatus.Proven));
        Assert.AreEqual("System.Void Book.Ledger::Add(System.Int64)", Result(outDir, "Add").Subject!.Signature);
        var hull = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), Result(outDir, "Add").Rule, "hull.lean"));
        StringAssert.Contains(hull, "-- Book.Entry::.ctor", "The constructor is part of what is proven.");
    }

    [TestMethod]
    public async Task ReleaseRunAndApprovalAcceptRulesAboutObjects()
    {
        var sample = await Proven.Value;
        var required = Path.Combine(E2E.NewDirectory("required"), "selvage.required.json");

        var approved = await sample.Fixture.RunAsync("approve", sample.CopyEvidence("approve"), "--required", required);
        Assert.AreEqual(0, approved.ExitCode, approved.ToString());
        var accepted = await sample.Fixture.RunAsync("accept", sample.Fixture.NewOut("accept"), "--required", required);
        Assert.AreEqual(0, accepted.ExitCode, accepted.ToString());

        // The value before the call is part of what was approved.
        var changed = Fixture.Create("Book", Source(last: "Last != null && Last.Amount == amount && !ReferenceEquals(Last.Before, Last)"));
        var rejected = await changed.RunAsync("verify", changed.NewOut(), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, rejected.ExitCode, rejected.ToString());
        StringAssert.Contains(rejected.All, Codes.ContractMismatch);
        StringAssert.Contains(rejected.All, "It is weaker: for the input (amount = ");
        StringAssert.Contains(rejected.All, "All objects the rule names exist and are different ones.");
    }

    [TestMethod]
    public async Task WrongMethodIsRefutedWithTheObjectsAndTheViolatedClause()
    {
        var fixture = Fixture.Create("Book", Source("_total = checked(_total + amount); Last = new Entry(amount, null);"));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = run.Out.Split('\n').Single(l => l.Contains("SEL2001", StringComparison.Ordinal));
        StringAssert.Contains(line, "this = new, this._total = 1, this.Last = new");
        StringAssert.Contains(line, "amount = 1)");
        StringAssert.Contains(line, fixture.SourcePath + "(17,", "The violated postcondition, not the first one.");
    }

    [TestMethod]
    public async Task EvidenceOfAnotherProgramIsRejected()
    {
        // The called constructor is another one; the method itself has the same bytes. The proof file belongs to the program, so it does not fit.
        var sample = await Proven.Value;
        var outDir = sample.CopyEvidence("tables");
        var job = Path.Combine(E2E.ProfileDirectory(outDir), Result(outDir, "Add").Rule);
        var hull = File.ReadAllText(Path.Combine(job, "hull.lean"));
        var altered = hull.Replace("(some 0x02", "(some 0x12", StringComparison.Ordinal);
        Assert.AreNotEqual(hull, altered);
        var evidence = E2E.ReadJson(Path.Combine(job, "evidence.json"));
        evidence["hullSha256"] = Hashing.Sha256Hex(altered);
        File.WriteAllText(Path.Combine(job, "hull.lean"), altered);
        File.WriteAllText(Path.Combine(job, "evidence.json"), evidence.ToJsonString());

        var run = await sample.Fixture.RunAsync("check", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Error, Result(outDir, "Add").Status);
        Assert.AreEqual(Codes.StatementMismatch, Result(outDir, "Add").Code, Result(outDir, "Add").Reason);
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Of").Status, "The neighbouring rule keeps its evidence.");
    }

    [TestMethod]
    public async Task AnotherAssemblyThanTheProvenOneIsRejected()
    {
        var sample = await Proven.Value;
        var other = Fixture.Create("Book", Source("Last = new Entry(amount, Last); _total = checked(_total + amount);"));
        Assert.AreEqual(0, (await other.RunAsync("verify", other.NewOut())).ExitCode, "The other order is right as well.");
        var outDir = sample.CopyEvidence("swapped");

        var run = await sample.Fixture.RunAsync("check", outDir, "--assembly", "Book=" + other.AssemblyPath);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.SubjectMismatch, Result(outDir, "Add").Code, Result(outDir, "Add").Reason);
    }

    [TestMethod]
    public async Task ContractTextNamesClassesAndFields()
    {
        var sample = await Proven.Value;
        var emitted = await Cli.RunAsync("emit-lean", "--contracts", sample.Fixture.ProjectPath, "--rule", Result(sample.OutDir, "Add").Rule);

        Assert.AreEqual(0, emitted.ExitCode, emitted.ToString());
        StringAssert.Contains(emitted.Out, "«Book.Ledger::_total»");
        StringAssert.Contains(emitted.Out, "returns := none");
    }

    /// <summary>What the model does not claim of an object in a static field (ADR-30), although every run would confirm it.</summary>
    [TestMethod]
    public async Task ContentAndDifferenceOfObjectsInStaticFieldsStayOpen()
    {
        const string source = """
            using Selvage;

            namespace Kept;

            public class Node { public readonly int Level; public Node(int level) { Level = level; } public virtual int Kind() => 1; }

            public static class Tree
            {
                public static readonly int Limit = 5;
                public static readonly Node Root = new Node(1), Other = new Node(2);

                [Verify]
                public static int Known(int a) { Spec.Ensures((int r) => r == (a < 5 ? a : 5)); return Root == Root && a < Limit ? a : Limit; }

                [Verify]
                public static int Level(int a) { Spec.Ensures((int r) => r == 1); return Root.Level; }

                [Verify]
                public static bool Differ(int a) { Spec.Ensures((bool r) => r); return Root != Other; }
            }
            """;
        var fixture = Fixture.Create("Kept", source);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Known").Status);
        foreach (var open in new[] { "Level", "Differ" })
        {
            Assert.AreEqual((ResultStatus.Unknown, Codes.ProofOpen), (Result(outDir, open).Status, Result(outDir, open).Code), open);
        }
    }
}
