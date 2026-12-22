using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Selvage.Backend.Lean;

namespace Selvage.E2E.Tests;

/// <summary>
/// The model of programs (ADR-05) against the .NET runtime. Methods with local variables, switches, objects, calls, virtual calls and
/// lambdas are compiled with and without optimization. The runtime and Lean run each of them on the same inputs; every result and every
/// exception must agree. This is the check of what no proof covers: the semantics and the tables the extractor writes.
/// </summary>
[TestClass]
public sealed class ProgramModelTests
{
    private const string Classes = """
        using System;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Wide : long { A, B = 5000000000 }
        public class Cell
        {
            public int A; public long B; public bool C; public Tone T; public Wide W; public Cell Next;
            public Cell() { A = 1; }
            public Cell(int a, Cell next) { A = a; Next = next; }
            public int Twice { get; set; }
            public virtual int Kind() => 10;
            public virtual int Mixed(int x) => unchecked(Kind() + x);
            public int Sum() => checked(A + (Next == null ? 0 : Next.A));
            public Cell Add(int d) { A = checked(A + d); return this; }
        }
        public class Sub : Cell
        {
            public int Extra = 4;
            public Sub() : base(3, null) { }
            public override int Kind() => 20;
            public new int Sum() => 99;
        }
        public sealed class Last : Sub
        {
            public override int Kind() => checked(base.Kind() + Extra);
            public override int Mixed(int x) => unchecked(x - Kind());
        }
        public class Hides : Sub { public new virtual int Kind() => 77; }
        public sealed class Deep : Hides { public override int Kind() => 88; }
        public sealed record Coin(long Cents) { public Coin Half() => this with { Cents = unchecked(Cents - 5L) }; }
        public abstract class Shape { public abstract long Area(int n); public long Double(int n) => checked(Area(n) + Area(n)); }
        public sealed class Square : Shape { public override long Area(int n) => checked((long)n + n); }
        public sealed class Bar(long width) : Shape { public override long Area(int n) => checked(width - n); }
        public delegate int Pick(int a, bool b);
        """;

    private const string Methods = """
            static int Plus(int a, int b) => checked(a + b);
            static int Pair(int a, bool b) => b ? a : unchecked(-a);
            public static long Locals(long a, long b) { var t = a; t += b; var u = unchecked(t - 1); a = u; return checked(a + t); }
            public static int Jump(int a) { switch (a) { case 0: return 5; case 1: case 2: return 6; case 3: a = 9; break; case 4: return -1; default: return a; } return unchecked(a + a); }
            public static int Sparse(int a) => a switch { int.MinValue => 1, -1 => 2, 100 => 3, > 1000 => 4, >= 5 and < 9 => 5, _ => 6 };
            public static bool Range(long a) => a is > -5 and <= 100 or long.MaxValue;
            public static int Narrow(long a) => unchecked((int)a);
            public static int NarrowChecked(long a) => checked((int)a);
            public static long Negate(long a) => unchecked(-a);
            public static int NegateChecked(int a) => checked(-a);
            public static long Times(int a, int b) => checked((long)a * b);
            public static int Fields(int a, bool b) { var c = new Cell { A = a, C = b, B = 7 }; c.Next = c; c.Next.A = unchecked(c.A + 1); return c.C ? c.A : (int)c.Next.B; }
            public static int Fresh() { var c = new Cell(); return c.A + (c.C ? 1 : 0) + (int)c.B + (c.Next == null ? 100 : 0) + (int)c.T; }
            public static int Null(bool b) { Cell c = b ? new Cell() : null; return c.A; }
            public static int NullCall(bool b) { Cell c = b ? new Cell() : null; return c.Sum(); }
            public static void Store(bool b, int a) { Cell c = b ? new Cell() : null; c.A = a; }
            public static int Coalesce(bool b) { Cell c = b ? new Cell(8, null) : null; return c?.A ?? -8; }
            public static bool Same(bool b) { var c = new Cell(); var d = b ? c : new Cell(); return c == d; }
            public static int Virtual(int a) { Cell c = a switch { 0 => new Cell(), 1 => new Sub(), 2 => new Last(), 3 => new Hides(), _ => new Deep() }; return checked(c.Kind() * 1000 + c.Mixed(a) + c.Sum()); }
            public static int Hidden(bool b) { Hides h = b ? new Deep() : new Hides(); return h.Kind() - ((Cell)h).Kind(); }
            public static long Shapes(int a, bool b) { Shape s = b ? new Square() : new Bar(50L); return s.Double(a); }
            public static int Chain(int a) => new Cell(2, new Cell(5, null)).Add(a).Add(1).Sum();
            public static long Property(int a) { var c = new Cell { Twice = a }; c.Twice += 3; return c.Twice; }
            public static long Record(long a) { var c = new Coin(a); var d = c.Half(); return d.Cents == c.Cents ? 1 : unchecked(c.Cents - d.Cents); }
            public static int Static(int a, int b) => Plus(Plus(a, b), b);
            public static int Tones(Tone t, bool b) { var c = new Cell { T = b ? t : Tone.High, W = Wide.B }; return c.T == Tone.High && c.W == Wide.B ? (int)c.T : 0; }
            public static int Capture(int a, int b) { Func<int, int> f = x => checked(x + b); b = unchecked(b + 1); return f(a); }
            public static int Counter(int a) { var n = a; Action up = () => n = checked(n + 1); up(); up(); return n; }
            public static int Plain(int a) { Func<int, int> f = x => unchecked(x + x); return f(f(a)); }
            public static int Choice(int a, bool b) { Func<int, int> f = b ? x => unchecked(x + 1) : x => unchecked(x - 1); return f(a); }
            public static int Group(int a, bool b) { Func<int, int, int> f = Plus; Pick p = Pair; return p(f(a, 1), b); }
            public static int Method(int a) { var c = new Cell(3, null); Func<int> f = c.Sum; c.A = a; return f(); }
            public static int NoDelegate(bool b) { Func<int> f = b ? () => 4 : null; return f(); }
            public static int Throws(int a) { if (a < 0) throw new ArgumentException("negative"); return a; }
        """;

