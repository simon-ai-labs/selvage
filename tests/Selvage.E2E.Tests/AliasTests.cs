namespace Selvage.E2E.Tests;

/// <summary>
/// The types of a reference with an alias are not in the global namespace (issue 225). Read without the alias, a name in a clause can mean
/// a constant or a type of the wrong library, and the wrong rule is proven. The comparison with the PDB would not notice it, because it says nothing about references.
/// </summary>
[TestClass]
public sealed class AliasTests
{
    private const string Current = "namespace Rules; public static class Limits { public const int Max = 100; }";
    private const string Old = "namespace Shop; public static class Limits { public const int Max = 1000; }";

    /// <summary>In the namespace Shop, the class Shop.Limits is nearer than Rules.Limits, if it can be seen.</summary>
    private static string Clamp(int bound, string clause = "Limits.Max", string head = "") => $$"""
        {{head}}
        using Rules;
        using Selvage;

        namespace Shop;

        public static class Orders
        {
            [Verify]
            public static int Clamp(int amount)
            {
                Spec.Ensures((int r) => r <= {{clause}});
                return amount > {{bound}} ? {{bound}} : amount;
            }
        }
        """;

    private static Fixture Project(string source, string aliases, string other = Old)
        => CompilerOptionTests.Create(source, items: CompilerOptionTests.Reference(CompilerOptionTests.Library(E2E.NewDirectory("current"), "Current", Current))
            + CompilerOptionTests.Reference(CompilerOptionTests.Library(E2E.NewDirectory("old"), "Old", other), $"Aliases=\"{aliases}\" "));

    /// <summary>A library built as a project of its own. An enum needs the assembly that a project references for System.Enum.</summary>
    private static string Reference(string name, string source, string aliases = "")
        => $"<ProjectReference Include=\"{Fixture.Create(name, source).ProjectPath}\" Aliases=\"{aliases}\" />";

    /// <summary>A value that holds only commas makes the compiler leave the reference out.</summary>
    [TestMethod]
    [DataRow("old", 100, DisplayName = "an alias hides the class")]
    [DataRow(",", 100, DisplayName = "no alias at all leaves the reference out")]
    [DataRow("Global, old", 1000, DisplayName = "global as well shows the class")]
    public Task NameInAClauseMeansTheConstantTheCompilerSaw(string aliases, int limit)
        => CompilerOptionTests.AssertReadAsCompiledAsync(correct => Project(Clamp(correct ? limit : limit + 900), aliases));

    /// <summary>Both libraries have the class Rules.Limits. Without the alias the name is ambiguous.</summary>
    [TestMethod]
    [DataRow("Limits.Max", "", 100, DisplayName = "one is hidden")]
    [DataRow("old::Rules.Limits.Max", "extern alias old;", 1000, DisplayName = "the file names the alias")]
    public Task LibrariesWithTheSameTypeAreKeptApart(string clause, string head, int limit)
        => CompilerOptionTests.AssertReadAsCompiledAsync(correct => Project(Clamp(correct ? limit : limit + 1, clause, head), "old", Current.Replace("100", "1000", StringComparison.Ordinal)));

    /// <summary>
    /// The difference of two enum values is computed in the integer type behind the enum. Another library, or the project itself, has an enum
    /// with the same full name and a wider one, with which the wrong body would fit the clause.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "in another library")]
    [DataRow(true, DisplayName = "in the project")]
    public Task EnumBehindAnAliasIsNotTakenForItsNamesake(bool own)
    {
        const string current = "namespace Rules { public enum Color : long { Red = 1 } }";
        return CompilerOptionTests.AssertReadAsCompiledAsync(correct => CompilerOptionTests.Create($$"""
            extern alias old;
            using Selvage;

            public static class Delivery
            {
                [Verify]
                public static long Difference(int x, int y)
                {
                    Spec.Ensures((long r) => r == (long)((old::Rules.Color)x - (old::Rules.Color)y));
                    return {{(correct ? "unchecked(x - y)" : "(long)x - y")}};
                }
            }
            {{(own ? current : "")}}
            """, items: Reference("Old", current.Replace("long", "int", StringComparison.Ordinal), "old") + (own ? "" : Reference("Current", current))));
    }

