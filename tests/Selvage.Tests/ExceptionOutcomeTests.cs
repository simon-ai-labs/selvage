namespace Selvage.Tests;

/// <summary>Rules that name exceptions, without the prover: the search, the tables, the comparison of contracts and the demanded statement.</summary>
[TestClass]
public sealed class ExceptionOutcomeTests
{
    private static readonly SourceTrace.Place[] Places = [new() { File = "C.cs", Line = 4, Column = 9, Text = "a < 0" }];
    private static readonly IrTarget Target = new("A", "N.T", "M", [IrType.Int32], IrType.Int32);

    private static IrRule Rule(string exception = "System.ArgumentException", int below = 0)
        => new("R", Target, null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(0, IrType.Int32)), null,
            [new IrThrow(exception, IrExpr.Binary(IrOp.Lt, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Const(IrType.Int32, below.ToString(System.Globalization.CultureInfo.InvariantCulture))))]);

    private static Observations Judge(string input, string text)
        => Prober.Judge(Rule(), Target.Parameters, Target.Returns, [], [[input]], [new Prober.Outcome(!text.StartsWith("throw", StringComparison.Ordinal), text)], Places);

    [TestMethod]
    [DataRow("-1", "throw System.ArgumentException", null, false)]
    [DataRow("0", "0", null, false)]
    [DataRow("-1", "-1", "throw System.ArgumentException", true, DisplayName = "no exception")]
    [DataRow("-1", "throw System.ArgumentNullException", "throw System.ArgumentException", true, DisplayName = "a derived exception")]
    [DataRow("0", "throw System.ArgumentException", null, true, DisplayName = "an exception too many")]
    [DataRow("0", "5", null, true, DisplayName = "the postcondition where it returns")]
    public void ExecutionIsComparedWithTheOutcomeAskedFor(string input, string actual, string? expected, bool refuted)
    {
        var found = Judge(input, actual).Counterexample;
        Assert.AreEqual(refuted, found is not null);
        Assert.AreEqual(expected, found?.Expected);
        Assert.AreEqual(expected is null ? null : new SourcePlace("C.cs", 4, 9, "a < 0"), found?.Violated, "The clause is named where it is the one violated.");
    }

    [TestMethod]
    public void BoundsOfTheConditionsAreTried()
        => Assert.Contains(c => c[0] == "4711", Prober.Candidates(Rule(below: 4711), []), "The input at which the outcome changes belongs to the search.");

    private static ProgramImage Program(string body, string first = "")
    {
        var image = TestAssemblies.Compile("Throwing", "using System; public static class T { public static int M(" + first + "int a) { " + body + " } }");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M");
        var extraction = ProgramExtractor.Extract(image, MetadataTokens.GetToken(token), []);
        Expect.Accepted(extraction.Unsupported);
        return extraction.Image!;
    }

    [TestMethod]
    public void EveryExceptionARuleCanNameIsToldApartInTheTables()
    {
        foreach (var exception in IrExceptions.Known)
        {
            var external = Program($"if (a < 0) throw new {exception}(\"x\"); return a;").Externals.Single();
            Assert.AreEqual(ExternalKind.Exception, external.Kind, exception);
            Assert.AreEqual("System." + char.ToUpperInvariant(external.Exception![0]) + external.Exception[1..] + "Exception", exception);
            Assert.HasCount(1, external.Parameters);
        }
    }

    [TestMethod]
    [DataRow("TimeoutException()", 0, DisplayName = "another exception")]
    [DataRow("ArgumentException((string)null)", 1, DisplayName = "one that a rule can name")]
    public void OtherExceptionsKeepTheirTypesOnly(string made, int parameters)
    {
        var external = Program("if (a < 0) throw new " + made + "; return a;").Externals.Single(e => e.Name.EndsWith("Exception::.ctor", StringComparison.Ordinal));
        Assert.AreEqual(parameters == 0 ? ExternalKind.Opaque : ExternalKind.Exception, external.Kind);
        Assert.HasCount(parameters, external.Parameters);
    }

    [TestMethod]
    [DataRow("ArgumentException(\"x\")", DisplayName = "a constant text")]
    [DataRow("ArgumentException(name)", DisplayName = "a text of the input")]
    [DataRow("ArgumentException(name.Trim() + name)", "System.String::Concat", "System.String::Trim", DisplayName = "a text that is put together")]
    [DataRow("TimeoutException(name)", "System.TimeoutException::.ctor", DisplayName = "another exception")]
    [DataRow("ArgumentException(name, inner)", DisplayName = "an inner exception of the input")]
    [DataRow("ArgumentException(name, new FormatException(name))", "a new System.FormatException that is not thrown at once", DisplayName = "an inner exception that is made")]
    [DataRow("ArgumentException(name, new TimeoutException())", "System.TimeoutException::.ctor", DisplayName = "another inner exception")]
    public void WhatTheModelDoesNotDescribeBeforeAThrowIsNamedOnce(string made, params string[] named)
        => CollectionAssert.AreEqual(named, Undescribed($"if (a < 0) throw new {made}; if (a > 9) throw new {made}; return a;"));

    [TestMethod]
    [DataRow("(FormatException)", "FormatException(name)", false, DisplayName = "dropped")]
    [DataRow("(FormatException)", "ArgumentException(null, name)", false, DisplayName = "another one is thrown")]
    [DataRow("(FormatException e)", "ArgumentException(name, e)", true, DisplayName = "the inner one of another")]
    public void CaughtExceptionIsNamedWhereTheCodeUsesIt(string caught, string thrown, bool named)
        => CollectionAssert.AreEqual(named ? new[] { "a caught exception that the code uses" } : [],
            Undescribed($"try {{ if (a < 0) throw new FormatException(); return a; }} catch {caught} {{ throw new {thrown}; }}"));

    /// <summary>C# makes both in front of one <c>throw</c>, which directly follows the second.</summary>
    [TestMethod]
    public void OneOfTwoExceptionsBeforeTheSameThrowIsNamed()
        => CollectionAssert.AreEqual(new[] { "a new System.ArgumentException that is not thrown at once" },
            Undescribed("if (a < 0) throw a < -5 ? new FormatException(name) : new ArgumentException(name); return a;"));

    private static List<string> Undescribed(string body) => [.. Program(body, "string name, Exception inner, ").Undescribed.Order(StringComparer.Ordinal)];

    [TestMethod]
    public void ExceptionThatIsMadeAndNotThrownStaysOutside()
    {
        var image = TestAssemblies.Compile("Kept", "using System; public static class T { public static int M(int a) { var e = new ArgumentException(); return e == null ? 1 : a; } }");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M");
        StringAssert.Contains(ProgramExtractor.Extract(image, MetadataTokens.GetToken(token), []).Unsupported, "ArgumentException");
    }

    [TestMethod]
    public async Task ApprovedRecordKeepsTheExceptionsAndTheirChangeIsNotDecided()
    {
        var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(Rule())), ApprovedContracts.Digest(Rule()));
        Assert.AreEqual("System.ArgumentException", read!.Throws.Single().Exception);
        Assert.AreNotEqual(ApprovedContracts.Digest(Rule()), ApprovedContracts.Digest(Rule("System.FormatException")), "Another exception is another contract.");
        var plain = new IrRule("R", Target, null, Rule().Ensures);
        foreach (var (old, current) in new[] { (Rule(), plain), (plain, Rule()) })
        {
            Assert.AreEqual(ContractComparison.Undecided + ": it names exceptions.", await ContractComparison.VerdictAsync(ContractComparisonTests.Approval(old), current, ["a"], null, "", "", [], CancellationToken.None));
        }
    }

    [TestMethod]
    public void StatementAboutExceptionsIsAnotherOne()
    {
        const string theorem = "SelvageGenerated.I01.required";
        var asking = new ExpectedProof(theorem, "", "") { Throws = true };
        Assert.AreEqual(LeanRunner.RequiredStatement(theorem, throws: true), asking.Statement);
        Assert.AreEqual(LeanRunner.RequiredStatement(theorem), new ExpectedProof(theorem, "", "").Statement);

        const string space = "SelvageGenerated.I01";
        var check = new SecondKernelCheck { Name = "nanoda", Version = "0.4", Exporter = "e 1", ExitCode = 0 };
        var file = new ExpectedProof(theorem, "", "ab");
        string Answer(string statement) => $"theorem {theorem} : Selvage.Program.Contract.{statement} {space}.Extracted.body := _\n\ntheorem {space}.satisfiable : Selvage.Program.Contract.Satisfiable {space}.contract {space}.Extracted.body := _\n\ndef {space}.proofSha256 : String := \"ab\"";
        var throwing = Answer($"Throwing {space}.contract {space}.asked");
        var plain = Answer($"Obligation {space}.contract");
        Assert.IsNull(check.Problem(throwing, file with { Throws = true }, [], []));
        Assert.IsNull(check.Problem(plain, file, [], []));
        Assert.IsNotNull(check.Problem(plain, file with { Throws = true }, [], []), "The rule names exceptions, the answer does not.");
        Assert.IsNotNull(check.Problem(throwing, file, [], []));

        // issue 293
        var calling = Answer($"ObligationWithCalls {space}.contract {space}.calls");
        var both = Answer($"ThrowingWithCalls {space}.contract {space}.asked {space}.calls");
        Assert.IsNull(check.Problem(calling, file with { Calls = true }, [], []));
        Assert.IsNull(check.Problem(both, file with { Throws = true, Calls = true }, [], []));
        Assert.IsNotNull(check.Problem(plain, file with { Calls = true }, [], []), "The rule needs the preconditions at its calls, the answer does not name them.");
        Assert.IsNotNull(check.Problem(throwing, file with { Throws = true, Calls = true }, [], []));
        Assert.IsNotNull(check.Problem(calling, file, [], []));

        // issue 352
        CollectionAssert.AreEqual(new[] { theorem, space + ".satisfiable", space + ".independent", space + ".proofSha256" }, SecondKernelCheck.Shown(theorem, independent: true).ToList());
        CollectionAssert.AreEqual(new[] { theorem, space + ".satisfiable", space + ".proofSha256" }, SecondKernelCheck.Shown(theorem).ToList());
        var threads = plain.Replace($"def {space}", $"theorem {space}.independent : Selvage.Program.Independent {space}.Extracted.body := _\n\ndef {space}");
        Assert.IsNull(check.Problem(threads, file with { Independent = true }, [], []));
        Assert.IsNotNull(check.Problem(threads, file, [], []), "The proof file does not say that.");
        Assert.IsNotNull(check.Problem(plain, file with { Independent = true }, [], []));
        Assert.IsNotNull(check.Problem(threads.Replace("Program.Independent", "Trivial"), file with { Independent = true }, [], []));
    }
}