    /// <summary>Methods from a small grammar; the same ones in every run.</summary>
    private static string Generated(int count)
    {
        var random = new Random(20261222);
        string Of(params string[] choices) => choices[random.Next(choices.Length)];
        string Number(int depth) => depth == 0
            ? Of("a", "b", "i", "c.A", "d.A", "c.Next.A", "0", "1", "-1", "7", "int.MaxValue", "c.Twice")
            : random.Next(8) switch
            {
                // The choice keeps the compiler from folding a sum of constants, which it rejects if it overflows.
                0 => $"checked({Number(depth - 1)} + (q ? {Number(depth - 1)} : {Number(0)}))",
                1 => $"unchecked({Number(depth - 1)} - {Number(depth - 1)})",
                2 => $"({Truth(depth - 1)} ? {Number(depth - 1)} : {Number(depth - 1)})",
                3 => $"f({Number(depth - 1)})",
                4 => $"{Of("c", "d")}.{Of("Kind()", "Sum()", $"Mixed({Number(depth - 1)})")}",
                5 => $"unchecked((int)({Of("l", "c.B")} + {Number(depth - 1)}))",
                6 => $"({Number(depth - 1)} switch {{ 0 => {Number(depth - 1)}, 1 => 3, 2 => {Number(0)}, 3 => 8, _ => {Number(depth - 1)} }})",
                _ => Number(0),
            };
        string Truth(int depth) => depth == 0
            ? Of("q", "c.C", "a < b", "c == d", "c.Next == null", "l > 3L")
            : Of($"({Number(depth - 1)} {Of("<", "<=", ">", ">=", "==", "!=")} {Number(depth - 1)})", $"!({Truth(depth - 1)})", $"({Truth(depth - 1)} && {Truth(depth - 1)})", $"({Truth(depth - 1)} || {Truth(depth - 1)})");
        string Statement(int depth) => random.Next(9) switch
        {
            0 => $"i = {Number(2)};",
            1 => $"{Of("c", "d")}.A = {Number(2)};",
            2 => $"l = checked(l + {Number(1)});",
            3 => $"c.B = l; c.C = {Truth(1)};",
            4 => $"{Of("c.Next = d;", "d.Next = c;", "c.Next = null;", "d = c;", "c = new Last();", "d = new Cell(i, c);")}",
            5 => $"{Of("c", "d")}.Add({Number(1)});",
            6 when depth > 0 => $"if ({Truth(1)}) {{ {Statement(depth - 1)} }} else {{ {Statement(depth - 1)} }}",
            7 when depth > 0 => $"switch ({Number(1)}) {{ case 0: {Statement(depth - 1)} break; case 1: {Statement(depth - 1)} break; case 2: return {Number(1)}; default: {Statement(depth - 1)} break; }}",
            _ => $"f = x => {Of("unchecked(x + i)", "unchecked(x - a)", "c.A", "x")};",
        };
        var text = new StringBuilder();
        for (var n = 0; n < count; n++)
        {
            text.Append(CultureInfo.InvariantCulture, $"public static int G{n}(int a, int b, bool q) {{ var i = 2; long l = b; Cell c = {Of("new Cell()", "new Sub()", "new Last()")}; Cell d = {Of("c", "new Cell(b, c)", "new Deep()")}; Func<int, int> f = x => unchecked(x + b); ");
            text.AppendJoin(' ', Enumerable.Range(0, 4).Select(_ => Statement(2))).Append(CultureInfo.InvariantCulture, $" return {Number(3)}; }}\n");
        }

        return text.ToString();
    }

