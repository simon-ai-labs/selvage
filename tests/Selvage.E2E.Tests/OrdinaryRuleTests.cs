namespace Selvage.E2E.Tests;

/// <summary>Everyday rules that version 1.0.0 left open or explained badly, with the real prover.</summary>
[TestClass]
public sealed class OrdinaryRuleTests
{
    private static string Class(string methods) => $$"""
        using Selvage;

        namespace Ordinary;

        public static class Rules
        {
            private const int Floor = -10;

        {{methods}}
        }
        """;

    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Ordinary", Class(methods));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal));
    }

    // issue 351
    [TestMethod]
    [DataRow("float")]
    [DataRow("double")]
    public async Task FloatingClampNeedsTheNaNGuard(string type)
    {
        var fixture = Fixture.Create("FloatingClamp", Class($$"""
            [Verify] public static {{type}} Guarded({{type}} x)
            {
                Spec.Requires(!{{type}}.IsNaN(x));
                Spec.Ensures(({{type}} r) => r >= 0 && r <= 1);
                if (x < 0) return 0;
                if (x > 1) return 1;
                return x;
            }
            [Verify] public static {{type}} Leaky({{type}} x)
            {
                Spec.Ensures(({{type}} r) => r >= 0 && r <= 1);
                if (x < 0) return 0;
                if (x > 1) return 1;
                return x;
            }
            """));
        var output = fixture.NewOut();
        var run = await fixture.RunAsync("verify", output);
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(output).Results;
        Assert.HasCount(2, results);
        Assert.AreEqual(ResultStatus.Proven, results.Single(r => r.Rule.StartsWith("GUARDED", StringComparison.Ordinal)).Status, run.ToString());
        var failed = results.Single(r => r.Rule.StartsWith("LEAKY", StringComparison.Ordinal));
        Assert.AreEqual(ResultStatus.Refuted, failed.Status, run.ToString());
        Assert.AreEqual("NaN", failed.Counterexample!.Args.Single());
        Assert.AreEqual("NaN", failed.Counterexample.Actual);
    }

    [TestMethod]
    public async Task AccessorsAreProvenAndAWrongOneIsRefuted()
    {
        const string Correct = """
            public sealed class Account
            {
                private int _limit;
                private int _used;
                public int Free
                {
                    [Verify] get { Spec.Requires(_used >= 0 && _limit >= _used); Spec.Ensures((int r) => r >= 0 && r == _limit - _used); return _limit - _used; }
                }
                public int Limit
                {
                    get => _limit;
                    [Verify] set { Spec.Ensures(() => _limit == value && _used == Spec.Old(_used)); _limit = value; }
                }
            }
            """;
        var (proven, results) = await VerifyAsync(Correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        CollectionAssert.AreEquivalent(new[] { "get_Free", "set_Limit" }, results.Keys.ToArray());

        var (refuted, _) = await VerifyAsync(Correct.Replace("_limit >= _used", "_limit >= 0", StringComparison.Ordinal).Replace("_limit = value; }", "_limit = value + 1; }", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.All, "error SEL2001: Method get_Free is refuted. Input (this = new, this._limit = 0, this._used = 1): the DLL returns -1.");
        StringAssert.Contains(refuted.All, "error SEL2001: Method set_Limit is refuted.");
    }

    /// <summary>What a partial property reads stands in its implementing half; <c>get;</c> of the declaring half says nothing about it.</summary>
    /// <summary>As many parameters as a rule can have, and more truth values than the proof by cases takes. One that the code forgets is found, also the last (issue 548).</summary>
    [TestMethod]
    public async Task RuleOnSixteenParametersIsProvenAndAForgottenOneIsRefuted()
    {
        const string Correct = """
            [Verify]
            public static int Sum(int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12, int a13, int a14, int a15, int a16)
            {
                Spec.Ensures((int r) => r == a1 + a2 + a3 + a4 + a5 + a6 + a7 + a8 + a9 + a10 + a11 + a12 + a13 + a14 + a15 + a16);
                return a1 + a2 + a3 + a4 + a5 + a6 + a7 + a8 + a9 + a10 + a11 + a12 + a13 + a14 + a15 + a16;
            }
            public sealed class Meter
            {
                private int _start;
                [Verify]
                public int Read(int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12, int a13, int a14, int a15, int a16)
                {
                    Spec.Ensures((int r) => r == _start + a16);
                    return _start + a16;
                }
            }
            [Verify]
            public static bool Ready(bool a1, bool a2, bool a3, bool a4, bool a5, bool a6, bool a7, bool a8)
            {
                Spec.Ensures((bool r) => r == (a1 && a2 && a3 && a4 && a5 && a6 && a7 && a8));
                return a1 && a2 && a3 && a4 && a5 && a6 && a7 && a8;
            }
            """;

        var (proven, results) = await VerifyAsync(Correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        CollectionAssert.AreEquivalent(new[] { "Sum", "Read", "Ready" }, results.Keys.ToArray());

        var (refuted, _) = await VerifyAsync(Correct.Replace(" + a16;", ";", StringComparison.Ordinal).Replace(" && a8;", ";", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.All, "error SEL2001: Method Sum is refuted. Input (a1 = ");
        StringAssert.Contains(refuted.All, "error SEL2001: Method Ready is refuted. Input (a1 = true, a2 = true, a3 = true, a4 = true, a5 = true, a6 = true, a7 = true, a8 = false)");
    }

    [TestMethod]
    public async Task PartialPropertyIsReadWhereItsGetterStands()
    {
        static string Box(string name, string declaring, string implementing) => $$"""
            public sealed partial class {{name}}
            {
                private int _x;
                public int Raw() => _x;
                public partial int X {{declaring}}
                public partial int X {{implementing}}
                [Verify]
                public void Set{{name}}(int v)
                {
                    Spec.Ensures(() => X == v);
                    X = v;
                }
            }

            """;

        // After Set(5) the first X is 6 and the second one 7.
        var wrong = Fixture.Create("Partial", Class(Box("Plus", "{ get; set; } = 0;", "{ get => field + 1; set => field = value; }") + Box("Constant", "{ get; set; } = 0;", "{ get => 7; set => field = value; }")));
        var refused = await wrong.RunAsync("verify", wrong.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
        var lines = await File.ReadAllLinesAsync(wrong.SourcePath);
        var clauses = lines.Index().Where(l => l.Item.Contains("X == v", StringComparison.Ordinal)).Select(l => $"{wrong.SourcePath}({l.Index + 1},{l.Item.IndexOf('X', StringComparison.Ordinal) + 1}): error SEL1002").ToArray();
        Assert.HasCount(2, clauses);
        foreach (var clause in clauses)
        {
            StringAssert.Contains(refused.All, clause);
        }

        var correct = Box("Declared", "{ get; set; } = 0;", "{ get; set => field = value; }") + Box("Implemented", "{ get; set; }", "{ get; set => field = value; }") + Box("Named", "{ get; set; }", "{ get => _x; set => _x = value; }");
        var (proven, _) = await VerifyAsync(correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());

        // The getter names another field than the setter writes: the rule is read, and it is false.
        var (refuted, results) = await VerifyAsync(correct.Replace("set => field = value;", "set => field = value + 1;", StringComparison.Ordinal) + Box("Other", "{ get; set; } = 0;", "{ get => _x; set => field = value; }"));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        CollectionAssert.AreEquivalent(new[] { "SetDeclared", "SetImplemented", "SetOther" }, results.Where(r => r.Value.Status == ResultStatus.Refuted).Select(r => r.Key).ToArray(), refuted.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["SetNamed"].Status);
    }

    /// <summary>A user-defined conversion of null can return an object, so a clause with one is refused and never read as null.</summary>
    [TestMethod]
    public async Task UserDefinedConversionOfNullIsNotReadAsNull()
    {
        const string Correct = """
            public sealed class Money
            {
                public static implicit operator Money(string? s) => new Money();
            }
            [Verify]
            public static Money? F(Money? m)
            {
                Spec.Ensures((Money? r) => r == null);

                return null;
            }
            """;

        // F returns null, and the right side is a new Money: the DLL evaluates this clause to false.
        var wrong = Fixture.Create("Converted", Class(Correct.Replace("r == null", "r == (Money)(string?)null", StringComparison.Ordinal)));
        var refused = await wrong.RunAsync("verify", wrong.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
        var (line, text) = (await File.ReadAllLinesAsync(wrong.SourcePath)).Index().Single(l => l.Item.Contains("Spec.Ensures", StringComparison.Ordinal));
        StringAssert.Contains(refused.All, $"{wrong.SourcePath}({line + 1},{text.IndexOf("(Money)(string?)null", StringComparison.Ordinal) + 1}): error SEL1001");

        var (proven, results) = await VerifyAsync(Correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["F"].Status);

        var (refuted, _) = await VerifyAsync(Correct.Replace("return null;", "return m;", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
    }

    /// <summary>The == of a record asks the Equals of the object, and one written by hand can say that an object equals null: such a clause is refused and never read as is null.</summary>
    [TestMethod]
    public async Task RecordIsComparedWithNullOnlyWhereTheCompilerWroteEveryEquals()
    {
        const string Records = """
            public record Metal { public int Grams; }
            public sealed record Gold : Metal { public bool Equals(Gold? o) => true; public override int GetHashCode() => 0; }
            public record Paper { public virtual bool Equals(Paper? o) => true; public override int GetHashCode() => 0; }
            public sealed record Note : Paper;
            public sealed record Coin : Metal;

            """;
        const string Derived = "[Verify] public static bool Derived(Metal? a) { Spec.Ensures((bool r) => r == (a == null)); return a is null; }\n";
        const string Based = "[Verify] public static bool Based(Note? a) { Spec.Ensures((bool r) => r == (a == null)); return a is null; }\n";
        const string Plain = "[Verify] public static bool Plain(Coin? a) { Spec.Ensures((bool r) => r == (a == null)); return a is null; }\n";

        // For new Gold() and new Note() C# says a == null, and the methods return false.
        var wrong = Fixture.Create("Records", Class(Records + Derived + Based + Plain));
        var refused = await wrong.RunAsync("verify", wrong.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
        var lines = await File.ReadAllLinesAsync(wrong.SourcePath);
        foreach (var (method, reported) in new[] { ("Derived", true), ("Based", true), ("Plain", false) })
        {
            var (line, text) = lines.Index().Single(l => l.Item.Contains($" {method}(", StringComparison.Ordinal));
            var place = $"{wrong.SourcePath}({line + 1},{text.IndexOf("a == null", StringComparison.Ordinal) + 1}): error SEL1010";
            Assert.AreEqual(reported, refused.All.Contains(place, StringComparison.Ordinal), method + refused);
        }

        var correct = Records + (Derived + Based).Replace("a == null", "a is null", StringComparison.Ordinal) + Plain;
        var (proven, results) = await VerifyAsync(correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        Assert.HasCount(3, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), proven.ToString());

        var (refuted, _) = await VerifyAsync(Records + Plain.Replace("return a is null;", "return a is not null;", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
    }

    /// <summary>
    /// C# evaluates an argument and both sides of an operator before it asks whether a Nullable has a value (issue 135), and reads nothing from null. Each method does what its
    /// clause says, but for one input C# has no answer to the clause: the rule is false until the precondition excludes it.
    /// </summary>
    [TestMethod]
    public async Task OperandThatCSharpEvaluatesCountsAlsoWhereItIsNotNeeded()
    {
        static string Rules(string divisor, string box, string sum, string chosen) => $$"""
            public sealed class Box { public int B; }
            [Verify] public static int Argument(int? a, int d) { Spec.Requires(a.HasValue{{divisor}}); Spec.Ensures((int r) => a.GetValueOrDefault(1 / d) == r); return a!.Value; }
            [Verify] public static int Field(int? a, Box? b) { Spec.Requires(a != null{{box}}); Spec.Ensures((int r) => a.GetValueOrDefault(b!.B) == r); return a!.Value; }
            [Verify] public static bool Equal(int? a, int d) { Spec.Requires(a == null{{divisor}}); Spec.Ensures((bool r) => (a == 1 / d) == r); return false; }
            [Verify] public static bool Less(int? a, int d) { Spec.Requires(a == null{{divisor}}); Spec.Ensures((bool r) => (a < 1 / d) == r); return false; }
            [Verify] public static bool LessField(int? a, Box? b) { Spec.Requires(a == null{{box}}); Spec.Ensures((bool r) => (a < b!.B) == r); return false; }
            [Verify] public static bool Sum(int? a, int d) { Spec.Requires(true{{divisor}}); Spec.Ensures((bool r) => (a + 1 / d).HasValue == r); return a.HasValue; }
            [Verify] public static bool CheckedSum(int? a) { Spec.Requires(true{{sum}}); Spec.Ensures((bool r) => checked(a + 1).HasValue == r); return a.HasValue; }
            [Verify] public static int NoValue(int? a, bool c) { Spec.Requires(a != null{{chosen}}); Spec.Ensures((int r) => (c ? a : null)!.Value == r); return c ? a!.Value : 0; }
            [Verify] public static int NoText(string? a, bool c) { Spec.Requires(a != null{{chosen}}); Spec.Ensures((int r) => (c ? a : null)!.Length == r); return c ? a!.Length : 0; }
            """;

        var (refuted, wrong) = await VerifyAsync(Rules("", "", "", ""));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        Assert.HasCount(9, wrong);
        Assert.IsTrue(wrong.Values.All(r => r.Status == ResultStatus.Refuted), refuted.ToString());
        foreach (var (method, input) in new[]
        {
            ("Argument", "a = 0, d = 0"), ("Field", "a = 0, b = null"), ("Equal", "a = null, d = 0"), ("Less", "a = null, d = 0"), ("LessField", "a = null, b = null"),
            ("CheckedSum", "a = 2147483647"),
        })
        {
            StringAssert.Contains(refuted.All, $"error SEL2001: Method {method} is refuted. Input ({input})");
        }

        var (proven, results) = await VerifyAsync(Rules(" && d != 0", " && b != null", " && (a == null || a < int.MaxValue)", " && c"));
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        Assert.HasCount(9, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), proven.ToString());
    }

    /// <summary>The message names the return that an input without a value reaches, also behind an operator on it (issue 251).</summary>
    [TestMethod]
    public async Task OperatorOnAMissingValueShowsItsCounterexample()
    {
        const string Methods = """
            [Verify] public static int Minus(int? a) { Spec.Ensures((int r) => r == 2); if (-a == null) { return 1; } return 2; }
            [Verify] public static int Not(bool? b) { Spec.Ensures((int r) => r == 2); if ((!b).HasValue) { return 2; } return 3; }
            """;
        var wrong = Fixture.Create("Ordinary", Class(Methods));
        var refuted = await wrong.RunAsync("verify", wrong.NewOut(), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        var lines = await File.ReadAllLinesAsync(wrong.SourcePath);
        foreach (var (method, input, value) in new[] { ("Minus", "a = null", 1), ("Not", "b = null", 3) })
        {
            var (line, text) = lines.Index().Single(l => l.Item.Contains($" {method}(", StringComparison.Ordinal));
            var reached = $"{wrong.SourcePath}({line + 1},{text.IndexOf($"return {value};", StringComparison.Ordinal) + 1})";
            StringAssert.Contains(refuted.All, $"{reached}: error SEL2001: Method {method} is refuted. Input ({input}): the DLL returns {value}.");
        }

        var (proven, correct) = await VerifyAsync(Methods.Replace("Ensures((int r) => r == 2); if (-a", "Ensures((int r) => r == (a == null ? 1 : 2)); if (-a", StringComparison.Ordinal)
            .Replace("Ensures((int r) => r == 2); if ((!b)", "Ensures((int r) => r == (b == null ? 3 : 2)); if ((!b)", StringComparison.Ordinal));
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        Assert.HasCount(2, correct);
        Assert.IsTrue(correct.Values.All(r => r.Status == ResultStatus.Proven), proven.ToString());
    }

    /// <summary>A member of an extension block can be called like the one of Nullable and does something else: the clause is refused where it calls it.</summary>
    [TestMethod]
    public async Task ExtensionMemberNamedLikeOneOfNullableIsACall()
    {
        const string Extension = "\npublic static class Ext { extension(int? x) { public int GetValueOrDefault(int a, int b) => 78; public int GetValueOrDefault(long d) => 79; } }\n";
        const string Rule = "[Verify] public static int F(int? a) { Spec.Requires(a != null); Spec.Ensures((int r) => a.GetValueOrDefault(5) == r); return a!.Value; }";

        // For a = 3 the method returns 3, and the clauses compare it with 78 and 79.
        foreach (var call in new[] { "a.GetValueOrDefault(5, 6)", "a.GetValueOrDefault(5L)" })
        {
            var wrong = Fixture.Create("Extended", Class(Rule.Replace("a.GetValueOrDefault(5)", call, StringComparison.Ordinal)) + Extension);
            var refused = await wrong.RunAsync("verify", wrong.NewOut(), "--format", "msbuild");
            Assert.AreEqual(ExitCodes.TechnicalError, refused.ExitCode, refused.ToString());
            var (line, text) = (await File.ReadAllLinesAsync(wrong.SourcePath)).Index().Single(l => l.Item.Contains("Spec.Ensures", StringComparison.Ordinal));
            StringAssert.Contains(refused.All, $"{wrong.SourcePath}({line + 1},{text.IndexOf(call, StringComparison.Ordinal) + 1}): error SEL1002");
        }

        var correct = Fixture.Create("Extended", Class(Rule) + Extension);
        var proven = await correct.RunAsync("verify", correct.NewOut(), "--format", "msbuild");
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
    }

    /// <summary>Static members of a struct (ADR-23): with the struct as parameter and result, and getters, which have no input at all.</summary>
    [TestMethod]
    public async Task StaticMembersOfAStructAreProvenAndWrongOnesAreRefuted()
    {
        const string Correct = """
            public enum Shape { None, Number = 4, List }
            public readonly record struct Kind(Shape Shape, int Class = 0)
            {
                public static Kind Number
                {
                    [Verify] get { Spec.Ensures((Kind r) => r.Shape == Shape.Number && r.Class == 0); return new(Shape.Number); }
                }
                internal static int Most
                {
                    [Verify] get { Spec.Ensures((int r) => r == 5); return 5; }
                }
                [Verify] public static Kind ListOf(Kind element) { Spec.Ensures((Kind r) => r.Shape == Shape.List && r.Class == element.Class); return new(Shape.List, element.Class); }
                [Verify] internal static bool IsKnown(int number) { Spec.Ensures((bool r) => r == (number >= 0 && number <= 5)); return number >= 0 && number <= Most; }
            }
            public struct Loose
            {
                private int _count;
                public Loose(int count) { _count = count; }
                [Verify] public static Loose Larger(Loose a, Loose b) { Spec.Ensures((Loose r) => r._count >= a._count && r._count >= b._count); Loose most = default; most = a._count > b._count ? a : b; return most; }
            }
            """;
        var fixture = Fixture.Create("Ordinary", Class(Correct));
        var outDir = fixture.NewOut();
        var proven = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        CollectionAssert.AreEquivalent(new[] { "get_Number", "get_Most", "ListOf", "IsKnown", "Larger" }, E2E.ReadResult(outDir).Results.Select(r => r.Title).ToArray());
        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(0, check.ExitCode, check.ToString());

        var (refuted, results) = await VerifyAsync(Correct.Replace("return new(Shape.Number);", "return new(Shape.Number, 1);", StringComparison.Ordinal).Replace("return 5;", "return 6;", StringComparison.Ordinal)
            .Replace("element.Class); }", "0); }", StringComparison.Ordinal).Replace("a._count > b._count", "a._count < b._count", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Refuted), refuted.ToString());
        StringAssert.Contains(refuted.All, "error SEL2001: Method get_Number is refuted. Input (): the DLL returns an object of Ordinary.Rules/Kind, afterwards result.Shape = Number (4), result.Class = 1.");
        StringAssert.Contains(refuted.All, "error SEL2001: Method get_Most is refuted. Input (): the DLL returns 6.");
        StringAssert.Contains(refuted.All, "error SEL2001: Method ListOf is refuted. Input (element = new, element.Shape = ");
        StringAssert.Contains(refuted.All, "error SEL2001: Method IsKnown is refuted. Input (number = 6): the DLL returns true, expected false.");
        StringAssert.Contains(refuted.All, "error SEL2001: Method Larger is refuted. Input (a = new, a._count = 0, b = new, b._count = 1)");
    }

    /// <summary>A literal and <c>default</c> of a struct in one method, with the struct as the second type of the assembly: until 1.1.0 the constructor of a string had the same token there (issue 229).</summary>
    [TestMethod]
    public async Task LiteralAndDefaultOfAStructAreProvenWhereverTheStructStands()
    {
        const string Shop = """
            public static class Shop
            {
                [Verify]
                public static Price Of(string code, int cents)
                {
                    Spec.Ensures((Price r) => code != "free" || r.Cents == 0);

                    if (code == "free")
                    {
                        return default;
                    }

                    return new Price(cents);
                }

                [Verify]
                public static Price Only(string code, int cents)
                {
                    Spec.Ensures((Price r) => r.Cents == (code == "free" ? cents : 0));

                    Price price = default;
                    if (code == "free")
                    {
                        price = new Price(cents);
                    }

                    return price;
                }
            }

            """;
        const string Price = "public readonly struct Price { public readonly int Cents; public Price(int cents) { Cents = cents; } }\n";
        foreach (var source in new[] { Shop + Price, Price + Shop })
        {
            var fixture = Fixture.Create("Shop", "using Selvage;\n\n" + source);
            var outDir = fixture.NewOut();
            var proven = await fixture.RunAsync("verify", outDir);
            Assert.AreEqual(0, proven.ExitCode, proven.ToString());
            CollectionAssert.AreEquivalent(new[] { "Of", "Only" }, E2E.ReadResult(outDir).Results.Select(r => r.Title).ToArray());
        }

        var wrong = Fixture.Create("Shop", "using Selvage;\n\n" + (Shop + Price).Replace("r.Cents == 0", "r.Cents == 1", StringComparison.Ordinal));
        var wrongOut = wrong.NewOut();
        var refuted = await wrong.RunAsync("verify", wrongOut, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.All, $"{wrong.SourcePath}(12,13): error SEL2001: Method Of is refuted. Input (code = \"free\", cents = 0)");
        Assert.AreEqual(ResultStatus.Proven, E2E.ReadResult(wrongOut).Results.Single(r => r.Title == "Only").Status);
    }

    [TestMethod]
    [DataRow("public struct S { public int A; [Verify] public static S M(S a) { Spec.Ensures((S r) => r.A == 1); a.A = 1; return a; } }", "has an invalid path", DisplayName = "changes a struct in place")]
    [DataRow("public struct S { public static int Made; static S() { Made = 1; } [Verify] public static int M(int a) { Spec.Ensures((int r) => r == a); return a; } }", "has a static constructor", DisplayName = "static constructor")]
    [DataRow("public struct S { public static int Made = 1; public int A; [Verify] public static int M(S a) { Spec.Ensures((int r) => r == a.A); return a.A; } }", "is not an ordinary class", DisplayName = "initializer of a static field, with the struct as parameter")]
    [DataRow("public struct S { public static int Made; public static int M { [Verify] get { Spec.Ensures((int r) => r == 0); return Made; } } }", "uses the static field", DisplayName = "getter of a field that changes")]
    public async Task StaticMemberOfAStructOutsideTheModelStaysOpen(string source, string reason)
    {
        var (run, results) = await VerifyAsync(source);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.UnsupportedExtraction, results.Values.Single().Code, run.ToString());
        StringAssert.Contains(run.All, reason);
    }

    /// <summary>A quotient as the width of a shift, compared with every pair of two enums: over a hundred goals, more than the default limit of Lean for one theorem.</summary>
    [TestMethod]
    public async Task ManyPathsOverTwoEnumsAreProven()
    {
        var (run, results) = await VerifyAsync("""
                public enum N { SByte, Byte, Int16, UInt16, Int32, UInt32, Int64, UInt64 }
                public enum T { Bool, Int32, Int64, UInt32, UInt64 }
                internal static int Bits(N n) => 8 << ((int)n / 2);
                internal static T Type(N n) => n switch { N.UInt32 => T.UInt32, N.Int64 => T.Int64, N.UInt64 => T.UInt64, _ => T.Int32 };

                [Verify] public static bool Computes(N number, T type)
                {
                    Spec.Requires(number >= N.SByte && number <= N.UInt64);
                    Spec.Ensures((bool r) => r == ((number == N.Int32 && type == T.Int32) || (number == N.UInt32 && type == T.UInt32) || (number == N.Int64 && type == T.Int64) || (number == N.UInt64 && type == T.UInt64)));
                    return Bits(number) >= 32 && Type(number) == type;
                }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["Computes"].Status);
    }

    /// <summary>
    /// Every text that is read may be the same object as an earlier one. The rule repeats the comparisons of the method, in the other order here, and asks
    /// for more than the first difference.
    /// </summary>
    [TestMethod]
    public async Task ObjectsWithSeveralStringsAreComparedAndAForgottenOneIsRefuted()
    {
        const string Correct = """
            public sealed class Place
            {
                public string? Street { get; private set; }
                public int Number { get; private set; }
                public string? Town { get; private set; }
                public string? Country { get; private set; }

                [Verify] public bool Equals(Place? other)
                {
                    Spec.Ensures((bool r) => r == (other != null && other.Country == Country && other.Town == Town && Number == other.Number && other.Street == Street));
                    return other != null && Street == other.Street && Number == other.Number && Country == other.Country && Town == other.Town;
                }

                [Verify] public bool Differs(Place? other)
                {
                    Spec.Ensures((bool r) => r == (other == null || Street != other.Street || Town != other.Town));
                    if (ReferenceEquals(this, other)) return false;
                    return other is null || Street != other.Street || Town != other.Town;
                }
            }
            """;
        var (proven, results) = await VerifyAsync(Correct);
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        CollectionAssert.AreEquivalent(new[] { "Equals", "Differs" }, results.Keys.ToArray());

        var (refuted, _) = await VerifyAsync(Correct.Replace(" && Town == other.Town;", ";", StringComparison.Ordinal).Replace("|| Town != other.Town;", "|| Town == other.Town;", StringComparison.Ordinal));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.All, "error SEL2001: Method Equals is refuted.");
        StringAssert.Contains(refuted.All, "error SEL2001: Method Differs is refuted.");
    }

    /// <summary>Each string may be null and may be one object with each other one. Neither may double what is left to prove (issue 245).</summary>
    [TestMethod]
    [DataRow(4)]
    [DataRow(6)]
    public async Task ObjectsWithManyStringsAreComparedAndAForgottenOneIsRefuted(int count) // issue 245
    {
        var names = new[] { "From", "To", "Line", "Car", "Seat", "Deck" }[..count];
        static string Compared(IEnumerable<string> names) => string.Join(" && ", names.Select(n => $"a.{n} == b.{n}"));
        string Code(int compared) => $$"""
            public sealed class Trip { {{string.Join(' ', names.Select(n => $"public string? {n};"))}} }
            public static class Trips
            {
                [Verify] public static bool Same(Trip a, Trip b)
                {
                    Spec.Requires(a != null && b != null);
                    Spec.Ensures((bool r) => r == ({{Compared(names)}}));
                    return {{Compared(names[..compared])}};
                }
            }
            """;
        var (proven, results) = await VerifyAsync(Code(count));
        Assert.AreEqual(0, proven.ExitCode, proven.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["Same"].Status);

        var (refuted, _) = await VerifyAsync(Code(count - 1));
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, refuted.ToString());
        StringAssert.Contains(refuted.All, "error SEL2001: Method Same is refuted.");
    }

    [TestMethod]
    public async Task NegativeBoundsMixedConditionsAndLargeConstantsAreProven()
    {
        var (run, results) = await VerifyAsync("""
                [Verify] public static int NextFrom(int a) { Spec.Requires(a >= -5 && a <= 5); Spec.Ensures((int r) => r >= -4); return checked(a + 1); }
                [Verify] public static int FromFloor(int a) { Spec.Requires(a >= Floor && a <= 5); Spec.Ensures((int r) => r >= -9); return checked(a + 1); }
                [Verify] public static long Lower(long a) { Spec.Requires(a >= 0L && a <= 5L); Spec.Ensures((long r) => r >= -4L); return checked(a - 4L); }
                [Verify] public static int Abs(int a) { Spec.Requires(a != int.MinValue); Spec.Ensures((int r) => r >= 0); return a < 0 ? checked(0 - a) : a; }

                [Verify] public static bool MaySignIn(int status, bool passwordMatches, int failures)
                {
                    Spec.Ensures((bool r) => r == (status == 1 && passwordMatches && failures < 5));
                    return status == 1 && passwordMatches && failures < 5;
                }

                [Verify] public static bool Four(int n, bool a, bool b, bool c, bool d) { Spec.Ensures((bool r) => r == (n > 0 && a && b && c && d)); return n > 0 && a && b && c && d; }

                [Verify] public static bool Early(bool x, bool y, long a, long b, long c)
                {
                    Spec.Ensures((bool r) => r == (x && !y && a >= b && c > 0L));
                    if (!x || y) return false;
                    return a >= b && c > 0L;
                }

                [Verify] public static int Owners(int owners, bool wasOwner, bool isOwner)
                {
                    Spec.Requires(owners >= 1 && owners <= 1_000_000);
                    Spec.Ensures((int r) => r >= 0);
                    Spec.Ensures((int r) => wasOwner && !isOwner ? r == checked(owners - 1) : !wasOwner && isOwner ? r == checked(owners + 1) : r == owners);
                    if (wasOwner && !isOwner) return checked(owners - 1);
                    return !wasOwner && isOwner ? checked(owners + 1) : owners;
                }

                [Verify] public static long Deadline(long at)
                {
                    Spec.Requires(at >= 0L && at <= 1_000_000_000L);
                    Spec.Ensures((long r) => checked(r - at) == 2_592_000L);
                    return checked(at + 2_592_000L);
                }

                [Verify] public static long Tax(long net)
                {
                    Spec.Requires(net >= 0L && net <= 1_000_000_000L);
                    Spec.Ensures((long r) => r == checked(net * 19L));
                    return checked(net * 19L);
                }

                [Verify] public static long LineTotal(int quantity, int price) { Spec.Ensures((long r) => r == (long)quantity * price); return (long)quantity * price; }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(11, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
    }

    [TestMethod]
    public async Task DefectsBehindAConstantOfTheCodeAndOverflowsAreNamed()
    {
        var (run, results) = await VerifyAsync("""
                [Verify] public static bool Rare(long a) { Spec.Ensures((bool r) => r); return a != 7_777_777L; }
                [Verify] public static bool Clause(int a) { Spec.Ensures((bool r) => checked(a + 1) > a); return true; }
                [Verify] public static int Throws(int a) { Spec.Ensures((int r) => r == checked(a + 1)); return checked(a + 1); }
                [Verify] public static long Tax(long net) { Spec.Requires(net >= 0L && net <= 1000L); Spec.Ensures((long r) => r == checked(net * 19L)); return checked(net * 18L); }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Code == Codes.Refuted), run.ToString());
        StringAssert.Contains(run.Out, "Input (a = 7777777): the DLL returns false");
        StringAssert.Contains(run.Out, "Input (a = 2147483647): the DLL returns true.");
        StringAssert.Contains(run.Out, "(bool r) => checked(a + 1) > a");
        StringAssert.Contains(run.Out, "overflows for this input");
        StringAssert.Contains(run.Out, "the DLL throws System.OverflowException");
    }

    // The examples of an open rule are true: a square divided by 4 never leaves 2, and no fact says so.
    [TestMethod]
    public async Task OpenProofNamesTheClauseOfTheSourceAndNothingOfTheProver()
    {
        var (run, _) = await VerifyAsync("""
                [Verify] public static long Area(int a, int b)
                {
                    Spec.Requires(a >= 0 && b >= 0);
                    Spec.Ensures((long r) => r == (long)(a - b) * (a - b));
                    Spec.Ensures((long r) => r % 4L != 2L);
                    return (long)(a - b) * (a - b);
                }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var line = run.Out.Split('\n').Single(l => l.Contains("SEL3001", StringComparison.Ordinal));
        StringAssert.Contains(line, "not shown is (long r) => r % 4L != 2L in ");
        Assert.DoesNotContain("(long r) => r == (long)(a - b) * (a - b)", line, "The clause that was shown is not named.");
        // issue 214
        StringAssert.Contains(line, "inputs tried violates the rule, which proves nothing. Next step: Check this clause for the path named by hand.");
        foreach (var inner in new[] { "omega", "hull", "Lean", "simp" })
        {
            Assert.DoesNotContain(inner, line);
        }
    }

    private const string ProductsOfVariables = """
            [Verify] public static int Distance(int x, int y)
            {
                Spec.Requires(x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000);
                Spec.Ensures((int r) => r >= 0);
                return x * x - 4 * x * y + 4 * y * y;
            }

            [Verify] public static int Bounded(int x, int y)
            {
                Spec.Requires(x >= -1000 && x <= 1000 && y >= -1000 && y <= 1000);
                Spec.Ensures((int r) => r <= 4000000);
                return x * x - 2 * x * y + y * y;
            }

            [Verify] public static int Spread(int a, int b, int c, int d)
            {
                Spec.Requires(a >= -1000 && a <= 1000 && b >= -100 && b <= 100 && c >= -1000 && c <= 1000 && d >= -100 && d <= 100);
                Spec.Ensures((int r) => r <= 1110000);
                return (a - b) * c + d * d;
            }
        """;

    /// <summary>What is known about the three products leads to more linear constraints than the prover ever gets through. The rule is open with its clause, and the
    /// other question about the same body is proven. So is <c>Spread</c>, which needs some thousands of constraints in one step.</summary>
    [TestMethod]
    public async Task TooManyConstraintsAboutProductsLeaveTheRuleOpenWithItsClause()
    {
        var (run, results) = await VerifyAsync(ProductsOfVariables);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["Bounded"].Status, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, results["Spread"].Status, run.ToString());
        var lines = Class(ProductsOfVariables).Split('\n').ToList();
        int Line(string text) => lines.FindIndex(l => l.Contains(text, StringComparison.Ordinal)) + 1;
        var open = run.Out.Split('\n').Single(l => l.Contains("SEL3001", StringComparison.Ordinal));
        StringAssert.Contains(open, $"Code.cs({Line("int Distance")},");
        StringAssert.Contains(open, "not shown is (int r) => r >= 0 in ");
        StringAssert.Contains(open, $"Code.cs({Line("r >= 0")},22)");
        Assert.DoesNotContain("Timeout", open);
        Assert.AreEqual(Codes.ProofOpen, results["Distance"].Code);
    }

    private const string OpenOnAPath = """
            [Verify] public static long Area(int a, int b)
            {
                Spec.Ensures((long r) => r % 4L != 2L);
                Spec.Ensures((long r) => r == 0L || a > 0);
                if (a <= 0)
                    return 0L;
                var least = 1;
                if (b < least)
                {
                    return 0L;
                }

                return (long)(a - b) * (a - b);
            }

            [Verify] public static long Choice(int kind, int a, int b)
            {
                Spec.Requires(a >= 0 && b >= 0);
                Spec.Ensures((long r) => kind != 2 || r % 4L != 2L);
                switch (kind)
                {
                    case 1: return a;
                    case 2: return (long)(a - b) * (a - b);
                    default: return b;
                }
            }

            [Verify] public static int Returns(bool scale, int a, int b)
            {
                Spec.Requires(a >= 0 && a <= 90000 && b >= 0 && b <= 90000 - a);
                Spec.Ensures((int r) => true);
                return scale ? checked(a * b) : a;
            }

            [Verify] public static long Straight(int a, int b)
            {
                Spec.Requires(a >= 0 && b >= 0);
                Spec.Ensures((long r) => r % 4L != 2L);
                return (long)(a - b) * (a - b);
            }
        """;

    [TestMethod]
    public async Task OpenProofNamesThePathOnWhichItIsOpen()
    {
        var (run, results) = await VerifyAsync(OpenOnAPath);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.IsTrue(results.Values.All(r => r.Code == Codes.ProofOpen), run.ToString());
        var lines = Class(OpenOnAPath).Split('\n').ToList();
        int Line(string text) => lines.FindIndex(l => l.Contains(text, StringComparison.Ordinal)) + 1;

        var area = results["Area"].Reason;
        StringAssert.Contains(area, $"({Line("r % 4L != 2L")},22) on the path where a <= 0 is false (line {Line("a <= 0")}) and b < least is false (line {Line("b < least")}), up to line {Line("return (long)(a - b) * (a - b);")}. None of the ");
        Assert.DoesNotContain("r == 0L || a > 0", area, "The clause that was shown is not named.");
        StringAssert.Contains(results["Choice"].Reason, $" on the path where case 2: is matched (line {Line("case 2:")}), up to line {Line("case 2:")}. ");
        StringAssert.Contains(results["Returns"].Reason, $"another exception on the path where scale is true (line {Line("scale ?")}), up to line {Line("scale ?")}. ");
        Assert.DoesNotContain("on the path", results["Straight"].Reason, "A method without a decision has one path.");
        foreach (var inner in new[] { "omega", "hull", "Lean", "simp" })
        {
            Assert.DoesNotContain(inner, run.Out);
        }
    }

    // issue 202
    [TestMethod]
    public async Task QuestionsOfOneStepShareAProcess()
    {
        // n * (n + 2) is one less than a square, so it is never below -1, but the library does not know it. It knows squares (issue 175) and products of neighbours (issue 428).
        const string members = """
            [Verify] public static long Both(int kind, int a, int b)
            {
                Spec.Requires(a >= 0 && b >= 0);
                Spec.Ensures((long r) => kind == 1 || r >= -1L);
                Spec.Ensures((long r) => kind != 1 || r == 9L || r != 9L);
                Spec.Ensures((long r) => kind != 1 || r > -2L);
                if (kind == 1) return (long)(a - b) * (a - b + 2L);
                if (kind == 2) return (long)(a - b) * (a - b + 2L);
                return 0;
            }

            [Verify] public static int Square(int x, int mode)
            {
                Spec.Requires(x >= -1000 && x <= 1000);
                Spec.Ensures((int r) => r >= -1);
                Spec.Ensures((int r) => mode == 1 || r <= 9);
                if (mode == 1) return x * (x + 2);
                if (mode == 2) return 9;
                return 0;
            }
        """;
        var fixture = Fixture.Create("Ordinary", Class(members));
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!.Split('.')[^1]);

        var both = results["Both"].Reason;
        StringAssert.Contains(both, "kind == 1 || r >= -1L in ");
        StringAssert.Contains(both, "kind == 1 is false");
        StringAssert.Contains(both, "kind == 2 is true");
        StringAssert.Contains(both, "kind != 1 || r > -2L in ");
        StringAssert.Contains(both, "kind == 1 is true");
        Assert.DoesNotContain("r != 9L", both, "The clause that was shown is not named.");
        Assert.DoesNotContain("r <= 9", results["Square"].Reason);

        int Processes(string rule) => (int)E2E.ReadJson(Path.Combine(E2E.ProfileDirectory(outDir), Timings.FileName))["rules"]!.AsArray().Single(r => (string?)r!["rule"] == results[rule].Rule)!
            ["phases"]!.AsArray().Single(p => (string?)p!["name"] == PhaseName.OpenParts)!["processes"]!;
        Assert.AreEqual(2, Processes("Square"), "All clauses, then both ways of the first decision.");
        Assert.AreEqual(3, Processes("Both"), "All clauses, then a file for each decision.");

        // issue 203
        var early = run.Out.IndexOf("Selvage: Square is not proven; asking which part is open.", StringComparison.Ordinal);
        Assert.IsTrue(early >= 0 && early < run.Out.IndexOf("SEL3001", StringComparison.Ordinal), run.ToString());
    }

    [TestMethod]
    public async Task PathOfARuleAboutObjectsReadsFieldsTheRuleDoesNotName()
    {
        const string source = """
            using Selvage;

            namespace Ordinary;

            public sealed class Order
            {
                private bool _closed;
                private long _total;
                public Order? Previous;

                [Verify] public void Add(int count, int price)
                {
                    Spec.Requires(count >= 0 && price >= 0);
                    Spec.Ensures(() => _total % 4L != 2L || Spec.Old(_total) != 0L);
                    if (_closed) return;
                    if (Previous != null) { _total = 1L; return; }
                    if (_total != 0L) return;
                    _total = (long)count * count - 2L * count * price + (long)price * price;
                }
            }
            """;
        var fixture = Fixture.Create("Ordinary", source);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        StringAssert.Contains(E2E.ReadResult(outDir).Results.Single().Reason,
            "on the path where _closed is false (line 15) and Previous != null is false (line 16) and _total != 0L is false (line 17). None of the ");
    }
}