    /// <summary>
    /// MSBuild builds several libraries with worker processes. Below <c>dotnet test</c> a new worker holds the output of the build, and the tool must
    /// not wait until it ends. The salt keeps workers of other builds away, so that new ones have to start.
    /// </summary>
    [TestMethod]
    public async Task ToolDoesNotWaitForTheWorkersOfMSBuild()
    {
        var references = string.Concat(Enumerable.Range(1, 8).Select(i => Reference("Part" + i, $"public static class Part{i};")));
        var fixture = CompilerOptionTests.Create("""
            using Selvage;

            public static class Delivery
            {
                [Verify]
                public static int Same(int x)
                {
                    Spec.Ensures((int r) => r == x);
                    return x;
                }
            }
            """, items: references);
        var below = new Dictionary<string, string?> { ["MSBUILDENSURESTDOUTFORTASKPROCESSES"] = "1", ["MSBUILDNODEHANDSHAKESALT"] = fixture.Directory };

        var run = await Cli.RunAsync(below, "catalog", "--project", fixture.ProjectPath);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "Delivery.Same");
    }

    /// <summary>
    /// The same without an alias: the project hides the enum of the library, and only a constant of the library still has its type. No name in
    /// the rule leads to it, and it counts with its own numbers. With the enum of the project the wrong body would be proven.
    /// </summary>
    [TestMethod]
    public async Task ConstantWhoseEnumTheProjectHidesCountsAsThatEnum() // issue 145
    {
        const string library = "namespace Rules; public enum Color : int { Red = 1 } public static class Paint { public const Color Usual = Color.Red; }";
        var fixture = CompilerOptionTests.Create("""
            using Selvage;

            public static class Delivery
            {
                [Verify]
                public static long Next(int x)
                {
                    Spec.Ensures((long r) => r == (long)(Rules.Paint.Usual + x));
                    return 1L + x;
                }

                [Verify]
                public static long Narrow(int x)
                {
                    Spec.Ensures((long r) => r == (long)(Rules.Paint.Usual + x));
                    return unchecked(1 + x);
                }
            }

            namespace Rules { public enum Color : long { Red = 1 } }
            """, items: Reference("Old", library));

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        Assert.IsTrue(File.Exists(fixture.AssemblyPath), "The compiler accepts the project: " + build.StandardOutput);
        // The constant has the enum over int of the library, so the sum overflows as in C#. The clause needs no name for that enum, because it is read where it is written.
        StringAssert.Contains(build.StandardOutput, $"{fixture.SourcePath}(9,9): error SEL2001: Method Next is refuted. Input (x = 2147483647): the DLL returns 2147483648.");
        var results = E2E.ReadResult(BuildTests.OutDir(fixture)).Results;
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r.Title == "Narrow").Status, build.StandardOutput);
    }

    /// <summary>
    /// With aliases a project can name a class of a library called mscorlib that only looks like an exception of .NET. The runtime does not catch
    /// its own exception with it, so the rule is wrong for one input the search does not find. It must not be proven (issue 142).
    /// </summary>
    [TestMethod]
    [DataRow("fake::System.OverflowException", false)]
    [DataRow("System.OverflowException", true)]
    public async Task CatchOfAClassBehindAnAliasIsNotTakenForOneOfDotNet(string type, bool ofDotNet)
    {
        var library = Fixture.Create("mscorlib", "namespace System { public class OverflowException : Exception { } }");
        BuildTests.AddProperties(library, "<AssemblyVersion>99.0.0.0</AssemblyVersion>");
        var fixture = CompilerOptionTests.Create($$"""
            extern alias fake;
            using Selvage;

            public static class Impostor
            {
                [Verify]
                public static int Next(int a)
                {
                    Spec.Ensures((int r) => r >= 0);
                    if ((a ^ (a >> 7)) * 16777619 != 445640477) return 0;
                    try { return checked(a + int.MaxValue); } catch ({{type}}) { return 0; }
                }
            }
            """, items: $"<ProjectReference Include=\"{library.ProjectPath}\" Aliases=\"fake\" />");

        var build = await BuildTests.BuildAsync(fixture, "-c", "Release");

        Assert.IsTrue(File.Exists(fixture.AssemblyPath), "The compiler accepts the class: " + build.StandardOutput);
        var result = E2E.ReadResult(BuildTests.OutDir(fixture)).Results.Single();
        Assert.AreEqual(ofDotNet, build.ExitCode == 0, build.StandardOutput);
        Assert.AreEqual(ofDotNet, result.Status == ResultStatus.Proven, result.Reason);
        Assert.AreEqual(!ofDotNet, result.Code == Codes.UnsupportedExtraction, result.Reason);
    }
}