    private static byte[] Compile(string source, OptimizationLevel optimization)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll").Select(p => MetadataReference.CreateFromFile(p));
        using var image = new MemoryStream();
        var result = CSharpCompilation.Create("Model" + optimization, [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization)).Emit(image);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return image.ToArray();
    }

    private static IEnumerable<object[]> Inputs(MethodInfo method)
    {
        object[] Values(Type type) => type == typeof(bool) ? [false, true]
            : type == typeof(int) ? [0, 1, 2, 3, 4, 7, -1, 100, 1001, int.MaxValue, int.MinValue]
            : type == typeof(long) ? [0L, 1L, -5L, 100L, int.MaxValue + 1L, long.MaxValue, long.MinValue]
            : [.. new[] { 0, 5, -3, 4711 }.Select(v => Enum.ToObject(type, v))];
        var all = method.GetParameters().Select(p => Values(p.ParameterType)).Aggregate((IEnumerable<object[]>)[[]], (rows, values) => rows.SelectMany(r => values.Select(v => (object[])[.. r, v]))).ToList();
        // At most about twenty, spread over all combinations.
        return all.Where((_, i) => i % (all.Count / 20 + 1) == 0);
    }

    private static string Lean(object value) => value switch
    {
        bool b => b ? ".num (.i32 1)" : ".num (.i32 0)",
        long l => $".num (.i64 (BitVec.ofInt 64 ({l.ToString(CultureInfo.InvariantCulture)})))",
        _ => $".num (.i32 (BitVec.ofInt 32 ({Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)})))",
    };

    private static string Run(MethodInfo method, object[] arguments)
    {
        try
        {
            return method.Invoke(null, arguments) switch
            {
                null => "void",
                bool b => b ? "1" : "0",
                var number => Convert.ToString(number, CultureInfo.InvariantCulture)!,
            };
        }
        catch (TargetInvocationException)
        {
            return "threw";
        }
    }

    /// <summary>Runs the program of the image and writes the outcome as <see cref="Run"/> does.</summary>
    private const string Prelude = """
        import Selvage.Program
        open Selvage Selvage.Program

        /-- The static fields before the first use of a lambda: no delegate yet, and the one object of its class. -/
        def startWorld (i : Image) : World := i.statics.foldl (fun w s => match s.2 with
          | .instance c => match i.cls c with
            | some k => ⟨w.heap ++ [i.blank k], fun t => if t = s.1 then .ref (some w.heap.length) else w.statics t⟩
            | none => w
          | _ => w) ⟨[], fun _ => .ref none⟩

        def outcome (p : Program) (args : List Value) : String := match enter p p.image.entry args with
          | none => "no entry"
          | some f => match run p 2000 f (startWorld p.image) with
            | .returned none _ => "void"
            | .returned (some (.num (.i32 b))) _ => toString b.toInt
            | .returned (some (.num (.i64 b))) _ => toString b.toInt
            | .returned _ _ => "reference"
            | .threw => "threw"
            | .stuck => "stuck"
            | .outOfFuel => "out of fuel"

        def report (name : String) (i : Image) (inputs : List (List Value)) : IO Unit := match load i with
          | none => IO.println s!"{name}: does not decode"
          | some p => do
            if !p.valid then IO.println s!"{name}: invalid"
            for args in inputs do IO.println s!"{name}: {outcome p args}"

        """;

    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ProgramsEndInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var image = Compile($"{Classes}\npublic static class T\n{{\n{Methods}\n{Generated(40)}}}\n", optimization);
        var methods = Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in methods)
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, []);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var inputs = Inputs(method).ToList();
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval report \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]"))}]\nend {method.Name}\n\n");
            // The model knows no exception of another assembly: a path to one gets stuck, so that nothing is proven about it.
            expected.AddRange(inputs.Select(i => $"{method.Name}: {(method.Name == "Throws" && Run(method, i) == "threw" ? "stuck" : Run(method, i))}"));
        }

        var file = Path.Combine(E2E.NewDirectory("model"), "Programs.lean");
        await File.WriteAllTextAsync(file, lean.ToString());
        var run = await Cli.InToolEnvironmentAsync(async () =>
        {
            var library = await new LeanRunner("lake", TimeSpan.FromMinutes(10)).BuildLibraryAsync(E2E.ProofRoot);
            Assert.AreEqual(ToolOutcome.Ok, library.Outcome, library.Diagnostic);
            return await ProcessRunner.RunAsync("lake", ["env", "lean", file], E2E.ProofRoot, TimeSpan.FromMinutes(10));
        });
        var actual = run.StandardOutput.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.AreEqual(0, run.ExitCode, run.StandardOutput + run.StandardError);
        CollectionAssert.AreEqual(expected, actual, string.Join("\n", expected.Zip(actual).Where(p => p.First != p.Second).Take(20).Select(p => $"runtime {p.First}, model {p.Second}")));
        Assert.Contains(l => l.EndsWith(": threw", StringComparison.Ordinal), expected);
        Assert.Contains(l => l.StartsWith('G') && !l.EndsWith(": threw", StringComparison.Ordinal), expected);
    }
}
