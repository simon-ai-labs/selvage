namespace Selvage.Tests;

/// <summary>The command line of the optimised form of a build without Optimize (ADR-41).</summary>
[TestClass]
public sealed class OptimisedFormTests
{
    private static readonly string[] Debug =
    [
        "/noconfig", "/unsafe-", "/checked+", "/nowarn:1701,1702", "/fullpaths", "/errorreport:prompt", "/warn:11", "/define:TRACE;DEBUG;NET", "/highentropyva+", "/reference:L.dll", "/debug+", "/debug:full",
        "/filealign:512", "/optimize-", "/out:obj/A.dll", "/pdb:obj/A.pdb", "/refout:obj/ref/A.dll", "/doc:obj/A.xml", "/errorlog:a.sarif", "/generatedfilesout:own", "/target:library", "/keyfile:key.snk", "/skipanalyzers-",
        "A.cs", "/home/user/B.cs", "/warnaserror+", "/warnaserror-:CS0618", "@own.rsp",
    ];

    [TestMethod]
    public void OnlyTheOptionsOfTheFormChange()
    {
        var form = OptimisedForm.Arguments(Debug, "form/A.dll", "form/generated", "RELEASE");

        CollectionAssert.AreEqual(new[]
        {
            "/noconfig", "/unsafe-", "/checked+", "/nowarn:1701,1702", "/fullpaths", "/errorreport:prompt", "/highentropyva+", "/reference:L.dll", "/filealign:512", "/target:library", "/keyfile:key.snk",
            "/optimize+", "/debug-", "/debug:portable", "/out:form/A.dll", "/pdb:form/A.pdb", "/generatedfilesout:form/generated", "/warn:1",
            "/nowarn:" + string.Join(',', Enumerable.Range(1, 8783).Concat(Enumerable.Range(8786, 1214))), "/warnaserror+:CS8784,CS8785", "/skipanalyzers+", "/define:TRACE;NET;RELEASE",
            "A.cs", "/home/user/B.cs", "@own.rsp",
        }, form.ToList());
    }

    [TestMethod]
    [DataRow("/define:DEBUG", null, null)]
    [DataRow("/define:DEBUG", "RELEASE", "/define:RELEASE")]
    [DataRow("/define:DEBUGGER;debug", null, "/define:DEBUGGER;debug")]
    [DataRow("/define:\"A,DEBUG;RELEASE\"", "RELEASE", "/define:A;RELEASE")]
    [DataRow("/target:library", null, null)]
    public void OnlyTheSymbolDebugGoes(string define, string? symbol, string? expected)
        => Assert.AreEqual(expected, OptimisedForm.Arguments([define, "A.cs"], "A.dll", "g", symbol).SingleOrDefault(a => a.StartsWith("/define", StringComparison.Ordinal)));

    [TestMethod]
    public void CommandLineWithoutASourceKeepsItsOrder()
    {
        Assert.AreEqual("/define:A", OptimisedForm.Arguments(["/define:A"], "A.dll", "g", null)[^1]);
        Assert.AreEqual("@a.rsp", OptimisedForm.Arguments(["@a.rsp"], "A.dll", "g", null)[^1]);
    }

    [TestMethod]
    [DataRow("build", false, null, true)]
    [DataRow("optimised", true, null, true)]
    [DataRow("optimised:RELEASE", true, "RELEASE", true)]
    [DataRow("optimised:", false, null, false)]
    [DataRow("optimised:A;B", false, null, false)]
    [DataRow("build:A", false, null, false)]
    [DataRow("Optimised", false, null, false)]
    public void FormIsOneOfTwo(string value, bool applies, string? symbol, bool known)
    {
        var read = OptimisedForm.Read(value);

        Assert.AreEqual((applies, symbol, known), (read.Applies, read.Symbol, read.Problem is null));
    }

    /// <summary>The compiler splits a line of a response file at spaces and takes what is behind a # for a comment.</summary>
    [TestMethod]
    public void CompilerReadsTheResponseFileBackAsItWas()
    {
        string[] arguments =
        [
            "/out:obj/a b/A.dll", "/out:\"obj/a b/A.dll\"", "#A.cs", "A#.cs", "a b.cs", "/define:A;B", "/pathmap:C:\\a b\\=/_/", "/features:\"X=;Y Z\"", "/reference:other=\"a b/L.dll\"", "C:\\a\\", "/home/it's/B.cs",
        ];

        var (lines, problem) = OptimisedForm.ResponseFile(["/noconfig", .. arguments]);

        Assert.IsNull(problem);
        CollectionAssert.AreEqual(arguments, lines.SelectMany(l => CommandLineParser.SplitCommandLineIntoArguments(l, removeHashComments: true)).ToList());
    }

    [TestMethod]
    [DataRow("a b\\", DisplayName = "the backslash would take the quote behind it")]
    [DataRow("a|b.cs", DisplayName = "the compiler reads no such character")]
    public void ArgumentThatCannotBeWrittenIsAProblem(string argument)
    {
        var (lines, problem) = OptimisedForm.ResponseFile([argument]);

        Assert.IsEmpty(lines);
        Assert.AreEqual($"The option '{argument}' of the compiler cannot be written into a response file.", problem);
    }
}
