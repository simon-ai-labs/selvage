using Selvage.Cli.Answers;

namespace Selvage.Tests;

/// <summary>The pages and filters of <c>selvage candidates</c>, and what its answer never says (issue 409).</summary>
[TestClass]
[DoNotParallelize]
public sealed class CandidatesAnswerTests
{
    private const string Source = """
        namespace Shop
        {
            public static class A { public static int One(int a) => a + 1; public static int Two(int a) => a + 2; public static int Three(int a) => a + 3; public static System.Guid Out(int a) => default; }
            public static class B { public static int Four(int a) => a + 4; private static int f; public static int Field => f; }
        }
        """;

    private static readonly IReadOnlyList<MethodForecast> Methods = ProjectForecastTests.Forecast(Source);

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(20)]
    public void TheCursorsReturnEveryEntryOnce(int limit)
    {
        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var answer = new CandidatesQuery { Limit = limit, Cursor = cursor }.Answer(Methods);
            Assert.AreEqual(5, answer.Matching);
            Assert.IsLessThanOrEqualTo(limit, answer.Methods.Count);
            seen.AddRange(answer.Methods.Select(m => m.Method));
            cursor = answer.Cursor;
        }
        while (cursor is not null);
        CollectionAssert.AreEqual(Methods.Where(m => m.Verdict != CandidateVerdict.NotUseful).Select(m => m.Method).ToList(), seen);
    }

    [TestMethod]
    [DataRow("x")]
    [DataRow("0-0123456789abcdef")]
    [DataRow("2-0123456789abcdef")]
    [DataRow("99999999999-0123456789abcdef")]
    public void ACursorOfAnotherListIsRefused(string cursor)
        => StringAssert.Contains(Assert.ThrowsExactly<UsageException>(() => new CandidatesQuery { Cursor = cursor }.Answer(Methods)).Message, "begin again without --cursor");

    [TestMethod]
    public void ACursorDoesNotFitOtherFilters()
    {
        var cursor = new CandidatesQuery { Limit = 1 }.Answer(Methods).Cursor;
        Assert.ThrowsExactly<UsageException>(() => new CandidatesQuery { Limit = 1, Cursor = cursor, Type = "Shop.A" }.Answer(Methods));
    }

    [TestMethod]
    public void FiltersChooseAndTheTotalsStay()
    {
        CandidatesAnswer Ask(CandidatesQuery query) => query.Answer(Methods);
        Assert.AreEqual(4, Ask(new() { Type = "Shop.A" }).Matching);
        Assert.AreEqual(0, Ask(new() { Type = "A" }).Matching, "The namespace belongs to the name.");
        Assert.AreEqual(1, Ask(new() { Verdict = CandidateVerdict.NotUseful }).Matching);
        Assert.AreEqual(1, Ask(new() { Verdict = CandidateVerdict.Outside }).Matching);
        Assert.AreEqual(5, Ask(new() { Path = "Code.cs" }).Matching);
        Assert.AreEqual(5, Ask(new() { Path = "." }).Matching);
        Assert.AreEqual(0, Ask(new() { Path = "Cod" }).Matching, "A part of a name is no directory.");
        foreach (var answer in new[] { Ask(new()), Ask(new() { Type = "Shop.A" }) })
        {
            Assert.AreEqual((4, 0, 0, 1, 1), (answer.Totals["readable"], answer.Totals["smallChange"], answer.Totals["hasRule"], answer.Totals["outside"], answer.Totals["notUseful"]));
        }
    }

    /// <summary>A forecast has no status and never says that something holds.</summary>
    [TestMethod]
    public void TheAnswerHasNoStatusAndNeverSaysProven()
    {
        foreach (var methods in new[] { Methods, [], ProjectForecastTests.Forecast("using Selvage; public static class T { [Verify] public static int M(int a) { Spec.Ensures((int r) => r == a); return a; } private static int N(int a) => a; }") })
        {
            var json = EvidenceJson.Write(new CandidatesQuery().Answer(methods));
            using var document = System.Text.Json.JsonDocument.Parse(json);
            Assert.AreEqual("selvage.answer/1", document.RootElement.GetProperty("schema").GetString());
            Assert.AreEqual("notDecided", document.RootElement.GetProperty("release").GetString());
            Assert.IsFalse(json.Contains("\"status\"", StringComparison.OrdinalIgnoreCase) || json.Contains("proven", StringComparison.OrdinalIgnoreCase), json);
        }
    }

    [TestMethod]
    [DataRow("--format expects text or json: 'xml'.", "--format", "xml")]
    [DataRow("--limit expects a number from 1 to 500: '0'.", "--limit", "0")]
    [DataRow("--limit expects a number from 1 to 500: '501'.", "--limit", "501")]
    [DataRow("--limit expects a number from 1 to 500: 'x'.", "--limit", "x")]
    [DataRow("--verdict expects one of readable, smallChange, hasRule, outside, notUseful: 'good'.", "--verdict", "good")]
    [DataRow("Unknown option: --bogus", "--bogus", "1")]
    public void AnUnusableArgumentIsRefusedBeforeAnythingIsBuilt(string expected, params string[] arguments)
    {
        var run = ProcessState.Run(["candidates", "--project", "none.csproj", .. arguments]);
        Assert.AreEqual((ExitCodes.TechnicalError, ""), (run.Exit, run.Out));
        Assert.AreEqual($"Error: {Codes.InvalidArguments}: {expected}\n", run.Error.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void AMissingProjectIsOneDocumentInJsonAndAMessageInText()
    {
        var json = ProcessState.Run("candidates", "--project", "none.csproj", "--format", "json");
        using var document = System.Text.Json.JsonDocument.Parse(json.Out);
        Assert.AreEqual((ExitCodes.TechnicalError, ""), (json.Exit, json.Error));
        Assert.AreEqual((Codes.CatalogInvalid, ExitCodes.TechnicalError), (document.RootElement.GetProperty("code").GetString(), document.RootElement.GetProperty("exitCode").GetInt32()));

        var text = ProcessState.Run("candidates", "--project", "none.csproj");
        Assert.AreEqual((ExitCodes.TechnicalError, ""), (text.Exit, text.Out));
        StringAssert.StartsWith(text.Error, $"Error: {Codes.CatalogInvalid}: ");
    }
}
