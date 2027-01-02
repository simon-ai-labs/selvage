using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Selvage.Tests;

/// <summary>What is said about the methods of a project before they have a rule (issue 409).</summary>
[TestClass]
public sealed class ProjectForecastTests
{
    // issue 548: as many parameters as a rule can have, and one more
    private const string Sixteen = "int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12, int a13, int a14, int a15, int a16";
    private const string Seventeen = Sixteen + ", int a17";

    internal static CSharpCompilation Project(string source, string path = "/work/Shop/Code.cs", OptimizationLevel optimization = OptimizationLevel.Release)
        => CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest), path, System.Text.Encoding.UTF8)],
            [.. TestAssemblies.Runtime, MetadataReference.CreateFromFile(typeof(Spec).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "netstandard.dll"))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization, allowUnsafe: true));

    internal static IReadOnlyList<MethodForecast> Forecast(string source)
    {
        var compilation = Project(source);
        Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), string.Join("\n", compilation.GetDiagnostics()));
        var (methods, problem) = ProjectForecast.Of(compilation, null, "/work/Shop", CancellationToken.None);
        Assert.IsNull(problem);
        return methods;
    }

    private static MethodForecast One(string members, string name = "M", string types = "")
        => Forecast($"using System; using Selvage;\n{types}\npublic static class T\n{{\n{members}\n}}\n").Single(m => m.Method.Contains("." + name + "(", StringComparison.Ordinal) || m.Method.EndsWith("." + name, StringComparison.Ordinal));

    /// <summary>For each verdict a method that gets it, and its neighbour that gets another one.</summary>
    [TestMethod]
    [DataRow("public static int M(int a) => a < 0 ? 0 : a;", CandidateVerdict.Readable, "public static int M(int a) => typeof(T).Name.Length + a;", CandidateVerdict.Outside, DisplayName = "readable")]
    [DataRow("private static int M(int a) => a < 0 ? 0 : a;", CandidateVerdict.Readable, $"private static int M({Seventeen}) => a1 + a17;", CandidateVerdict.SmallChange, DisplayName = "private")]
    [DataRow($"public static int M({Seventeen}) => a1 + a17;", CandidateVerdict.SmallChange, $"public static int M({Seventeen}) => typeof(T).Name.Length + a1;", CandidateVerdict.Outside, DisplayName = "seventeen parameters with a body outside")]
    [DataRow($"public static int M({Seventeen}) => a1 + a17;", CandidateVerdict.SmallChange, $"public static int M({Sixteen}) => a1 + a16;", CandidateVerdict.Readable, DisplayName = "seventeen parameters")]
    [DataRow("[Verify] public static int M(int a) { Spec.Ensures((int r) => r >= 0); return a < 0 ? 0 : a; }", CandidateVerdict.HasRule, "public static int M(int a) { return a < 0 ? 0 : a; }", CandidateVerdict.Readable, DisplayName = "has a rule")]
    [DataRow("public static int M(int a) => Math.Abs(a);", CandidateVerdict.Outside, "public static int M(int a) => Math.Max(a, 0);", CandidateVerdict.Readable, DisplayName = "calls outside")]
    [DataRow("public static Guid M(int a) => default;", CandidateVerdict.Outside, "public static long M(int a) => a;", CandidateVerdict.Readable, DisplayName = "type outside")]
    [DataRow("private static int f; public static int M => f;", CandidateVerdict.NotUseful, "public static int M(int a) => a + 1;", CandidateVerdict.Readable, DisplayName = "hands on a field")]
    [DataRow("public static int M { get; set; }", CandidateVerdict.NotUseful, "public static int M(int a) => a + 1;", CandidateVerdict.Readable, DisplayName = "written by the compiler")]
    public void EachVerdictHasANeighbourWithAnotherOne(string members, CandidateVerdict verdict, string neighbour, CandidateVerdict other)
    {
        var all = Forecast($"using System; using Selvage;\npublic static class T\n{{\n{members}\n}}\n");
        Assert.IsTrue(all.Count > 0 && all.All(m => m.Verdict == verdict), string.Join("\n", all));
        Assert.AreEqual(other, One(neighbour).Verdict);
    }

    [TestMethod]
    public void MembersOfARecordAreWrittenByTheCompiler()
    {
        var methods = Forecast("public sealed record Pair(int A, int B) { public int Sum() => A + B; }");
        Assert.AreEqual(CandidateVerdict.Readable, methods.Single(m => m.Method == "Pair.Sum()").Verdict);
        Assert.IsTrue(methods.Where(m => m.Method != "Pair.Sum()").All(m => m.Verdict == CandidateVerdict.NotUseful));
    }

    [TestMethod]
    public void TheReasonNamesItsLineAlsoInACalledMethod()
    {
        var methods = Forecast("""
            public static class T
            {
                public static int M(int a)
                {
                    if (a < 0)
                    {
                        return 0;
                    }

                    return Inner(a);
                }

                public static int Inner(int a)
                {
                    var b = a + 1;
                    return typeof(T).Name.Length + b;
                }
            }
            """);
        var inner = methods.Single(m => m.Method == "T.Inner(int)");
        Assert.AreEqual(new ForecastPlace("Code.cs", 13, 23), inner.Place);
        Assert.AreEqual(new ForecastPlace("Code.cs", 16, 9), inner.ReasonPlace);
        StringAssert.StartsWith(inner.Reason, "uses typeof");

        var outer = methods.Single(m => m.Method == "T.M(int)");
        Assert.AreEqual(CandidateVerdict.Outside, outer.Verdict);
        Assert.AreEqual(inner.ReasonPlace, outer.ReasonPlace);
        StringAssert.StartsWith(outer.Reason, "calls T.Inner, which uses typeof");
    }

    private const string Limits = """
        using System;

        public static class T
        {
            private static readonly int Limit = Environment.ProcessorCount;
            private static int _count;
            private static int _token;

            public static int Next(int a, int b)
            {
                if (a > 100)
                {
                    b = b * 2;
                }

                return a + b + Limit;
            }

            public static int NextCount(int a) => a + _count + 1;
            public static int NextToken(int a) => a + _token + 1;

            public static int Both(string s, int a)
            {
                if (s == "x")
                {
                    throw new ArgumentException(s.Trim());
                }

                return a + Environment.TickCount;
            }

            public static int Outer(string s, int a)
            {
                var b = a + 1;
                return Both(s, b) + Checked(s, b);
            }

            private static int Checked(string s, int a) => s == "x" ? throw new ArgumentException(s.Trim()) : a;

            public static int Inner(string s, int a)
            {
                Checked(s, a);
                return a + Environment.TickCount;
            }

            public static bool Second(string a)
            {
                if (a == "x")
                {
                    throw new ArgumentException(a.Trim());
                }

                return a.Substring(1) == "x";
            }

            public static int Address(int a)
            {
                if (a > 100)
                {
                    a = a * 2;
                }

                return a + DateTime.Now.Day;
            }
        }
        """;

    /// <summary>The line is that of the instruction that stands in the way, and the reason names that one, whatever else the text or the method contains.</summary>
    [TestMethod]
    [DataRow("Next(int, int)", 16, "uses the static field T.Limit;", DisplayName = "the initializer of the field has an offset too")]
    [DataRow("Both(string, int)", 29, "uses System.Environment.TickCount,", DisplayName = "a method of string before a throw")]
    [DataRow("Outer(string, int)", 29, "calls T.Both, which uses System.Environment.TickCount,", DisplayName = "the same in a called method")]
    [DataRow("Inner(string, int)", 43, "uses System.Environment.TickCount,", DisplayName = "the method of string is in a called method")]
    [DataRow("Second(string)", 53, "uses System.String.Substring,", DisplayName = "the second method of string")]
    [DataRow("Address(int)", 63, "uses the address of a variable", DisplayName = "the address of a variable, below an if")]
    public void TheReasonStandsAtWhatIsInTheWay(string method, int line, string reason) // issue 473
    {
        var found = Forecast(Limits).Single(m => m.Method == "T." + method);
        StringAssert.StartsWith(found.Reason, reason);
        Assert.AreEqual(line, found.ReasonPlace!.Line, found.Reason);
    }

    private const string Later = """
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Linq;

        public readonly struct Money
        {
            private readonly int _cents;
            public Money(int cents) { _cents = cents; }
            public int Twice() => _cents * 2;
        }

        public static class T
        {
            public static int Jumps(int a)
            {
                if (a > 100)
                {
                    a = a * 2;
                }

                var pair = (a > 3 ? a : 1, a);
                if (a > 1) pair = (2, pair.Item1);
                return pair.Item1 + pair.Item2;
            }

            public static int Writes(int a)
            {
                var pair = (a, 1);
                if (a > 100)
                {
                    pair.Item1 = 2;
                }

                return pair.Item1;
            }

            public static string Formats(int a)
            {
                if (a > 100)
                {
                    a = a * 2;
                }

                return a.ToString("X");
            }

            public static int Member(int a)
            {
                var pair = (new Money(a), 1);
                if (a > 100)
                {
                    a = a * 2;
                }

                return a + pair.Item1.Twice();
            }

            public static int Searches(int[] a, int b)
            {
                if (b > 100)
                {
                    b = b * 2;
                }

                return b + a.Last(x => x > 3);
            }

            public static bool Asks(List<string> a, int b)
            {
                if (b > 100)
                {
                    return true;
                }

                return a.All(x => x != null);
            }

            public static int Frozen(ImmutableArray<int> a, int b)
            {
                if (b > 100)
                {
                    b = b * 2;
                }

                return b + a.IndexOf(3);
            }

            public static bool Passed(IEnumerable<int> a, int b)
            {
                return b > 100 || a.All(x => x > 3);
            }

            public static int Counts(int[] a, int b)
            {
                if (b > 100)
                {
                    b = b * 2;
                }

                return b + a.Where(x => x > 3).Count();
            }

            public static IEnumerable<int> Made()
            {
                yield return 1;
            }
        }
        """;

    /// <summary>The same for what came later. These reasons are found in an instruction, or in a pass over the whole method.</summary>
    [TestMethod]
    [DataRow("Jumps(int)", 22, "makes a tuple directly in a variable", DisplayName = "a tuple with a jump in a part")]
    [DataRow("Writes(int)", 32, "writes to Item1 of a tuple", DisplayName = "a part of a tuple that is written")]
    [DataRow("Formats(int)", 45, "makes a text of a number", DisplayName = "a number with a format")]
    [DataRow("Member(int)", 56, "calls a member of a part of a tuple on its address", DisplayName = "a member of a part of a tuple")]
    [DataRow("Searches(int[], int)", 66, "uses a generic method outside the model", DisplayName = "a search that is not described")]
    [DataRow("Asks(System.Collections.Generic.List<string>, int)", 76, "System.Linq.Enumerable.All asks a function for entries that are strings", DisplayName = "strings in a condition")] // issue 571
    [DataRow("Frozen(System.Collections.Immutable.ImmutableArray<int>, int)", 86, "uses System.Collections.Immutable", DisplayName = "a member of an ImmutableArray that is not described")] // issue 571
    [DataRow("Passed(System.Collections.Generic.IEnumerable<int>, int)", 91, "takes an IEnumerable<T>", DisplayName = "a sequence of the assembly, which no instruction shows")] // issue 571
    [DataRow("Counts(int[], int)", 101, "uses a query of Where or Select for something else", DisplayName = "a query that no ToArray and no ToList ends")] // issue 569
    public void TheReasonOfATupleATextOrASearchStandsThereToo(string method, int line, string reason) // issues 568, 574, 579
    {
        var found = Forecast(Later).Single(m => m.Method == "T." + method);
        StringAssert.StartsWith(found.Reason, reason);
        Assert.AreEqual(line, found.ReasonPlace!.Line, found.Reason);
    }

    [TestMethod]
    public void ANameOfTheProjectDoesNotChangeTheReason() // issue 473
    {
        var methods = Forecast(Limits);
        string Of(string name) => methods.Single(m => m.Method == "T." + name + "(int)").Reason!;
        StringAssert.Contains(Of("NextCount"), "it is not readonly");
        Assert.AreEqual(Of("NextCount"), Of("NextToken").Replace("_token", "_count", StringComparison.Ordinal));
    }

    [TestMethod]
    public void AReasonOfTheSignatureStandsAtTheNameOfTheMethod()
    {
        var method = One("public static Guid M(int a) => default;");
        StringAssert.Contains(method.Reason, "return type System.Guid is outside the profile");
        Assert.AreEqual(method.Place, method.ReasonPlace);
    }

    [TestMethod]
    [DataRow($"public static int M({Seventeen}) => a1 + a17;", "at most 16 parameters")]
    public void ASmallChangeIsNamed(string member, string change)
    {
        var method = One(member);
        Assert.AreEqual(CandidateVerdict.SmallChange, method.Verdict);
        StringAssert.Contains(method.Change, change);
        Assert.IsNotNull(method.Reason);
    }

    /// <summary>Every construct here is outside; a reader of the reason knows C# and neither IL nor the tables of a DLL.</summary>
    [TestMethod]
    [DataRow("public static int M(int a) => typeof(T).Name.Length + a;", "typeof")]
    [DataRow("public static unsafe int M(int a) { int* p = stackalloc int[4]; return p[0] + a; }", "a pointer or stackalloc")]
    [DataRow("public static object M(int a, object o) => a > 0 ? a : (object)a;", "object")]
    [DataRow("public static int M(double a) => (int)a;", "")]
    [DataRow("public static int M(int[] a) { a[0]++; return a[0]; }", "entry of an array")]
    [DataRow("public static int M(int a) { try { return a; } catch (Exception) { throw; } }", "")]
    [DataRow("public static int M(int a) { Console.WriteLine(a); return a; }", "System.Console.WriteLine")]
    [DataRow("public static int M(int a) => DateTime.Now.Day + a;", "the address of a variable")]
    [DataRow("public static string M(int a) => $\"{a}\";", "")]
    [DataRow("public static int M(int a) { var x = new int[a]; return x.Length; }", "array whose length")]
    [DataRow("public static int M(int a) { Func<int> f = () => a; Own o = b => b; return f() + o(a); } public delegate int Own(int b);", "")]
    [DataRow("public static int M(int a) { return Inner(a); static int Inner(int b) => typeof(T).Name.Length + b; }", "calls T.Inner, which uses typeof")]
    [DataRow("public static int M(int a) { Func<int, int> f = b => typeof(T).Name.Length + b; return f(a); }", "a lambda in M, which uses typeof")]
    [DataRow("private static int M(Guid a) => 1;", "parameter type System.Guid")]
    [DataRow("static readonly int[] Table = [1, 2, 3]; public static int M(int a) => Table[0] + a;", "static field")]
    [DataRow("static readonly string Kind = typeof(T).Name; public static int M(int a) => Kind.Length + a;", "static field")]
    [DataRow("static int s; public static int M(int a) { s = a; return s; }", "static field")]
    public void AReasonSpeaksOfCSharp(string member, string part)
    {
        var method = Forecast($"using System;\npublic static class T\n{{\n{member}\n}}\n").First(m => m.Method.StartsWith("T.M(", StringComparison.Ordinal));
        if (method.Verdict == CandidateVerdict.Readable)
        {
            Assert.AreEqual("", part, "This one is inside after all.");
            return;
        }

        StringAssert.Contains(method.Reason, part);
        AssertReadable(method);
    }

    internal static void AssertReadable(MethodForecast method)
    {
        Assert.IsNotNull(method.Reason, method.Method);
        Assert.IsGreaterThan(0, method.ReasonPlace!.Line, method.Method);
        foreach (var word in new[] { "0x", "opcode", "token", "offset", "IL ", "::", "newarr", "g__", "b__", "`", "ldtoken", "stack ", "proven" })
        {
            Assert.IsFalse(method.Reason.Contains(word, StringComparison.OrdinalIgnoreCase), $"{method.Method}: {method.Reason}");
        }
    }

    [TestMethod]
    public void SignalsAreCountedAndTheClausesOfARuleAreNot()
    {
        const string body = """
            {
                #
                if (a > 10 && b != 0)
                {
                    throw new InvalidOperationException();
                }

                count = checked(a + b);
                count++;
                return a switch { 1 => b, 2 => b * 2, _ => a };
            }
            """;
        const string caller = " public int First(int a) => M(a, 1) + M(a, 2); public int Second(int a) => M(a, 1);";
        MethodForecast In(string attribute, string clause) => Forecast("using System; using Selvage; public sealed class C { private int count; " + attribute + " public int M(int a, int b) " + body.Replace("#", clause) + caller + " }")
            .Single(m => m.Method == "C.M(int, int)");

        var expected = new MethodSignals { Branches = 4, ComparisonsWithConstants = 4, CheckedArithmetic = 1, UncheckedArithmetic = 2, Throws = 1, FieldsWritten = 1, Callers = 2 };
        Assert.AreEqual(expected, In("", "").Signals);
        Assert.AreEqual(expected, In("[Verify]", "Spec.Requires(a > 0 && b > 0); Spec.Ensures((int r) => r > 0);").Signals);
    }

    [TestMethod]
    public void TwoRunsGiveTheSameListInTheDocumentedOrder()
    {
        const string source = """
            public static class T
            {
                public static System.Guid Out(int a) => default;
                public static int Seventeen(int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12, int a13, int a14, int a15, int a16, int a17) => a1 + a17;
                public static int Plain(int a) => a + 1;
                public static int Zero(int a) => a < 0 ? 0 : a;
                public static int Zeros(int a, int b) => a < 0 ? 0 : b < 0 ? 0 : a;
            }
            """;
        Assert.AreEqual(EvidenceJson.Write(Forecast(source)), EvidenceJson.Write(Forecast(source)));
        CollectionAssert.AreEqual(new[] { "T.Zeros(int, int)", "T.Zero(int)", "T.Plain(int)", $"T.Seventeen({string.Join(", ", Enumerable.Repeat("int", 17))})", "T.Out(int)" }, Forecast(source).Select(m => m.Method).ToList());
    }

    [TestMethod]
    public void TheOptimisedCodeIsReadWhateverTheProjectSays()
    {
        const string source = "public static class T { public static int M(int a) { var b = a; if (b < 0) { b = 0; } return b; } }";
        var (methods, _) = ProjectForecast.Of(Project(source, optimization: OptimizationLevel.Debug), null, "/work/Shop", CancellationToken.None);
        Assert.AreEqual(CandidateVerdict.Readable, methods.Single().Verdict);
    }

    [TestMethod]
    public void AProjectThatDoesNotCompileIsAProblemAndNoEmptyList()
    {
        var (methods, problem) = ProjectForecast.Of(Project("public static class T { public static int M(int a) => nothing; }"), null, "/work/Shop", CancellationToken.None);
        Assert.IsEmpty(methods);
        StringAssert.Contains(problem, "CS0103");
    }

    [TestMethod]
    public void ACancelledTokenEndsIt()
        => Assert.ThrowsExactly<OperationCanceledException>(() => ProjectForecast.Of(Project("public static class T { public static int M(int a) => a; }"), null, "/work/Shop", new CancellationToken(true)));

    /// <summary>What a session answers about a method is what an assembly opened for it alone answers.</summary>
    [TestMethod]
    public void AnAssemblyOpenedOnceAnswersAsOneOpenedForEachMethod()
    {
        var path = typeof(ExitCodes).Assembly.Location;
        var image = File.ReadAllBytes(path);
        using var opened = new AssemblyImage(image);
        var source = new ProgramSource(opened, Path.GetDirectoryName(path));
        var tokens = AssemblyInspector.Methods(new MemoryStream(image)).Where(m => m.HasBody).Select(m => Convert.ToInt32(m.Token[2..], 16)).ToList();
        Assert.IsGreaterThan(100, tokens.Count);
        foreach (var token in tokens)
        {
            var (alone, shared) = (ProgramExtractor.Extract(image, token, [], beside: Path.GetDirectoryName(path)), ProgramExtractor.Extract(source, token, []));
            Assert.AreEqual((alone.Unsupported, alone.Uncovered, alone.Refusal, alone.Image is null), (shared.Unsupported, shared.Uncovered, shared.Refusal, shared.Image is null));
        }
    }
}
