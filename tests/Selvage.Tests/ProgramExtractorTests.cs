using System.Globalization;

namespace Selvage.Tests;

/// <summary>
/// The tables of a program and the reasons to refuse one (ADR-05). Whether the model computes what the runtime computes is shown by the
/// end-to-end test <c>ProgramModelTests</c>; here it is what the tables contain and what never gets into them.
/// </summary>
[TestClass]
public sealed class ProgramExtractorTests
{
    private const string Types = """
        using System;
        public enum Tone { Low, High }
        public enum Wide : long { A }
        public struct Point { public int X; }
        public class Cell
        {
            public int A; public bool B; public Tone T; public Wide W; public Cell Next; public string Name; public Point P; public Func<int> F; public double D;
            public virtual int Kind() => 1;
            public virtual int Open() => 1;
            public int Plain() => A;
        }
        public class Sub : Cell { public override int Kind() => 2; public override int Open() => Plain(); }
        public sealed class Last : Sub { public override int Kind() => base.Kind(); }
        public abstract class Shape { public abstract int Area(); }
        public sealed class Square : Shape { public override int Area() => 4; }
        public sealed class Loner { public int V; public int Get() => V; }
        public class Generic<T> { public T V; public int Get() => 1; }
        public interface IThing { int Do(); }
        public delegate int Own(int a);
        public delegate T OwnGeneric<T>(T a);
        public class Early { static Early() { if (Environment.ProcessId < 0) throw new Exception(); } public int V; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        public class Overlap { [System.Runtime.InteropServices.FieldOffset(0)] public int A; [System.Runtime.InteropServices.FieldOffset(0)] public int B; }
        public class Counter { public static int Total; }
        """;

    private static byte[] Compile(string members, string types = Types, OptimizationLevel optimization = OptimizationLevel.Release, params byte[][] references)
        => TestAssemblies.Compile("Extract", $"{types}\npublic static class T {{ {members} }}\n", optimization: optimization, references: references);

    private static ProgramExtraction Extract(string members, params FieldName[] named)
    {
        var image = Compile(members);
        return ProgramExtractor.Extract(image, TestImage.Method(image), named);
    }

    private static ProgramImage Program(string members, params FieldName[] named)
    {
        return Expect.Image(Extract(members, named));
    }

    [TestMethod]
    public void ProgramHoldsTheMethodFirstAndEverythingItReaches()
    {
        var program = Program("static int Two(int a) => a + a; public static int M(Cell c, int a) { var d = new Sub(); d.A = Two(a); return d.A + c.Plain(); }");

        Assert.AreEqual(program.Entry, program.Methods[0].Token);
        CollectionAssert.AreEqual(new[] { "T::M", "Cell::Plain", "Cell::.ctor", "Sub::.ctor", "T::Two" }, program.Methods.Select(m => m.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Cell::A" }, program.Fields.Select(f => f.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Cell", "Sub", "T" }, program.Classes.Select(c => c.Name).Order(StringComparer.Ordinal).ToArray());
        var (cell, sub) = (program.Classes.Single(c => c.Name == "Cell"), program.Classes.Single(c => c.Name == "Sub"));
        CollectionAssert.AreEqual(new[] { sub.Token, cell.Token }, sub.Bases.ToArray());
        Assert.IsFalse(sub.IsSealed);
        CollectionAssert.AreEqual(new[] { ProgramKind.Of(cell.Token), ProgramKind.Int32 }, program.Methods[0].Parameters.ToArray());
        Assert.AreEqual(ProgramKind.Int32, program.Methods[0].Returns);
        Assert.AreEqual(ExternalKind.ObjectInit, program.Externals.Single().Kind);
    }

    [TestMethod]
    public void FieldsTheContractNamesJoinTheTableWithTheirType()
    {
        FieldName Cell(string name) => new("Cell", name);
        var extraction = Extract("public static int M(Cell c) => 1;", Cell("B"), Cell("T"), Cell("W"), Cell("Next"), Cell("Name"), Cell("P"), Cell("F"), Cell("D"));
        ProgramShape Shape(string name) => extraction.Image!.Fields.Single(f => f.Token == extraction.Named[Cell(name)]).Kind.Shape;

        Assert.AreEqual(ProgramShape.Bool, Shape("B"));
        Assert.AreEqual(ProgramShape.Int32, Shape("T"));
        Assert.AreEqual(ProgramShape.Int64, Shape("W"));
        Assert.AreEqual(ProgramShape.Reference, Shape("Next"));
        Assert.AreEqual(ProgramKind.Object, extraction.Image!.Fields.Single(f => f.Name == "Cell::Name").Kind);
        Assert.AreEqual(ProgramKind.Object, extraction.Image!.Fields.Single(f => f.Name == "Cell::F").Kind);
        Assert.AreEqual(ProgramShape.Other, Shape("P"));
        Assert.AreEqual(ProgramShape.Other, Shape("D"));
        Assert.AreEqual("The assembly has no field Cell::Missing, which the contract names.", Extract("public static int M(Cell c) => 1;", Cell("Missing")).Unsupported);
    }

    [TestMethod]
    public void VirtualCallRunsTheOverrideOfEveryClassTheProgramKnowsExactly()
    {
        var program = Program("public static int M(bool b) { Cell c = b ? new Sub() : new Last(); return c.Kind(); }");
        string Name(int token) => program.Methods.Single(m => m.Token == token).Name;
        CollectionAssert.AreEquivalent(new[] { "Sub Cell::Kind Sub::Kind", "Last Cell::Kind Last::Kind" },
            program.Overrides.Select(o => $"{program.Classes.Single(c => c.Token == o.Class).Name} {Name(o.Method)} {Name(o.Target)}").ToArray());

        var isAbstract = Program("public static int M() { Shape s = new Square(); return s.Area(); }");
        Assert.IsEmpty(isAbstract.Methods.Single(m => m.Name == "Shape::Area").Body);
        Assert.HasCount(1, isAbstract.Overrides);

        Assert.AreEqual("The method T::M calls Cell::Kind, which a derived class can override (IL offset 1).", Extract("public static int M(Cell c) => c.Kind();").Unsupported);
        Expect.Accepted(Extract("public static int M(Loner c) => c.Get();").Unsupported, "Neighbouring case: the method is not virtual.");
    }

    [TestMethod]
    [DataRow("public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); }", true, DisplayName = "lambda without captured variables")]
    [DataRow("static int Two(int a) => a + a; public static int M(int a) { Func<int, int> f = Two; return f(a); }", false, DisplayName = "method group")]
    public void CacheOfADelegateIsKnownByWhatTheAssemblyStoresInIt(string members, bool bound)
    {
        var program = Program(members);
        var cache = program.Statics.Single(s => s.Method != 0);
        Assert.AreEqual(bound, cache.Bound);
        Assert.Contains(m => m.Token == cache.Method, program.Methods, "The method of the delegate belongs to the program.");
        Assert.AreEqual(bound ? 1 : 0, program.Statics.Count(s => s.Class != 0));
        CollectionAssert.IsSubsetOf(new[] { ExternalKind.DelegateNew, ExternalKind.DelegateInvoke }, program.Externals.Select(e => e.Kind).ToArray());
    }

    [TestMethod]
    [DataRow("public static int M(int a) { Own f = x => x; return f(a); }", null, DisplayName = "own delegate type")]
    [DataRow("public static int M(int a) { OwnGeneric<int> f = x => x; return f(a); }", "makes a delegate of another type than Action, Func or one of the assembly", DisplayName = "own generic delegate type")]
    [DataRow("public static int M(int a) { Predicate<int> f = x => x > 1; return f(a) ? 1 : 0; }", "T::M makes a delegate of another type than Action, Func or one of the assembly", DisplayName = "delegate type of another assembly")]
    [DataRow("public static int M(int a) { Func<int, int> f = Math.Abs; return f(a); }", "or one to a method of another assembly", DisplayName = "delegate to foreign code")]
    [DataRow("public static int M() => new Func<int>(() => 1).GetHashCode();", "is not part of the assembly", DisplayName = "another method of a delegate")]
    [DataRow("public static int M(int a) => Counter.Total;", "T::M uses the static field Counter::Total; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.")]
    [DataRow("public static int M(int a) => int.MaxValue.CompareTo(a);", "T::M uses the address of a variable or a field for something else than reading a struct of the assembly or a Nullable<T> of an integer type, bool or an enum, asking a BigInteger for IsZero or IsOne, or making a decimal (IL offset 6)", DisplayName = "address of a local variable")]
    [DataRow("public static string M() => string.Empty;", "uses a static field of a generic type or of another assembly")]
    [DataRow("static int Id<X>(int a) => a; public static int M(int a) => Id<int>(a);", "uses a generic method")]
    [DataRow("public static int M(Generic<int> g) => g.V;", "uses a field of a generic type or of another assembly")]
    [DataRow("public static int M(Generic<int> g) => g.Get();", "is not part of the assembly")]
    [DataRow("public static int M(IThing g) => g.Do();", "IThing is not an ordinary class")]
    [DataRow("public static int M(Early e) => e.V;", "Early has a static constructor; it can run before the method and can throw.")]
    [DataRow("public static int M(Overlap o) { o.A = 1; return o.B; }", "The fields of Overlap have an explicit or extended layout")]
    [DataRow("public static int M(Loner o) { o.V = 1; return o.V; }", null, DisplayName = "class without fixed offsets")]
    [DataRow("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] static int S() => 1; public static int M() => S();", "T::S is generic, synchronized")]
    [DataRow("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static int S() => 1; public static int M() => S();", null)]
    [DataRow("[System.Runtime.InteropServices.DllImport(\"x\")] static extern int S(); public static int M() => S();", "T::S has no body.")]
    [DataRow("static int S(int a) { try { return checked(a + 1); } catch (OverflowException) when (a > 3) { return 0; } } public static int M(int a) => S(a);", null, DisplayName = "an exception filter")]
    [DataRow("[System.Runtime.CompilerServices.SkipLocalsInit] public static int M(int a) { int b = a + 1; if (b > 3) b = b * 2; return b + a + b; }", "SkipLocalsInit")]
    [DataRow("public static int M(string a) => a.Length;", "T::M uses System.String::get_Length, which is not part of the assembly (IL offset 1).")]
    [DataRow("public static bool M(Cell c) => c is Sub;", null, DisplayName = "test for a class")]
    [DataRow("public static int M(Cell c) => ((Last)c).A;", null, DisplayName = "cast to a class")]
    [DataRow("public static IThing M(object c) => (IThing)c;", "IThing is not an ordinary class")]
    [DataRow("public static string M(object o) => (string)o;", "T::M asks for a type that is no ordinary class of the assembly (IL offset 1)")]
    [DataRow("public static bool M(Cell c) => c is IThing;", "IThing is not an ordinary class")]
    [DataRow("public static bool M(object o) => o is string;", "T::M asks for a type that is no ordinary class of the assembly (IL offset 1)")]
    [DataRow("public static bool M(object o) => o is Generic<int>;", "T::M asks for a type that is no ordinary class of the assembly (IL offset 1)")]
    [DataRow("public static object M() => \"a\";", "The method T::M uses a string (IL offset 0).")]
    [DataRow("public static int M(int a) { if (a < 0) throw new ArgumentException(\"a\"); return a; }", null, DisplayName = "string on the way to an exception")]
    public void WhatTheModelDoesNotDescribeIsRefusedWithTheReason(string members, string? reason)
    {
        var extraction = Extract(members);
        if (reason is null)
        {
            Expect.Accepted(extraction.Unsupported);
            Assert.IsNotNull(extraction.Image);
        }
        else
        {
            Expect.Refused(reason, extraction.Unsupported);
            Assert.IsNull(extraction.Image, "There are no tables of a refused program.");
        }
    }

    [TestMethod]
    public void ClassAnObjectIsTestedForBelongsToTheProgram()
    {
        var program = Program("public static bool M(Cell c) => c is Last;");
        var last = program.Classes.Single(c => c.Name == "Last");
        Assert.HasCount(3, last.Bases, "Last, Sub and Cell.");
        Assert.AreEqual((last.Token, program.Classes.Single(c => c.Name == "Cell").Token), (last.Bases[0], last.Bases[2]));
        Assert.AreEqual(last.Token, (int)program.Methods.Single().Code.Instructions.Single(i => i.Op == ProgramOp.Isinst).Operand);
        Assert.DoesNotContain(c => c.Name == "Last", Program("public static bool M(Cell c) => c == null;").Classes, "Neighbouring case: nobody asks for it.");
    }

    [TestMethod]
    [DataRow("public struct S { public int V; public static int M(int a) => a > 0 ? a : 0; }", null, DisplayName = "struct")]
    [DataRow("public interface S { static int M(int a) => a > 0 ? a : 0; }", null, DisplayName = "interface")]
    [DataRow("public struct S { public static int V; static S() { V = 1; } public static int M(int a) => a; }", "S has a static constructor", DisplayName = "struct with a static constructor")]
    [DataRow("public interface S { static int V; static S() { V = 1; } static int M(int a) => a; }", "S has a static constructor", DisplayName = "interface with a static constructor")]
    [DataRow("public struct S { public int V; static S() { } public int M(int a) => a; }", "S is not an ordinary class", DisplayName = "instance method of a struct with a static constructor")]
    public void StaticMethodOnValuesMayStandInAStructOrAnInterface(string type, string? reason)
    {
        var image = Compile("public static int Unused() => 1;", type);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image, "M", "S"), []);
        if (reason is null)
        {
            Expect.Accepted(extraction.Unsupported);
            Assert.IsEmpty(extraction.Image!.Classes, "No object of it takes part.");
            Assert.IsFalse(extraction.Image.Methods.Single().IsVirtual);
        }
        else
        {
            Expect.Refused(reason, extraction.Unsupported);
        }
    }

    [TestMethod]
    [DataRow("public static int M(int n) { var s = 0; for (var i = 0; i < n; i++) s += i; return s; }", "T::M contains a loop; loops are not covered without Spec.Decreases and Spec.Invariant in them")]
    [DataRow("public static int M(int n) => n <= 0 ? 0 : M(n - 1);", "T::M calls T::M again before that ends; recursion is not covered")]
    [DataRow("static int A(int n) => M(n); public static int M(int n) => n <= 0 ? 0 : A(n - 1);", "T::A calls T::M again before that ends; recursion is not covered")]
    [DataRow("public static int M(int n) { var s = 0; if (n > 1) s = checked(s + 1); if (n > 2) s = checked(s + 1); if (n > 3) s = checked(s + 1); if (n > 4) s = checked(s + 1); if (n > 5) s = checked(s + 1); if (n > 6) s = checked(s + 1); if (n > 7) s = checked(s + 1); if (n > 8) s = checked(s + 1); if (n > 9) s = checked(s + 1); return s; }", null, DisplayName = "512 paths")]
    [DataRow("public static int M(int n) { var s = 0; if (n > 1) s = checked(s + 1); if (n > 2) s = checked(s + 1); if (n > 3) s = checked(s + 1); if (n > 4) s = checked(s + 1); if (n > 5) s = checked(s + 1); if (n > 6) s = checked(s + 1); if (n > 7) s = checked(s + 1); if (n > 8) s = checked(s + 1); if (n > 9) s = checked(s + 1); if (n > 10) s = checked(s + 1); return s; }", "the method has more than 512 paths")]
    public void WhatTheAutomationDoesNotCoverKeepsTheTables(string members, string? reason)
    {
        var extraction = Extract(members);
        Expect.Accepted(extraction.Unsupported);
        Assert.IsNotNull(extraction.Image, "The search for counterexamples needs them.");
        Assert.AreEqual(reason, extraction.Uncovered);
        Assert.AreEqual(reason is null, extraction.Fuel > 0);
    }

    /// <summary>
    /// Ten branches one after the other. If both sides of each only move or compute numbers and meet again, the proof goes on once behind it (ADR-59), and the method has one path. Otherwise each doubles them.
    /// </summary>
    // issue 172
    [TestMethod]
    [DataRow("if (n > {0}) s += {0};", true, DisplayName = "no else")]
    [DataRow("if (n > {0}) s += {0}; else s = n - 3;", true, DisplayName = "two sides")]
    [DataRow("s += n > {0} ? n * 2 : 7;", true, DisplayName = "a choice on the stack")]
    [DataRow("if ((uint)n > {0}u) {{ k = s; s = k + 1; }}", true, DisplayName = "an unsigned comparison and two local variables")]
    [DataRow("if (n > {0}) l += {0}L;", true, DisplayName = "a long")]
    [DataRow("if (n > {0}) n = s;", true, DisplayName = "a parameter")]
    [DataRow("if (n > {0}) s = checked(s + 1);", false, DisplayName = "checked arithmetic")]
    [DataRow("if (n > {0}) s = checked((byte)k);", false, DisplayName = "a checked conversion")]
    [DataRow("if (n > {0}) b.A = s;", false, DisplayName = "a field that is stored")]
    [DataRow("if (n > {0}) s = b.A;", false, DisplayName = "a field that is read")]
    [DataRow("if (n > {0}) s = 5 / k;", false, DisplayName = "a division")]
    [DataRow("if (n > {0}) s = Twice(s);", false, DisplayName = "a call")]
    [DataRow("if (n > {0}) b = c;", false, DisplayName = "a reference")]
    [DataRow("if (n > {0}) return s;", null, DisplayName = "a side that returns")]
    [DataRow("if (n > {0}) s = s + 1 + k + 2 + k + 3 + k + 4 + k + 5 + k;", false, DisplayName = "a side that is too long")]
    public void SidesThatOnlyComputeMeetAgain(string branch, bool? meet)
    {
        var steps = string.Concat(Enumerable.Range(1, 10).Select(k => string.Format(CultureInfo.InvariantCulture, branch, k) + "\n"));
        var image = Compile($"static int Twice(int a) => a * 2; public static long M(int n, int k, Box b, Box c) {{ var s = 0; var l = 0L; {steps} return s + l + n + b.A; }}", "public class Box { public int A; }");

        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        Expect.Accepted(extraction.Unsupported);
        // Behind a side that returns only the other one goes on: eleven paths, none of them joined.
        Assert.AreEqual(meet == false ? "the method has more than 512 paths" : null, extraction.Uncovered);
    }

    /// <summary>In a method that handles an exception the sides stay apart.</summary>
    // issue 172
    [TestMethod]
    [DataRow("try {{ {0} }} catch (System.OverflowException) {{ s = 1; }} return s;", DisplayName = "in a try")]
    public void SidesInATryStayApart(string body)
    {
        var steps = string.Concat(Enumerable.Range(1, 10).Select(k => $"if (n > {k}) s += {k}; "));

        Assert.AreEqual("the method has more than 512 paths", Extract($"public static int M(int n) {{ var s = 0; {string.Format(CultureInfo.InvariantCulture, body, steps)} }}").Uncovered);
    }

    /// <summary>
    /// The caller asks the method ten times, one after the other. If the paths of a call are joined (ADR-38), each question adds one path, otherwise it multiplies
    /// them. They are joined only for a method that answers yes or no and only reads.
    /// </summary>
    [TestMethod]
    [DataRow("static bool Is(int n, int k) => n > k && n < k + 5;", true, DisplayName = "a condition with two parts")]
    [DataRow("static bool Is(int n, int k) { switch (n - k) { case 0: case 2: case 3: return true; default: return false; } }", true, DisplayName = "a switch")]
    [DataRow("static bool Is(int n, int k) => (uint)n > (uint)k && n < 7;", true, DisplayName = "an unsigned comparison")]
    [DataRow("static bool Is(int n, int k) => n > 3 && Next(n) > k; static int Next(int n) => n + 1;", true, DisplayName = "one that calls another method")]
    [DataRow("static bool Is(int n, int k) => n > 3 && A(n, k); static bool A(int n, int k) => n > 4 && B(n, k); static bool B(int n, int k) => n > k;", true, DisplayName = "three calls inside each other")]
    [DataRow("static bool Is(int n, int k) => n > 3 && A(n, k); static bool A(int n, int k) => n > 4 && B(n, k); static bool B(int n, int k) => n > 5 && D(n, k); static bool D(int n, int k) => n > k;", false, DisplayName = "four calls inside each other")]
    [DataRow("static bool Is(int n, int k) => n > k && checked(n + 1) < 500;", false, DisplayName = "arithmetic that can overflow")]
    [DataRow("static bool Is(int n, int k) => n > k && checked((uint)n + (uint)k) < 500;", false, DisplayName = "unsigned arithmetic that can overflow")]
    [DataRow("static bool Is(int n, int k) => n > k && checked((byte)n) < 50;", false, DisplayName = "a checked conversion")]
    [DataRow("static bool Is(int n, int k) => n > 0 && k / n < 5;", false, DisplayName = "a division")]
    [DataRow("static bool Is(int n, int k) => n > k && new Cell { A = n }.A < 50;", false, DisplayName = "one that makes an object")]
    [DataRow("static bool Is(int n, int k) => (n > k ? n : k) < 50;", true, DisplayName = "a number chosen on the way")]
    public void OnlyTheCallOfAMethodThatReadsAndAnswersYesOrNoIsJoined(string method, bool joined)
    {
        var questions = string.Join(" || ", Enumerable.Range(1, 10).Select(k => $"Is(n, {k})"));

        Assert.AreEqual(joined ? null : "the method has more than 512 paths", Extract($"{method} public static bool M(int n) => {questions};").Uncovered);
    }

    /// <summary>What a condition does for an entry is shown in a goal of its own (ADR-73). Its paths add to those of the method and do not multiply them, as they did; of a method that asks often enough the paths are still too many.</summary>
    // issue 567
    [TestMethod]
    [DataRow("xs.Any(x => x < 0) || ys.All(y => y == 1)", null, OptimizationLevel.Debug)]
    [DataRow("xs.Any(x => x < 0) || ys.All(y => y == 1)", null, OptimizationLevel.Release)]
    [DataRow("xs.Any(x => x < 0) && xs.Any(x => x > 1) && ys.Any(x => x < 2) && ys.All(y => y == 1)", "the method has more than 512 paths", OptimizationLevel.Release)]
    public void PathsOfConditionsForEntriesAdd(string body, string? uncovered, OptimizationLevel optimization)
    {
        var image = TestAssemblies.Compile("Conditions", $"using System.Linq; public static class T {{ public static bool M(int[] xs, int[] ys) => {body}; }}", optimization: optimization);

        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        Assert.IsNull(extraction.Unsupported, extraction.Unsupported);
        Assert.AreEqual(uncovered, extraction.Uncovered);
    }

    /// <summary>The same for a method that asks an object. It may read the fields; if it stores one, or an override could answer, its paths stay apart.</summary>
    [TestMethod]
    [DataRow("public bool Is(int k) => A > k && A < 50;", null, DisplayName = "one that reads a field")]
    [DataRow("public bool Is(int k) { A = k; return k > 3 && k < 50; }", "the method has more than 512 paths", DisplayName = "one that stores a field")]
    [DataRow("public virtual bool Is(int k) => A > k && A < 50;", "the method has more than 512 paths", DisplayName = "a virtual one")]
    [DataRow("public bool Is(int k) => k > 3 && Asks(k); public virtual bool Asks(int k) => A > k;", "the method has more than 512 paths", DisplayName = "one that calls a virtual one")]
    public void PathsOfAMethodThatStoresOrCanBeOverriddenStayApart(string method, string? reason)
    {
        var questions = string.Join(" || ", Enumerable.Range(1, 10).Select(k => $"b.Is(n + {k})"));
        var image = Compile($"public static bool M(int n) {{ var b = new Box {{ A = n }}; return {questions}; }}", $"class Box {{ public int A; {method} }}");

        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        Expect.Accepted(extraction.Unsupported);
        Assert.AreEqual(reason, extraction.Uncovered);
    }

    /// <summary>A method that returns a number stays on its paths, and so does the caller whose sides do more than move and compute numbers.</summary>
    [TestMethod]
    [DataRow("static int Is(int n, int k) => n > k ? 2 : 0;", " == 2", " || ", "the method has more than 512 paths", DisplayName = "a number")]
    [DataRow("static bool Is(int n, int k) => n > k && n < 50;", "", " || ", null, DisplayName = "or")]
    [DataRow("static bool Is(int n, int k) => n > k && n < 50;", "", " && ", null, DisplayName = "and")]
    [DataRow("static bool Is(int n, int k) => n > k && n < 50;", " ? 2 : 0", " + ", null, DisplayName = "a sum of what each answer counts, whose sides meet again")]
    [DataRow("static bool Is(int n, int k) => n > k && n < 50;", " ? checked(n + 1) : 0", " + ", "the method has more than 512 paths", DisplayName = "a sum of what each answer computes with a check")]
    public void PathsOfTheCallerStayApart(string method, string use, string between, string? reason)
    {
        var questions = string.Join(between, Enumerable.Range(1, 10).Select(k => $"(Is(n, {k}){use})"));

        Assert.AreEqual(reason, Extract($"{method} public static {(between == " + " ? "int" : "bool")} M(int n) => {questions};").Uncovered);
    }

    [TestMethod]
    [DataRow(9, null, DisplayName = "512 paths")]
    [DataRow(10, "the method has more than 512 paths", DisplayName = "1024 paths")]
    public void PathsInsideAJoinedCallCountAsWell(int conditions, string? reason)
    {
        var steps = string.Concat(Enumerable.Range(1, conditions).Select(k => $"if (n > {k}) s = 3 - s / 2; "));

        Assert.AreEqual(reason, Extract($"static bool Is(int n) {{ var s = 0; {steps}return s == 3; }} public static bool M(int n) => Is(n);").Uncovered);
    }

    /// <summary>
    /// A null reference is one more thing to show at the call and not one more path that goes on, so these ten questions are joined. In a <c>try</c> each way out of
    /// a question can end in the handler; the handler here has 64 paths, and they count for each of the two ways through <c>Is</c>.
    /// </summary>
    [TestMethod]
    [DataRow("return {0};", 10, null, DisplayName = "no handler")]
    [DataRow("try {{ return {0}; }} catch (System.NullReferenceException) {{ return false; }}", 10, null, DisplayName = "a handler with one path")]
    [DataRow("try {{ return {0}; }} catch (System.NullReferenceException) {{ {1}return n == 3; }}", 3, null, DisplayName = "three questions, a handler with 64 paths")]
    [DataRow("try {{ return {0}; }} catch (System.NullReferenceException) {{ {1}return n == 3; }}", 4, "the method has more than 512 paths", DisplayName = "four questions, a handler with 64 paths")]
    public void QuestionThatCanMeetNullIsJoinedAndItsHandlerCounts(string body, int count, string? reason)
    {
        var questions = string.Join(" || ", Enumerable.Range(1, count).Select(k => $"Is(o, {k})"));
        var steps = string.Concat(Enumerable.Range(1, 6).Select(k => $"if (k > {k}) n = checked(n + 1); "));
        var image = Compile($"static bool Is(Item o, int k) => o.Size > k && o.Size < k + 5; public static bool M(Item o, int k) {{ var n = 0; {string.Format(CultureInfo.InvariantCulture, body, questions, steps)} }}",
            "public sealed class Item { public int Size; }");

        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        Expect.Accepted(extraction.Unsupported);
        Assert.AreEqual(reason, extraction.Uncovered);
    }

    /// <summary>The paths of a method that handles an exception itself stay apart: one of them goes on in its handler.</summary>
    [TestMethod]
    public void QuestionThatHandlesAnExceptionIsNotJoined()
    {
        var questions = string.Join(" || ", Enumerable.Range(1, 10).Select(k => $"Is(o, {k})"));
        var image = Compile($"static bool Is(Item o, int k) {{ try {{ return o.Size > k && o.Size < k + 5; }} catch (System.NullReferenceException) {{ return false; }} }} public static bool M(Item o) => {questions};",
            "public sealed class Item { public int Size; }");

        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        Expect.Accepted(extraction.Unsupported);
        Assert.AreEqual("the method has more than 512 paths", extraction.Uncovered);
    }

    [TestMethod]
    [DataRow("string.IsNullOrEmpty(s) || s == \"a\" || s == \"b\" || s == \"c\" || s == \"d\" || s == \"e\" || s == \"f\" || s == \"g\" || s == \"h\" || s == \"i\"", DisplayName = "==")]
    [DataRow("string.Equals(s, \"a\") || string.Equals(s, \"b\") || string.Equals(s, \"c\") || string.Equals(s, \"d\") || string.Equals(s, \"e\") || string.Equals(s, \"f\")", DisplayName = "Equals")]
    [DataRow("string.Equals(s, \"a\", StringComparison.Ordinal) || string.Equals(s, \"b\", StringComparison.Ordinal) || string.Equals(s, \"c\", StringComparison.Ordinal) || string.Equals(s, \"d\", StringComparison.Ordinal) || string.Equals(s, \"e\", StringComparison.Ordinal)", DisplayName = "Equals, ordinal")]
    [DataRow("s != \"a\" && s != \"b\" && s != \"c\" && s != \"d\" && s != \"e\" && Other(s)", DisplayName = "!= and another method that compares")]
    public void ChainOfComparedStringsIsCovered(string condition)
    {
        var extraction = Texts($"static bool Other(string s) => s != \"x\" && s != \"y\" && s != \"z\"; public static bool M(string s) => {condition};");

        Expect.Covered(extraction);
    }

    /// <summary>The runtime refuses access that is not allowed; <c>IlVerificationTests</c> holds such code. What C# allows has to pass.</summary>
    [TestMethod]
    [DataRow("class Outer { int v; static int P(int a) => a; public class In { public int Go(Outer o, int a) => P(a) + o.v; } }", "new Outer.In().Go(new Outer(), a)", DisplayName = "private member from a nested type")]
    [DataRow("class Low { protected int V; protected int P(int a) => a; } class High : Low { public int Go(int a) => P(a) + V; }", "new High().Go(a)", DisplayName = "protected member from a derived type")]
    [DataRow("class Low { protected static int P(int a) => a; } class High : Low { public class In { public int Go(int a) => P(a); } }", "new High.In().Go(a)", DisplayName = "protected member from a type nested in a derived one")]
    [DataRow("class Low { private protected class In { public int V; } } class High : Low { public int Go() => new In().V; }", "new High().Go()", DisplayName = "protected type from a derived type")]
    [DataRow("class Low { protected internal int V; internal int W; protected internal class In { public int V; } }", "new Low().V + new Low().W + new Low.In().V", DisplayName = "internal members")]
    public void AccessThatCSharpAllowsIsAccepted(string types, string expression)
    {
        var image = Compile($"public static int M(int a) => {expression};", types);

        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
    }

    [TestMethod]
    public void ObjectOfAnAbstractClassIsRefused()
    {
        var image = Compile("public static int M() => new Cell().A;");
        var changed = TestAssemblies.WithTypeFlag(image, "Cell", TypeAttributes.Abstract);

        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        Assert.AreEqual("T::M creates an object with Cell::.ctor, which is no constructor of a class that can have objects (IL offset 0); that is not valid code.",
            ProgramExtractor.Extract(changed, TestImage.Method(changed), []).Unsupported);
    }

    [TestMethod]
    public void ModuleInitializerAndBrokenFileAreRefused()
    {
        var image = Compile("[System.Runtime.CompilerServices.ModuleInitializer] internal static void I() { } public static int M() => 1;");
        Assert.AreEqual("The assembly has a module initializer; it runs before the method and can throw.", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        StringAssert.StartsWith(ProgramExtractor.Extract([1, 2, 3], 0x06000001, []).Unsupported, "The assembly cannot be read: ");
    }

    [TestMethod]
    public void ExplicitOverrideAndNewSlotAreNotTakenForAnOverrideByName()
    {
        // A method that hides the slot starts another one; the call through the base class still runs the override before it.
        const string types = "public class A { public virtual int K() => 1; } public class B : A { public override int K() => 2; } public class C : B { public new virtual int K() => 3; } public sealed class D : C { public override int K() => 4; }";
        var image = Compile("public static int M() { A a = new D(); return a.K(); }", types);
        var program = ProgramExtractor.Extract(image, TestImage.Method(image), []).Image!;
        Assert.AreEqual("B::K", program.Methods.Single(m => m.Token == program.Overrides.Single().Target).Name);

        // A covariant result is written as an explicit override (MethodImpl).
        const string covariant = "public class A { public virtual A K() => this; } public sealed class B : A { public override B K() => this; }";
        image = Compile("public static A M() { A a = new B(); return a.K(); }", covariant);
        Expect.Refused("A::K is overridden explicitly in B", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
    }

    /// <summary>The interfaces only make the compiler write a row of the table MethodImpl; the test then lets the row name another method.</summary>
    private const string Chain = """
        using System; public interface I { int Go(); } public class Top { public virtual int K() => 0; }
        public class First { public virtual int K() => 1; public virtual int Z() => 5; } public class Second : First { public new virtual int K() => 2; }
        public class Third : Second, I { public virtual int Go() => 7; int I.Go() => 3; }
        public class Own : I { public virtual int K() => 1; public virtual int Go() => 7; int I.Go() => 3; } public class Under : Own { public int Call() => base.K(); public Func<int> Made() => base.K; }
        public class Same : Top, I { public override int K() => 1; public virtual int Go() => 7; int I.Go() => 3; } public class Low : Same { public int Call() => base.K(); }
        public abstract class Open : I { public abstract int K(); public virtual int Go() => 7; int I.Go() => 3; } public class Filled : Open { public override int K() => 1; }
        """;

    /// <summary>A row in the table MethodImpl can replace a method below a new slot and in its own class. The last number is what the runtime returns then; it was 1 before.</summary>
    [TestMethod]
    [DataRow("((First)new Third()).K()", "Third", "First::K", "First::K is overridden explicitly in Third", DisplayName = "below a new slot")]
    [DataRow("new Own().K()", "Own", "Own::K", "Own::K is overridden explicitly in Own", DisplayName = "in the class of the slot")]
    [DataRow("new Under().K()", "Own", "Own::K", "Own::K is overridden explicitly in Own", DisplayName = "in the class of the slot, on an object of a derived one")]
    [DataRow("new Own().K()", "Own", "Own::K", "Own::K is overridden explicitly in Own", 3, true, DisplayName = "in a sealed class, for which nothing is looked up")]
    [DataRow("new Under().Call()", "Own", "Own::K", "Own::K is overridden explicitly in Own", DisplayName = "call instead of callvirt")]
    [DataRow("new Under().Made()()", "Own", "Own::K", "Own::K is overridden explicitly in Own", DisplayName = "ldftn")]
    [DataRow("new Low().Call()", "Same", "Top::K", "Same::K is overridden explicitly in Same", DisplayName = "the row names the method the called one overrides")]
    [DataRow("((Open)new Filled()).K()", "Open", "Open::K", "Open::K is overridden explicitly in Open", 1, DisplayName = "abstract; the derived class takes the place back")]
    public void ExplicitOverrideThatChangesTheTargetIsRefused(string call, string type, string replaced, string message, int runs = 3, bool isSealed = false)
    {
        var image = Compile($"public static int M() => {call};", Chain);
        image = isSealed ? TestAssemblies.WithTypeFlag(image, type, TypeAttributes.Sealed) : image;
        var before = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        var (at, method) = (replaced.Split("::")[0], replaced.Split("::")[1]);
        var changed = TestAssemblies.WithOverride(image, type, MetadataTokens.EntityHandle(TestImage.Method(image, method, at)));

        Expect.Accepted(before.Unsupported);
        Assert.AreEqual(1, Run(image));
        Assert.AreEqual($"{message}; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed), []).Unsupported);
        Assert.AreEqual(runs, Run(changed));
    }

    [TestMethod]
    public void ExplicitOverrideOfAnotherMethodLeavesTheTarget()
    {
        // The chain without the row, and with one for the other slot of the name or for another method.
        foreach (var replaced in new[] { null, "Second::K", "First::Z" })
        {
            var image = Compile("public static int M() { First a = new Third(); return a.K(); }", Chain);
            image = replaced is null ? image : TestAssemblies.WithOverride(image, "Third", MetadataTokens.EntityHandle(TestImage.Method(image, replaced.Split("::")[1], replaced.Split("::")[0])));
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

            Expect.Accepted(extraction.Unsupported);
            Assert.AreEqual("First::K", extraction.Image!.Methods.Single(m => m.Token == extraction.Image.Overrides.Single().Target).Name);
            Assert.AreEqual(1, Run(image), replaced);
        }
    }

    [TestMethod]
    public void OverrideWithAnotherResultTypeCountsOnlyWhereItCanChangeTheTarget()
    {
        // C# writes a row for K of Third and Fifth. The one in Third names Second::K, so First::K stays; and Third::K is the method itself.
        const string types = """
            public class First { public virtual First K() => null; } public class Second : First { public new virtual First K() => this; }
            public class Third : Second { public override Third K() => this; } public class Fourth : Third { public new virtual Third K() => null; } public sealed class Fifth : Fourth { public override Fifth K() => null; }
            """;
        var image = Compile("public static bool M() => ((First)new Third()).K() == null; public static bool N() => new Third().K() == null; public static bool O() => ((Third)new Fifth()).K() == null; public static bool P() => new Fifth().K() == null;", types);
        foreach (var (method, target, isNull) in new[] { ("M", "First::K", true), ("N", "Third::K", false), ("O", "Third::K", false), ("P", null, true) })
        {
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image, method), []);
            Expect.Accepted(extraction.Unsupported);
            Assert.AreEqual(target, extraction.Image!.Overrides.Count == 0 ? null : extraction.Image.Methods.Single(m => m.Token == extraction.Image.Overrides.Single().Target).Name);
            Assert.AreEqual(isNull, RunMethod(image, method));
        }

        // Another method in the place of First::K changes First::K alone.
        var changed = TestAssemblies.WithOverride(image, "Third", MetadataTokens.EntityHandle(TestImage.Method(image, "K", "First")));
        Assert.AreEqual("First::K is overridden explicitly in Third; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed), []).Unsupported);
        Assert.IsFalse((bool?)RunMethod(changed, "M"));

        // Third::K stands in the place of Second::K as well. What Fifth puts there, the runtime also runs for Third::K, although no row names it.
        changed = TestAssemblies.WithOverride(image, "Fifth", MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Second")));
        Assert.AreEqual("Third::K is overridden explicitly in Fifth; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed, "O"), []).Unsupported);
        Assert.IsTrue((bool?)RunMethod(changed, "O"));
    }

    [TestMethod]
    public void PlaceThatAnotherClassTookBeforeIsRefused()
    {
        // Own::K and Later::Z both go into the place of Root::K, one after the other. After the second row the runtime has run either of them for Later::Z.
        const string types = """
            public interface I { int Go(); } public interface J { int Went(); } public class Root { public virtual int K() => 1; }
            public class Early : Root, I { public virtual int Go() => 7; int I.Go() => 3; } public class Later : Early, J { public virtual int Z() => 5; public virtual int Went() => 7; int J.Went() => 4; }
            """;
        var image = Compile("public static int M() => new Later().Z(); public static int N() => new Later().Go();", types);
        var root = MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Root"));
        var changed = TestAssemblies.WithOverride(TestAssemblies.WithOverride(image, "Early", root), "Later", root, MetadataTokens.EntityHandle(TestImage.Method(image, "Z", "Later")));

        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        Assert.AreEqual("Later::Z is overridden explicitly in Early; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed), []).Unsupported);
        Expect.Accepted(ProgramExtractor.Extract(changed, TestImage.Method(changed, "N"), []).Unsupported);
    }

    [TestMethod]
    public void OverrideByNameInATiedPlaceIsRefused()
    {
        // Base::Z also goes into the place of Base::K. When Low overrides K and has a row for it, the runtime puts Low::K into the place of Z as well.
        // It writes that into a part of the table that Low shares with Middle, whose objects then run Low::K too once Low is loaded. Seen on .NET 11.0.1, where both methods
        // return 6; that is not asserted, because another version can do it otherwise.
        const string types = """
            public interface I { int Go(); } public interface J { int Went(); }
            public class Base : I { public virtual int K() => 2; public virtual int F() => 7; public virtual int G() => 7; public virtual int H() => 7;
                [System.Runtime.CompilerServices.PreserveBaseOverrides] public virtual int Z() => 3; public virtual int Go() => 7; int I.Go() => 7;
                public virtual int P() => 7; public virtual int Q() => 7; public virtual int R() => 7; public virtual int S() => 7; public virtual int T() => 7;
            }
            public class Middle : Base { public override int Z() => 5; }
            public class Low : Middle, J { public override int K() => 6; public virtual int Went() => 7; int J.Went() => 7; }
            """;
        var image = Compile("public static int M() => new Low().Z(); public static int N() { Base a = new Low(); a = new Middle(); return Z(a); } static int Z(Base a) => a.Z(); public static int O() => new Middle().F();", types);
        var changed = TestAssemblies.WithOverride(image, "Base", MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Base")), MetadataTokens.EntityHandle(TestImage.Method(image, "Z", "Base")));
        foreach (var method in new[] { "M", "N" })
        {
            Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image, method), []).Unsupported);
            Assert.AreEqual(5, RunMethod(image, method));
        }

        changed = TestAssemblies.WithOverride(changed, "Low", MetadataTokens.EntityHandle(TestImage.Method(image, "G", "Base")), MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Low")));
        foreach (var method in new[] { "M", "N" })
        {
            Assert.AreEqual("Base::Z is overridden explicitly in Low; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed, method), []).Unsupported);
        }

        Expect.Accepted(ProgramExtractor.Extract(changed, TestImage.Method(changed, "O"), []).Unsupported);
        Assert.AreEqual(7, RunMethod(changed, "O"));
    }

    /// <summary>
    /// A::X stands in the place of K as well, because G::X does by a row and A overrides G::X. What B puts there with a row, the runtime also puts into the place of X (seen on .NET 11.0.1).
    /// G is generic, or in another assembly, where its rows are not read. The interfaces only make the compiler write the rows.
    /// </summary>
    private const string Tied = "public interface I { int Go(); } public class Z { public virtual int K() => 8; public virtual string N() => null; } "
        + "public class G<P> : Z, I { public virtual int X() => 7; public virtual int Go() => 0; int I.Go() => 0; }";

    private const string TiedBelow = """
        public interface J { int Went(); } public class A : G<int> { public virtual int M() => 0; public override int X() => 1; public override string N() => null; public virtual int Free() => 1; public virtual int Went() => 0; }
        public sealed class B : A, J { [System.Runtime.CompilerServices.PreserveBaseOverrides] public override int K() => 2; int J.Went() => 0; }
        public class Own : A, J { [System.Runtime.CompilerServices.PreserveBaseOverrides] public override int K() => 2; public override int X() => 1; int J.Went() => 0; } public sealed class C : Own { }
        public static class T { public static int M(B b) => b.X(); public static int Free(B b) => b.Free(); public static bool Text(B b) => b.N() == null; public static bool Taken(C c) => c.X() == 1; }
        """;

    private static byte[] WithTie(byte[] image) => TestAssemblies.WithOverride(image, "G`1", MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Z")), MetadataTokens.EntityHandle(TestImage.Method(image, "X", "G`1")));

    /// <summary>C# calls the method that started the place, which is another one here than what the class of the assembly has there. The image then names the latter. No two
    /// methods may look the same, because the compiler writes such a body only once.</summary>
    private static byte[] Direct(byte[] image, string method, string called)
        => TestAssemblies.WithInstruction(image, TestImage.Method(image, method), ILOpCode.Callvirt, ILOpCode.Callvirt, TestImage.Method(image, called.Split("::")[1], called.Split("::")[0]));

    private static byte[] CallsOfTied(byte[] image) => Direct(Direct(Direct(image, "M", "A::X"), "Text", "A::N"), "Taken", "Own::X");

    /// <summary>The method K gets a row for a method of its own line that nothing else needs.</summary>
    private static byte[] WithRow(byte[] image, string type) => TestAssemblies.WithOverride(image, type, MetadataTokens.EntityHandle(TestImage.Method(image, "M", "A")), MetadataTokens.EntityHandle(TestImage.Method(image, "K", type)));

    [TestMethod]
    public void PlaceThatAGenericBaseClassTiesIsRefused()
    {
        var image = CallsOfTied(TestAssemblies.Compile("Extract", Tied + TiedBelow));
        Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number));
        Assert.AreEqual(1, RunMethod(image, "M"));

        image = WithRow(WithTie(image), "B");
        Assert.AreEqual("A::X is overridden explicitly in B; that is outside the profile.", TestAssemblies.Refusal(image, [], texts: IrText.Number));
        Assert.AreEqual(2, RunMethod(image, "M"));
        // A place of its own, and one with another result.
        foreach (var (method, result) in new (string, object)[] { ("Free", 1), ("Text", true) })
        {
            Expect.Accepted(TestAssemblies.Refusal(image, [], method, texts: IrText.Number), method);
            Assert.AreEqual(result, RunMethod(image, method));
        }
    }

    [TestMethod]
    public void PlaceThatABaseClassOfAnotherAssemblyCanTieIsRefused()
    {
        var library = TestAssemblies.Compile("Lib", Tied);
        var before = CallsOfTied(TestAssemblies.Compile("Extract", TiedBelow, references: library));
        // An override by name carries nothing over.
        Expect.Accepted(TestAssemblies.Refusal(before, [library], texts: IrText.Number));
        Assert.AreEqual(1, RunMethod(before, "M", WithTie(library)));

        // With a row for an interface neither, also if that has the same method.
        var ofInterface = TestAssemblies.WithOverride(before, "B", MetadataTokens.EntityHandle(TestImage.Method(before, "Went", "J")), MetadataTokens.EntityHandle(TestImage.Method(before, "K", "B")));
        Expect.Accepted(TestAssemblies.Refusal(ofInterface, [library], texts: IrText.Number));
        Assert.AreEqual(1, RunMethod(ofInterface, "M", WithTie(library)));

        var image = WithRow(before, "B");
        Assert.AreEqual("A::X can be replaced by an explicit override in B: a base class of another assembly can tie the two methods, and its own overrides are not known here; that is outside the profile.",
            TestAssemblies.Refusal(image, [library], texts: IrText.Number));
        Assert.AreEqual(2, RunMethod(image, "M", WithTie(library)));
        foreach (var (method, result) in new (string, object)[] { ("Free", 1), ("Text", true) })
        {
            Expect.Accepted(TestAssemblies.Refusal(image, [library], method, texts: IrText.Number), method);
            Assert.AreEqual(result, RunMethod(image, method, WithTie(library)));
        }

        // The class with the row overrides X itself.
        var own = WithRow(before, "Own");
        Expect.Accepted(TestAssemblies.Refusal(own, [library], "Taken", texts: IrText.Number));
        Assert.IsTrue((bool?)RunMethod(own, "Taken", WithTie(library)));
    }

    [TestMethod]
    public void TiedPlaceCountsBelowAGenericClass()
    {
        // As in OverrideByNameInATiedPlaceIsRefused, but Last is only derived from Middle through a generic class. Its row changes the table of Middle once Last is loaded.
        const string types = """
            public interface I { int Go(); } public interface J { int Went(); }
            public class Base : I { public virtual int K() => 2; public virtual int F() => 7; public virtual int G() => 7; public virtual int H() => 7;
                [System.Runtime.CompilerServices.PreserveBaseOverrides] public virtual int Z() => 3; public virtual int Go() => 7; int I.Go() => 7;
                public virtual int P() => 7; public virtual int Q() => 7; public virtual int R() => 7; public virtual int S() => 7; public virtual int T() => 7;
            }
            public class Middle : Base { public override int Z() => 5; } public class Low<P> : Middle { }
            public class Last : Low<int>, J { public override int K() => 6; public virtual int Went() => 7; int J.Went() => 7; }
            """;
        var image = Compile("public static int M() => new Middle().Z(); public static int O() => new Middle().F();", types);
        Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number));

        image = TestAssemblies.WithOverride(image, "Base", MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Base")), MetadataTokens.EntityHandle(TestImage.Method(image, "Z", "Base")));
        image = TestAssemblies.WithOverride(image, "Last", MetadataTokens.EntityHandle(TestImage.Method(image, "G", "Base")), MetadataTokens.EntityHandle(TestImage.Method(image, "K", "Last")));
        Assert.AreEqual("Base::Z is overridden explicitly in Last; that is outside the profile.", TestAssemblies.Refusal(image, [], texts: IrText.Number));
        Expect.Accepted(TestAssemblies.Refusal(image, [], "O", texts: IrText.Number));
    }

    /// <summary>What C# compiles without a change of the image, also where a row names a method of the same name.</summary>
    [TestMethod]
    [DataRow("a.Finalize(3)", null, "public class Ends { public virtual int Finalize(int x) => 1; ~Ends() { } } public sealed class Low : Ends { }", DisplayName = "a destructor next to another Finalize")]
    [DataRow("a.Name(3)", null, "public class Few : Its.Text { public override string Name() => null; public virtual int Name(int x) => 1; } public sealed class Low : Few { }", DisplayName = "another result type next to an overload")]
    [DataRow("a.Size()", "Few::Size", "public class Few : Its.Text { public override string Name() => null; public override int Size() => 1; } public sealed class Low : Few { }", DisplayName = "another result type next to an override by name")]
    [DataRow("a.Size()", "Few::Size", "public class Few : Its.Text { public override int Size() => 1; } public sealed class Low : Few { public override string Name() => null; }", DisplayName = "another result type below it")]
    [DataRow("a.Other() == null ? 1 : 0", "Few::Other", "public class Few : Its.Text { public override string Name() => null; public override object Other() => null; } public sealed class Low : Few { }", DisplayName = "both with an object as the result")]
    [DataRow("a.Name() == null ? 1 : 0", null, "public class Few : Its.Text { public override object Name() => \"\"; } public sealed class Low : Few { public override string Name() => null; }", DisplayName = "the method with another result type itself")]
    [DataRow("a.Value() == null ? 1 : 0", null, "public class Few : Its.Box<int> { public override string Value() => null; } public sealed class Low : Few { }", DisplayName = "a generic class of another assembly")]
    [DataRow("a.Value() == null && a.Take(3) == null ? 1 : 0", null, "public class Own<P> { public virtual object Value() => \"\"; public virtual object Take(P a) => a; } public class Few : Own<int> { public override string Value() => null; public override string Take(int a) => null; } public sealed class Low : Few { }", DisplayName = "a generic class of the assembly")]
    [DataRow("a.Size()", "Few::Size", "public interface I { int Go(); } public class Few : Its.Text { public override int Size() => 1; } public sealed class Low : Few, I { int I.Go() => 5; public override object Name() => null; }", DisplayName = "an interface")]
    public void OrdinaryOverridesStayAccepted(string call, string? named, string types)
    {
        var library = TestAssemblies.Compile("Lib", "namespace Its { public class Text { public virtual object Name() => \"\"; public virtual object Other() => \"\"; public virtual int Size() => 9; } public class Box<P> { public virtual object Value() => \"\"; } }");
        var image = TestAssemblies.Compile("Extract", $"public static class T {{ public static int M(Low a) => {call}; }} {types}", references: library);
        image = named is null ? image : Direct(image, "M", named);

        Expect.Accepted(TestAssemblies.Refusal(image, [library], texts: IrText.Number));
        Assert.AreEqual(1, RunMethod(image, "M", library));
    }

    [TestMethod]
    public void ExplicitOverrideThroughAGenericBaseClassCountsForTheMethodItNames()
    {
        // Few has another result type; its rows go to the methods of Own, whose parameter is written P there, and which First overrides.
        const string types = """
            public class Own<P> { public virtual object Value() => ""; public virtual object Take(P a) => ""; public virtual object Take(P a, int b) => ""; }
            public class First : Own<int> { public override object Value() => ""; public override object Take(int a) => ""; public virtual bool Free(int a) => false; }
            public sealed class Few : First { public override string Value() => null; public override string Take(int a) => null; }
            """;
        var image = Compile("public static bool V(Few a) => ((First)a).Value() == null; public static bool P(Few a) => ((First)a).Take(3) == null; public static bool F(Few a) => a.Free(3);", types);
        image = Direct(Direct(image, "V", "First::Value"), "P", "First::Take");
        foreach (var (method, refused) in new[] { ("V", "First::Value is overridden explicitly in Few; that is outside the profile."), ("P", "First::Take is overridden explicitly in Few; that is outside the profile."), ("F", null) })
        {
            Assert.AreEqual(refused, TestAssemblies.Refusal(image, [], method, texts: IrText.Number));
            Assert.AreEqual(refused is not null, RunMethod(image, method));
        }
    }

    /// <summary>
    /// A type in a signature that has the name of one of the assembly can be that one, if the library forwards it there today. The image is the same for both libraries, and only the
    /// second one gives another result.
    /// </summary>
    [TestMethod]
    public void OverrideWithATypeThatCanBeForwardedIsRefused()
    {
        static byte[] Image(string named, byte[] library) => TestAssemblies.Compile("Extract", $$"""
            extern alias Lib; namespace Its { public class O { } }
            public class Top { public virtual int K(Lib::Its.O a) => 0; public virtual int K(Lib::Its.P a) => 0; } public class A : Top { public virtual int K(Its.O a) => 1; } public class B : A { public override int K(Lib::Its.{{named}} a) => 2; }
            public static class T { public static int M() { A a = new B(); return a.K((Its.O)null); } }
            """, references: library);
        var library = TestAssemblies.Compile("Lib", "namespace Its { public class O { } public class P { } }");
        var forwarding = TestAssemblies.Compile("Lib", "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(Its.O))]", references: TestAssemblies.Compile("Extract", "namespace Its { public class O { } }"));
        var image = Image("O", library);

        Assert.AreEqual("A method overrides A::K, or has only the same name: its signature names a type of the same name from another assembly; that is outside the profile.", TestAssemblies.Refusal(image, [library], texts: IrText.Number));
        Assert.AreEqual(1, RunMethod(image, "M", library));
        Assert.AreEqual(2, RunMethod(image, "M", forwarding));
        Expect.Accepted(TestAssemblies.Refusal(Image("P", library), [library], texts: IrText.Number), "Neighbouring case: a type with another name.");
    }

    /// <summary>The same with a base class. The objects of Middle share a part of their table with those of Last, if that is derived from it.</summary>
    [TestMethod]
    [DataRow("new Its.Middle().Name(3)", "public class Last : Lib::Its.{0} {{ public override string Name(int x) => null; }}", "Last derives from a class of the assembly through a reference to another assembly. "
        + "Whether it overrides Its.Middle::Name explicitly is not known here; that is outside the profile.", DisplayName = "derived from it")]
    [DataRow("new Its.Middle().Name(3)", "public class Last : Lib::Its.{0} {{ }} public class Lower : Last {{ public override string Name(int x) => null; }}", "Last derives from a class of the assembly through a reference to another assembly. "
        + "Whether it overrides Its.Middle::Name explicitly is not known here; that is outside the profile.", DisplayName = "derived from one derived from it")]
    [DataRow("new Last().Name(3)", "public class Last : Its.{0} {{ public override string Name(int x) => \"\"; public virtual object Name(int x, int y) => null; }}", null, DisplayName = "derived from it directly")]
    public void ClassThatCanBeDerivedFromOneOfTheAssemblyIsRefused(string call, string types, string? refused)
    {
        var library = TestAssemblies.Compile("Lib", "namespace Its { public class Middle { public virtual object Name(int x) => null; } public class Other { public virtual object Name(int x) => null; } }");
        string? Of(string name) => TestAssemblies.Refusal(TestAssemblies.Compile("Extract", $$"""
            extern alias Lib; {{string.Format(System.Globalization.CultureInfo.InvariantCulture, types, name)}}
            namespace Its { public class Base { public virtual object Name(int x) => null; } public class Middle : Base { public override string Name(int x) => ""; } public class Other : Base { public override string Name(int x) => ""; } }
            public static class T { public static bool M() => {{call}} == null; }
            """, references: library), [library], texts: IrText.Number);

        Assert.AreEqual(refused, Of("Middle"));
        Expect.Accepted(Of("Other"));
    }

    [TestMethod]
    public void ExplicitOverrideThroughTheNameOfAClassOfTheAssemblyIsRefused()
    {
        // The row in Low names Name of a class Its.Text. One stands in the line, and the library has the other one, which the row means unless it forwards the type.
        var library = TestAssemblies.Compile("Lib", "namespace Its { public class Text { public virtual object Name() => \"\"; } public class Other { public virtual object Name() => \"\"; } }");
        string? Of(string named) => TestAssemblies.Refusal(TestAssemblies.Compile("Extract", $"extern alias Lib; namespace Its {{ public class Text : Lib::Its.{named} {{ public virtual int Size() => 1; }} }} public sealed class Low : Its.Text {{ public override string Name() => null; }} public static class T {{ public static int M(Low a) => a.Size(); }}",
            references: library), [library], texts: IrText.Number);

        Assert.AreEqual("Low overrides Name explicitly through a reference to a class that has the name of one of the assembly; that is outside the profile.", Of("Text"));
        Expect.Accepted(Of("Other"));
    }

    [TestMethod]
    public void ExplicitOverrideOfAMethodFromElsewhereCountsAsOneOfTheBaseClass()
    {
        // The row in Low names a method of a class that is not above it. That is no valid code, but a reference to another assembly could lead there.
        var library = TestAssemblies.Compile("Lib", "public class Up { public virtual int Size() => 9; }");
        var image = Direct(TestAssemblies.Compile("Extract", "public interface I { int Go(); } public class Few : Up { public override int Size() => 1; } public sealed class Low : Few, I { int I.Go() => 2; } "
            + "public class Far { public virtual int Go() => 3; } public static class T { public static int M(Low a) => a.Size(); }", references: library), "M", "Few::Size");

        Expect.Accepted(TestAssemblies.Refusal(image, [library], texts: IrText.Number));
        StringAssert.StartsWith(TestAssemblies.Refusal(TestAssemblies.WithOverride(image, "Low", MetadataTokens.EntityHandle(TestImage.Method(image, "Go", "Far"))), [library], texts: IrText.Number), "Few::Size can be replaced by an explicit override in Low: ");
    }

    /// <summary>A reference to a class of another assembly stands for its name and signature, unless it goes to an interface of the class.</summary>
    [TestMethod]
    public void ReferenceInAnExplicitOverrideCountsByItsName()
    {
        const string types = """
            using System; public interface I { string Go(); } public interface J { string Went(); } public class Text : I { public override string ToString() => null; public virtual string Go() => null; string I.Go() => ""; }
            public class Words : Text { public bool Call() => base.ToString() == null; }
            public class Many<T> : I { public virtual string Name() => "a"; public virtual string Go() => null; string I.Go() => ""; } public class Few : Many<int>, I { public override string Name() => null; public override string Go() => null; string I.Go() => ""; }
            public class Fewer : Few { public bool Call() => base.Name() == null; }
            public class New : Text, J { public new virtual string ToString() => null; public virtual string Went() => null; string J.Went() => ""; }
            public class Sorted : IComparable { public virtual int CompareTo(object a) => 1; int IComparable.CompareTo(object a) => 2; ~Sorted() { } }
            """;
        var image = Compile("public static bool M() => new Words().Call(); public static string S(object a) => a.ToString(); public static int N() => new Sorted().CompareTo(null); public static bool G(Fewer a) => a.Call(); public static string H() => new New().ToString();", types);
        var changed = TestAssemblies.WithOverride(image, "Text", Reference(image, "ToString"));

        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        Assert.IsTrue((bool?)RunMethod(image, "M"));
        Assert.AreEqual("Text::ToString is overridden explicitly in Text; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed), []).Unsupported);
        Assert.IsFalse((bool?)RunMethod(changed, "M"));
        // New::ToString goes into the place of Object::ToString, which a class above has given to another method. The reference does not say that it is not New::ToString itself.
        changed = TestAssemblies.WithOverride(changed, "New", Reference(image, "ToString"), MetadataTokens.EntityHandle(TestImage.Method(image, "ToString", "New")));
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image, "H"), []).Unsupported);
        Assert.AreEqual("New::ToString is overridden explicitly in Text; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed, "H"), []).Unsupported);
        // The base class is generic; its method is not in the table of places.
        changed = TestAssemblies.WithOverride(image, "Few", MetadataTokens.EntityHandle(TestImage.Method(image, "Name", "Many`1")));
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image, "G"), []).Unsupported);
        Assert.AreEqual("Few::Name is overridden explicitly in Few; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed, "G"), []).Unsupported);
        var listed = ProgramExtractor.Extract(image, TestImage.Method(image, "N"), []);
        Expect.Accepted(listed.Unsupported);
        Assert.AreEqual("Sorted::CompareTo", listed.Image!.Methods.Single(m => m.Token == listed.Image.Overrides.Single().Target).Name);
        Assert.AreEqual(1, RunMethod(image, "N"));
    }

    [TestMethod]
    [DataRow("Dispose", DisplayName = "through the method of the first class")]
    [DataRow(null, DisplayName = "through the interface, which the class does not list")]
    public void ExplicitOverrideOfDisposeBelowANewSlotIsRefused(string? method)
    {
        const string types = """
            using System; public interface I { void Go(); } public class A : IDisposable { public int V; public virtual void Dispose() => V = 1; } public class B : A { public new virtual void Dispose() => V = 2; }
            public class C : B, I { public virtual void Go() { } void I.Go() => V = 3; }
            """;
        var image = Compile("public static int M() { var c = new C(); using (c) { } return c.V; } public static int N() { var c = new C(); ((IDisposable)c).Dispose(); return c.V; }", types);
        var changed = TestAssemblies.WithOverride(image, "C", method is null ? Reference(image, "Dispose") : MetadataTokens.EntityHandle(TestImage.Method(image, method, "A")));

        var before = ProgramExtractor.Extract(image, TestImage.Method(image, "N"), []);
        Expect.Accepted(before.Unsupported);
        Assert.AreEqual("A::Dispose", before.Image!.Methods.Single(m => m.Token == before.Image.Overrides.Single(o => o.Method >> 24 == 0x0A).Target).Name);
        Assert.AreEqual(1, RunMethod(image, "N"));
        Assert.AreEqual("A::Dispose is overridden explicitly in C; that is outside the profile.", ProgramExtractor.Extract(changed, TestImage.Method(changed, "N"), []).Unsupported);
        Assert.AreEqual(3, RunMethod(changed, "N"));
    }

    private static EntityHandle Reference(byte[] image, string method)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        return md.MemberReferences.Single(m => md.StringComparer.Equals(md.GetMemberReference(m).Name, method));
    }

    private static int Run(byte[] image) => (int)RunMethod(image, "M")!;

    private static object? RunMethod(byte[] image, string method, byte[]? library = null)
    {
        var type = TestImage.Load(image, library is null ? null : (c, _) => c.LoadFromStream(new MemoryStream(library))).GetType("T")!;
        return type.GetMethod(method) is { } called
            ? called.Invoke(null, [.. called.GetParameters().Select(p => Activator.CreateInstance(p.ParameterType))]) : throw new InvalidOperationException(method);
    }

    [TestMethod]
    public void TextNamesTheTablesAndRefusesAnExtractionWithoutThem()
    {
        var extraction = Extract("public static int M(Cell c) { if (c == null) return 0; Func<int> f = () => 3; return c.A + f(); }");
        var text = ProgramText.Section(extraction, "sig");
        foreach (var part in new[] { "\"sig\"", $"entry := {new TokenLabels(extraction.Image!).Text(extraction.MethodToken)}", "-- T::M", "-- Cell::A", ".delegateNew", ".delegateInvoke [] (some (.int32))", ".cache", ".instance" })
        {
            StringAssert.Contains(text, part);
        }

        Assert.DoesNotContain(extraction.AssemblySha256, text, "The proof does not depend on the rest of the DLL.");
        Assert.ThrowsExactly<ArgumentException>(() => ProgramText.Section(Extract("public static int M(int a) => Counter.Total;"), "sig"));
    }

    /* The decoder */

    [TestMethod]
    public void OpcodeTableAgreesWithTheRuntime()
    {
        var runtime = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => (int)(ushort)o.Value);
        foreach (var (code, name, _, _, operand) in ProgramDecoder.Opcodes)
        {
            Assert.AreEqual(runtime[code].Name, name);
            var expected = runtime[code].OperandType switch
            {
                OperandType.InlineNone => CilOperand.None,
                OperandType.ShortInlineR => CilOperand.Int32,
                OperandType.InlineR => CilOperand.Int64,
                OperandType.ShortInlineVar => CilOperand.UInt8,
                OperandType.ShortInlineBrTarget => CilOperand.ShortBranch,
                OperandType.InlineBrTarget => CilOperand.LongBranch,
                OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineString or OperandType.InlineSwitch or OperandType.InlineType => CilOperand.Int32,
                var other => throw new InvalidOperationException($"{name}: {other}"),
            };
            Assert.AreEqual(expected, operand, name);
        }

        Assert.IsEmpty(ProgramDecoder.Opcodes.Select(o => o.Code).Intersect(CilDecoder.Opcodes.Select(o => o.Code)), "An opcode is decoded by one of the two tables.");
    }

    [TestMethod]
    [DataRow("int[]", ProgramShape.Int32)]
    [DataRow("long[]", ProgramShape.Int64)]
    [DataRow("Tone[]", ProgramShape.Int32)]
    [DataRow("Wide[]", ProgramShape.Int64)]
    [DataRow("Loner[]", ProgramShape.Reference)]
    [DataRow("Cell[]", null, DisplayName = "class that can have derived ones")]
    [DataRow("bool[]", ProgramShape.Bool)]
    [DataRow("byte[]", ProgramShape.Byte)]
    [DataRow("char[]", ProgramShape.UInt16)]
    [DataRow("uint[]", ProgramShape.Int32, DisplayName = "an int[] can stand there")]
    [DataRow("ulong[]", ProgramShape.Int64, DisplayName = "a long[] can stand there")]
    [DataRow("sbyte[]", null, DisplayName = "a byte[] can stand there")]
    [DataRow("short[]", null, DisplayName = "a ushort[] can stand there")]
    [DataRow("string[]", null, DisplayName = "strings that nobody describes")]
    [DataRow("int[][]", null)]
    [DataRow("int[,]", null)]
    public void ArrayIsDescribedIfAllItsEntriesHaveOneKnownType(string type, ProgramShape? element)
    {
        var program = Program($"public static int M({type} a) => a == null ? 0 : 1;");
        var kind = program.Methods[0].Parameters[0];
        if (element is not { } shape)
        {
            Assert.AreEqual(ProgramKind.Object, kind);
            return;
        }

        Assert.AreEqual((ProgramShape.Array, shape), (kind.Shape, kind.Element.Shape));
        CollectionAssert.AreEqual(shape == ProgramShape.Reference ? new[] { "Loner" } : [], program.Classes.Where(c => c.Name != "T").Select(c => c.Name).ToArray(), "The class of the entries belongs to the program.");
        StringAssert.Contains(ProgramText.Kind(kind, ProgramText.Token), ".array (");
    }

    [TestMethod]
    [DataRow("System.Collections.Generic.List<int>", ProgramShape.Int32)]
    [DataRow("System.Collections.Generic.List<long>", ProgramShape.Int64)]
    [DataRow("System.Collections.Generic.List<Tone>", ProgramShape.Int32)]
    [DataRow("System.Collections.Generic.List<Wide>", ProgramShape.Int64)]
    [DataRow("System.Collections.Generic.List<Loner>", ProgramShape.Reference)]
    [DataRow("System.Collections.Generic.List<Cell>", ProgramShape.Reference, DisplayName = "class that can have derived ones (issue 571)")]
    [DataRow("System.Collections.Generic.IEnumerable<int>", ProgramShape.Int32)]
    [DataRow("System.Collections.Generic.IEnumerable<System.Collections.Generic.List<int>>", null)]
    [DataRow("System.Collections.Generic.List<string>", null)]
    [DataRow("System.Collections.Generic.List<int[]>", null)]
    [DataRow("System.Collections.Generic.List<System.Collections.Generic.List<int>>", null)]
    [DataRow("System.Collections.Generic.IList<int>", null)]
    [DataRow("System.Collections.Generic.Stack<int>", null)]
    [DataRow("List<int>", null, DisplayName = "class of the assembly with the same name")]
    public void ListIsDescribedIfItIsTheOneOfDotNetAndItsEntriesHaveOneKnownType(string type, ProgramShape? element)
    {
        var program = Program($"public class List<T> {{ public int Count => 7; }} public static int M({type} a) => a == null ? 0 : 1;");
        var kind = program.Methods[0].Parameters[0];
        if (element is not { } shape)
        {
            Assert.AreEqual(ProgramKind.Object, kind);
            return;
        }

        Assert.AreEqual((ProgramShape.List, shape), (kind.Shape, kind.Element.Shape));
        StringAssert.Contains(ProgramText.Kind(kind, ProgramText.Token), ".list (");
        Assert.AreNotEqual(ProgramKind.ArrayOf(kind.Element), kind, "A list is no array.");
    }

    [TestMethod]
    public void OnlyTheFiniteArrayOverloadAndIntInstantiationEnterTheTraversalProfile()
    {
        const string signature = "public static bool M(int[] a, int[] b) => System.Linq.Enumerable.SequenceEqual";
        var known = Extract(signature + "(System.Linq.Enumerable.Reverse(a), System.Linq.Enumerable.Reverse(b));");
        Assert.IsNotNull(known.Image, known.Unsupported);
        Assert.Contains(e => e.Kind == ExternalKind.ReverseInts, known.Image.Externals);
        Assert.Contains(e => e.Kind == ExternalKind.IteratorEqual, known.Image.Externals);
        var text = ProgramText.Section(known, "M");
        StringAssert.Contains(text, ".reverseInts");
        StringAssert.Contains(text, ".iteratorEqual");
        Expect.Refused("finite Reverse", Extract(signature + "(a, b);").Unsupported);
        Expect.Refused("uses a generic method outside the profile", Extract(signature + "(System.Linq.Enumerable.Reverse((System.Collections.Generic.IEnumerable<int>)a), b);").Unsupported);
        Expect.Refused("uses a generic method outside the profile", Extract("public static bool M(Tone[] a) => System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.Reverse(a), a);").Unsupported);
    }

    private const string OneOrTwo = "a result of Enumerable.Reverse; two of them can be one object on .NET, and the model does not know when, so pass both directly to Enumerable.SequenceEqual (IL offset ";

    /// <summary>
    /// What <c>Enumerable.Reverse</c> returns goes only into the comparison of two such results (ADR-13). For empty arrays .NET returns one object for every call, and the model a new one,
    /// so nothing may ask which object it is.
    /// </summary>
    [TestMethod]
    [DataRow("bool M(int[] a, int[] b) => (object)Enumerable.Reverse(a) == (object)Enumerable.Reverse(b);", 12, DisplayName = "compared with another one")]
    [DataRow("bool M(int[] a, int[] b) => (object)Enumerable.Reverse(a) == (object)a;", 7, DisplayName = "compared with the array")]
    [DataRow("bool M(int[] a, int[] b) => Enumerable.Reverse(a) == null;", 7, DisplayName = "compared with null")]
    [DataRow("int M(int[] a, int[] b) => Enumerable.Reverse(a) == null ? 1 : 2;", 6, DisplayName = "a branch")]
    [DataRow("IEnumerable<int> M(int[] a, int[] b) => Enumerable.Reverse(a);", 6, DisplayName = "returned")]
    [DataRow("bool M(int[] a, int[] b) { var z = Enumerable.Reverse(a); return Enumerable.SequenceEqual(z, Enumerable.Reverse(b)); }", 7, true, DisplayName = "in a local variable")]
    [DataRow("bool M(int[] a, int[] b) => Same(Enumerable.Reverse(a), Enumerable.Reverse(b)); static bool Same(object x, object y) => x == y;", 12, DisplayName = "handed to a method")]
    [DataRow("bool M(int[] a, int[] b) => Enumerable.SequenceEqual(Enumerable.Reverse(a), Enumerable.Reverse(b), EqualityComparer<int>.Create(Same)); static bool Same(int x, int y) => x == y;", 45, DisplayName = "compared with a comparer")]
    [DataRow("bool M(int[] a, int[] b) => Enumerable.SequenceEqual(Enumerable.Reverse(a), b, EqualityComparer<int>.Create(Same)); static bool Same(int x, int y) => x == y;", 40, DisplayName = "compared with an array and a comparer")]
    [DataRow("bool M(int[] a, int[] b) => Three(Enumerable.Reverse(a), 1, 2); static bool Three(object x, int y, int z) => y == z;", 8, DisplayName = "the first of three arguments")]
    [DataRow("int M(int[] a, int[] b) => new Three(Enumerable.Reverse(a), 1, 2).Y; sealed class Three(object x, int y, int z) { public readonly int Y = x == null ? y : z; }", 8, DisplayName = "handed to a constructor")]
    [DataRow("bool M(int[] a, int[] b) { Func<object, int, int, bool> f = (x, y, z) => y == z; return f(Enumerable.Reverse(a), 1, 2); }", 39, DisplayName = "handed to a delegate")]
    [DataRow("int M(object[] a, int[] b) { a[0] = Enumerable.Reverse(b); return 1; }", 8, DisplayName = "stored to an array")]
    [DataRow("int M(int[] a, int[] b) => new Cell { X = Enumerable.Reverse(a) }.Y; sealed class Cell { public object X; public int Y; }", 12, DisplayName = "stored to a field")]
    [DataRow("bool M(int[] a, int[] b) => Enumerable.SequenceEqual(a, Enumerable.Reverse(b));", 7, DisplayName = "compared with an array on the left")]
    [DataRow("bool M(int[] a, int[] b) => Enumerable.SequenceEqual(Enumerable.Reverse(a), b);", 7, DisplayName = "compared with an array on the right")]
    [DataRow("int M(int[] a, int[] b) { if (b == null) throw new ArgumentException(Convert.ToString((object)Enumerable.Reverse(a))); return 1; }", 9, DisplayName = "handed to a method of .NET before a throw")]
    public void ResultOfReverseIsNoObjectForTheCheckOfTheStack(string member, int offset, bool debug = false)
    {
        var image = TestAssemblies.Compile("Turned", $"using System; using System.Linq; using System.Collections.Generic; public static class T {{ public static {member} }}", optimization: debug ? OptimizationLevel.Debug : OptimizationLevel.Release);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Assert.IsNull(extraction.Image);
        Assert.AreEqual($"The method T::M has an invalid path: the instruction finds other values than it needs, {OneOrTwo}{offset}).", extraction.Unsupported);
    }

    /// <summary>The neighbour: a result further below is not the reason when the instruction does not take it.</summary>
    [TestMethod]
    [DataRow("Same((object)s)", 7)]
    [DataRow("Same(a, 1, (object)s)", 9)]
    public void ResultOfReverseBelowTheOperandsIsNotTheReason(string array, int offset)
    {
        var image = TestAssemblies.Compile("Turned", $$"""
            using System.Linq;
            public static class T
            {
                public static bool M(int[] a, string s) => Enumerable.SequenceEqual(Enumerable.Reverse(a), Enumerable.Reverse({{array}}));
                static int[] Same(object x) => x == null ? null : new int[1];
                static int[] Same(object x, int y, object z) => x == z || y == 0 ? null : new int[1];
            }
            """);
        Assert.AreEqual($"The method T::M has an invalid path: the instruction finds other values than it needs, or one of a type outside the profile (IL offset {offset}).",
            ProgramExtractor.Extract(image, TestImage.Method(image), [ProgramStrings.Value], texts: IrText.Number).Unsupported);
    }

    /// <summary>Where only one of two paths brings a result, the message names it as well, whether the comparison or the place where they meet is looked at first.</summary>
    [TestMethod]
    [DataRow("c ? Enumerable.Reverse(a) : b", "the instruction finds other values than it needs, ")]
    [DataRow("c ? a : Enumerable.Reverse(b)", "paths meet here with different values on the stack, on one of them ")]
    [DataRow("c ? Enumerable.Reverse(a) : null", "the instruction finds other values than it needs, ")]
    [DataRow("c ? null : Enumerable.Reverse(a)", "paths meet here with different values on the stack, on one of them ")]
    public void ResultOfReverseOnOnePathOnlyIsNamed(string one, string what)
    {
        var image = TestAssemblies.Compile("Turned", $"using System.Linq; public static class T {{ public static bool M(int[] a, int[] b, bool c) => Enumerable.SequenceEqual({one}, Enumerable.Reverse(b)); }}");
        StringAssert.StartsWith(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported,
            $"The method T::M has an invalid path: {what}{OneOrTwo}");
    }

    /// <summary>The compiler keeps these results on the stack, so they go directly into the comparison: one on each path, one for both sides, and one in a variable that is read once.</summary>
    [TestMethod]
    [DataRow("return Enumerable.SequenceEqual(c ? Enumerable.Reverse(a) : Enumerable.Reverse(b), Enumerable.Reverse(b));")]
    [DataRow("var z = Enumerable.Reverse(a); return Enumerable.SequenceEqual(z, z);")]
    [DataRow("var z = Enumerable.Reverse(a); a[0] = 1; return Enumerable.SequenceEqual(z, Enumerable.Reverse(b));")]
    public void ResultsOfReverseAreComparedAsSequences(string body)
    {
        var image = TestAssemblies.Compile("Turned", $"using System.Linq; public static class T {{ public static bool M(int[] a, int[] b, bool c) {{ {body} }} }}");
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Assert.IsNotNull(extraction.Image, extraction.Unsupported);
    }

    /// <summary>The same for code no compiler writes; Lean says the same (<c>ConformanceExamples.lean</c>).</summary>
    [TestMethod]
    [DataRow(null, new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x02, 0x28, 31, 0, 0, 0, 0x28, 32, 0, 0, 0, 0x2A }, DisplayName = "compared")]
    [DataRow(null, new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x25, 0x28, 32, 0, 0, 0, 0x2A }, DisplayName = "dup")]
    [DataRow(null, new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x26, 0x17, 0x2A }, DisplayName = "pop")]
    [DataRow("or one of a type outside the profile (IL offset 1)", new byte[] { 0x17, 0x28, 31, 0, 0, 0, 0x26, 0x17, 0x2A }, DisplayName = "Reverse of a number")]
    [DataRow("or one of a type outside the profile (IL offset 1)", new byte[] { 0x02, 0x6F, 31, 0, 0, 0, 0x26, 0x17, 0x2A }, DisplayName = "Reverse with callvirt")]
    [DataRow(OneOrTwo + "7)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x25, 0x6F, 32, 0, 0, 0, 0x2A }, DisplayName = "SequenceEqual with callvirt")]
    [DataRow(OneOrTwo + "6)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x28, 31, 0, 0, 0, 0x26, 0x17, 0x2A }, DisplayName = "Reverse of the result")]
    [DataRow(OneOrTwo + "6)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x8E, 0x69, 0x2A }, DisplayName = "its length")]
    [DataRow(OneOrTwo + "6)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x7A }, DisplayName = "thrown")]
    [DataRow(OneOrTwo + "6)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x10, 0, 0x17, 0x2A }, DisplayName = "in the parameter")]
    [DataRow(OneOrTwo + "8)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x17, 0x17, 0x9D, 0x17, 0x2A }, DisplayName = "a number stored to it")]
    [DataRow("or one of a type outside the profile (IL offset 6)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x03, 0x26, 0x26, 0x17, 0x2A }, DisplayName = "below a parameter that does not exist")]
    [DataRow("or one of a type outside the profile (IL offset 6)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x06, 0x26, 0x26, 0x17, 0x2A }, DisplayName = "below a local variable that does not exist")]
    [DataRow("or one of a type outside the profile (IL offset 7)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x02, 0x65, 0x26, 0x26, 0x17, 0x2A }, DisplayName = "below the value that neg takes")]
    [DataRow("or one of a type outside the profile (IL offset 8)", new byte[] { 0x02, 0x28, 31, 0, 0, 0, 0x02, 0x02, 0x58, 0x26, 0x26, 0x17, 0x2A }, DisplayName = "below the values that add takes")]
    [DataRow("paths meet here with different values on the stack, on one of them " + OneOrTwo, new byte[] { 0x02, 0x2D, 3, 0x02, 0x2B, 6, 0x02, 0x28, 31, 0, 0, 0, 0x26, 0x17, 0x2A }, DisplayName = "the array on another path")]
    public void OnlyTwoResultsOfReverseAreCompared(string? reason, byte[] il)
    {
        var ints = ProgramKind.ArrayOf(ProgramKind.Int32);
        var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [ints], ProgramKind.Bool, 0, [], Tiny(il), ProgramDecoder.Decode(Tiny(il), false).Code!, "T::M");
        var analysis = ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [new(31, ExternalKind.ReverseInts, [ints], ProgramKind.Object, "Reverse"),
            new(32, ExternalKind.IteratorEqual, [ProgramKind.Object, ProgramKind.Object], ProgramKind.Bool, "SequenceEqual")], [], [], [], []));
        Expect.Answer(reason, analysis.Invalid);
    }

    [TestMethod]
    public void ChangedAssemblyTokenDisablesTheLinqModel()
    {
        var image = Compile("public static bool M(int[] a) => System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.Reverse(a), System.Linq.Enumerable.Reverse(a));");
        var token = TestImage.Method(image);
        Assert.IsNotNull(ProgramExtractor.Extract(image, token, []).Image);
        var index = image.AsSpan().IndexOf(Convert.FromHexString("B03F5F7F11D50A3A"));
        Assert.IsGreaterThan(0, index);
        image[index] ^= 1;
        Expect.Refused("T::M uses a generic method outside the profile (IL offset 1)", ProgramExtractor.Extract(image, token, []).Unsupported);
    }

    private const string Using = "public static int M(System.Collections.Generic.List<Loner> a, System.Collections.Generic.List<Loner> b) ";

    [TestMethod]
    [DataRow("=> a.Count;", ExternalKind.ListCount)]
    [DataRow("=> a[0] == null ? 0 : 1;", ExternalKind.ListItem)]
    [DataRow("=> System.Linq.Enumerable.SequenceEqual(a, b, System.Collections.Generic.EqualityComparer<Loner>.Create(Alike)) ? 1 : 0;", ExternalKind.SequenceEqual)]
    [DataRow("=> System.Linq.Enumerable.SequenceEqual(a, b, System.Collections.Generic.EqualityComparer<Loner>.Create(Alike)) ? 1 : 0;", ExternalKind.ComparerNew)]
    public void MethodsOfDotNetWhoseMeaningTheModelStatesAreNamed(string body, ExternalKind kind)
        => Assert.Contains(e => e.Kind == kind, Program("static bool Alike(Loner a, Loner b) => a == b; " + Using + body).Externals);

    /// <summary>A list in a field, and one behind the interfaces that read it (issue 117, ADR-61).</summary>
    [TestMethod]
    [DataRow("public static int M(IReadOnlyCollection<int> a) => a.Count;", ExternalKind.ListCount)]
    [DataRow("public static int M(IReadOnlyList<int> a) => a.Count;", ExternalKind.ListCount)]
    [DataRow("public static int M(IReadOnlyList<int> a) => a[0];", ExternalKind.ReadOnlyItem)]
    [DataRow("public static string M(IReadOnlyList<string> a) => a[0];", ExternalKind.ReadOnlyItem)]
    [DataRow("public static string M(List<string> a) => a[0];", ExternalKind.ListItem)]
    [DataRow("public class C { public List<int> Lines; } public static int M(C a) => a.Lines[0];", ExternalKind.ListItem)]
    [DataRow("public class C { public IReadOnlyList<int> Lines { get; } } public static int M(C a) => a.Lines.Count;", ExternalKind.ListCount)]
    [DataRow("static IReadOnlyList<int> Two(int a) => [a, a]; public static int M(IReadOnlyList<int> a) => a[0];", ExternalKind.ReadOnlyItem, DisplayName = "next to a class C# makes for a collection")]
    public void ListInAFieldOrBehindAnInterfaceIsRead(string members, ExternalKind kind)
    {
        var image = Compile(members, "using System.Collections.Generic; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
        Expect.Accepted(extraction.Unsupported);
        Assert.Contains(e => e.Kind == kind, extraction.Image!.Externals);
        StringAssert.Contains(ProgramText.Section(extraction, "M"), kind == ExternalKind.ListCount ? ".listCount" : kind == ExternalKind.ListItem ? " .argumentOutOfRange)" : " .other)");
    }

    [TestMethod]
    [DataRow("public static int M(IList<int> a) => a[0];", "IList`1::get_Item", DisplayName = "an interface that can change it")]
    [DataRow("public static int M(ICollection<int> a) => a.Count;", "ICollection`1::get_Count")]
    [DataRow("public static int M(IReadOnlyDictionary<int, int> a) => a.Count;", "::get_Count")]
    [DataRow("public static bool M(IReadOnlyList<object> a) => a[0] == null;", "IReadOnlyList`1::get_Item", DisplayName = "entries that can be strings")]
    [DataRow("public static int M(IReadOnlyList<int> a) => a.Count; sealed class Own : IReadOnlyCollection<long> { public int Count => -1; public IEnumerator<long> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }", "IReadOnlyCollection`1::get_Count", DisplayName = "a class of the assembly behind it")]
    [DataRow("public static int M(IReadOnlyList<int> a) => a.Count; interface IOwn : IReadOnlyList<int> { }", "IReadOnlyCollection`1::get_Count", DisplayName = "an interface of the assembly behind it")]
    public void OtherInterfacesAndClassesOfTheAssemblyBehindThemAreRefused(string members, string reason) // issue 117
    {
        var image = Compile(members, "using System.Collections.Generic; " + Types);
        Expect.Refused(reason + ", which is not part of the assembly", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
    }

    private const string OwnSet = " sealed class Own : IReadOnlySet<int> { public int Count => 0; public bool Contains(int i) => false; public bool IsProperSubsetOf(IEnumerable<int> o) => false; public bool IsProperSupersetOf(IEnumerable<int> o) => false; public bool IsSubsetOf(IEnumerable<int> o) => false; public bool IsSupersetOf(IEnumerable<int> o) => false; public bool Overlaps(IEnumerable<int> o) => false; public bool SetEquals(IEnumerable<int> o) => false; public IEnumerator<int> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }";

    /// <summary>Any and All with a condition (ADR-63).</summary>
    [TestMethod]
    [DataRow("public static bool M(int[] a) => a.All(x => x > 0);", 1)]
    [DataRow("public static bool M(List<long> a) => a.Any(x => x > 0);", 1)]
    [DataRow("public static bool M(IReadOnlyList<int> a) => a.Any(x => x > 0);", 1)]
    [DataRow("public sealed class C { public int V; } public static bool M(List<C> a) => a.All(x => x.V > 0) && a.Any(x => x.V > 1);", 1)]
    [DataRow("public static bool M(List<long> a, int[] b) => a.All(x => x > 0) && b.All(x => x > 0);", 2, DisplayName = "one comparer for each type of entry")]
    public void ConditionForEntriesIsRead(string members, int types) // issue 118
    {
        var image = Compile(members, "using System.Collections.Generic; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Assert.IsNotNull(extraction.Image, extraction.Unsupported);
        Assert.AreEqual(types, extraction.Image.Externals.Count(e => e.Kind == ExternalKind.SequenceEqual));
        Assert.Contains(m => m.Name.StartsWith("System.Linq.Enumerable::A", StringComparison.Ordinal), extraction.Image.Methods);
        CollectionAssert.AllItemsAreUnique(extraction.Image.Methods.Select(m => m.Token).Concat(extraction.Image.Externals.Select(e => e.Token)).ToList());
    }

    /// <summary>Any and Count without a condition, and the searches with one (ADR-74). The loop of a search is no loop of the method.</summary>
    [TestMethod] // issue 568
    [DataRow("public static bool M(int[] a) => a.Any();", "Any")]
    [DataRow("public static int M(List<long> a) => a.Count();", "Count")]
    [DataRow("public static int M(int[] a) => a.Count(x => x > 0);", "Count")]
    [DataRow("public static long M(IReadOnlyList<long> a) => a.First(x => x > 0);", "First")]
    [DataRow("public sealed class C { public int V; } public static C M(List<C> a) => a.FirstOrDefault(x => x.V > 0);", "FirstOrDefault")]
    [DataRow("static bool Is(int x) => x > 0; public static int M(int[] a) => a.Count(Is) + a.First(Is);", "Count, First", DisplayName = "a method group, and two searches")]
    public void SearchesThroughASequenceAreRead(string members, string names)
    {
        foreach (var optimization in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = TestAssemblies.Compile("Searches", $"using System.Collections.Generic; using System.Linq; {Types} public static class T {{ {members} }}", optimization: optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
            Assert.IsNotNull(extraction.Image, extraction.Unsupported);
            Assert.IsNull(extraction.Uncovered, extraction.Uncovered);
            const string linq = "System.Linq.Enumerable::";
            Assert.AreEqual(names, string.Join(", ", extraction.Image.Methods.Where(m => m.Name.StartsWith(linq, StringComparison.Ordinal)).Select(m => m.Name[linq.Length..]).Order(StringComparer.Ordinal)));
            CollectionAssert.AllItemsAreUnique(extraction.Image.Methods.Select(m => m.Token).Concat(extraction.Image.Externals.Select(e => e.Token)).ToList());
        }
    }

    /// <summary>Neighbouring case of the loop of a search: one of the method itself.</summary>
    [TestMethod] // issue 568
    public void ALoopBesideASearchIsNotCovered()
    {
        var image = Compile("public static int M(int[] a) { var n = a.Count(x => x > 0); while (n > 9) n -= 9; return n; }", "using System.Collections.Generic; using System.Linq; " + Types);
        StringAssert.Contains(ProgramExtractor.Extract(image, TestImage.Method(image), []).Uncovered, "M contains a loop");
    }

    [TestMethod]
    [DataRow("public static int M(int[] a) => a.First();", "uses a generic method outside the profile (IL offset 1)")]
    [DataRow("public static int M(int[] a) => a.Last(x => x > 0);", "uses a generic method outside the profile (IL offset 32)")]
    [DataRow("public static int M(int[] a) => a.FirstOrDefault(x => x > 0, 7);", "uses a generic method outside the profile (IL offset 33)", DisplayName = "a default of its own")]
    [DataRow("public static long M(int[] a) => a.LongCount(x => x > 0);", "uses a generic method outside the profile (IL offset 32)")]
    [DataRow("public static int M(int[] a) => a.FirstOrDefault();", "uses a generic method outside the profile (IL offset 1)")]
    [DataRow("public struct P { public int X; } public static int M(P[] a) => a.FirstOrDefault(x => x.X > 0).X;", "uses a generic method outside the profile (IL offset 32)", DisplayName = "a struct")]
    [DataRow("public static int M((int A, int B)[] a) => a.FirstOrDefault(x => x.A > 0).B;", "uses a generic method outside the profile (IL offset 32)", DisplayName = "a tuple")]
    [DataRow("public static bool M(int?[] a) => a.Any(x => x > 0);", "uses a generic method outside the profile (IL offset 32)")]
    [DataRow("public static bool M(int[] a) => a.SkipWhile(x => x > 0) == null;", "uses a generic method outside the profile (IL offset 32)", DisplayName = "another method with the same shape")]
    public void OtherConditionsForEntriesStayUnknown(string members, string reason) // issue 118
    {
        var image = Compile(members, "using System.Collections.Generic; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Expect.Refused(reason, extraction.Unsupported ?? extraction.Uncovered);
    }

    /// <summary>What the caller passes behind <c>IEnumerable</c> is a list of the model (ADR-77). A class of the assembly that yields other entries is none of it.</summary>
    [TestMethod] // issue 571
    [DataRow("public static bool M(IEnumerable<int> a) => a.All(x => x > 0);")]
    [DataRow("public static bool M(IEnumerable<Tone> a) => a.Any(x => x == Tone.High);")]
    [DataRow("public static bool M(IEnumerable<Cell> a) => a.Any(x => x.A > 0);", DisplayName = "entries of a class that can have derived ones")]
    [DataRow("public static bool M(IEnumerable<int> a) => Own(a); static bool Own(IEnumerable<int> a) => a.All(x => x > 0);", DisplayName = "handed on")]
    [DataRow("public static bool M(IEnumerable<int> a) => a.All(x => x > 0); sealed class Own : IEnumerable<long> " + Yields, DisplayName = "a class of other entries beside it")]
    [DataRow("public static bool M(IEnumerable<Sub> a) => a.All(x => x.A > 0); sealed class Own : IEnumerable<Cell> { public IEnumerator<Cell> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }", DisplayName = "a class of entries that need not be one")]
    [DataRow("static IReadOnlyList<int> Two(int a) => [a, a]; public static bool M(IEnumerable<int> a) => a.All(x => x > 0);", DisplayName = "next to a class C# makes for a collection")]
    public void SequenceThatIsPassedIsAList(string members)
    {
        var image = Compile(members, "using System.Collections.Generic; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        Assert.IsNotNull(extraction.Image, extraction.Unsupported);
        Assert.IsNull(extraction.Uncovered);
        Assert.AreEqual(ProgramShape.List, extraction.Image.Methods.First(m => m.Token == extraction.Image.Entry).Parameters[0].Shape);
    }

    private const string Yields = "{ public IEnumerator<long> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }";

    [TestMethod] // issue 571
    [DataRow("public static bool M(IEnumerable<long> a) => a.All(x => x > 0); sealed class Own : IEnumerable<long> " + Yields, "T/Own of the assembly is one", DisplayName = "a class of the assembly")]
    [DataRow("public static bool M(IEnumerable<long> a) => a.All(x => x > 0); struct Own : IEnumerable<long> " + Yields, "T/Own of the assembly is one", DisplayName = "a struct of the assembly")]
    [DataRow("public static bool M(IEnumerable<long> a) => a.All(x => x > 0); interface IOwn : IReadOnlyCollection<long> { }", "T/IOwn of the assembly is one", DisplayName = "an interface of the assembly")]
    [DataRow("public static bool M(IEnumerable<long> a) => a.All(x => x > 0); static IEnumerable<long> Own() { yield return 1; }", "of the assembly is one", DisplayName = "the class C# makes for yield")]
    [DataRow("public static bool M(IEnumerable<Cell> a) => a.All(x => x.A > 0); sealed class Own : IEnumerable<Sub> { public IEnumerator<Sub> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }", "T/Own of the assembly is one", DisplayName = "a class of derived entries")]
    [DataRow("public static bool M(IEnumerable<long> a) => a.All(x => x > 0); sealed class Own<P> : IEnumerable<P> { public IEnumerator<P> GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }", "of the assembly is one", DisplayName = "a class of any entries")]
    [DataRow("public static bool M(IEnumerable<long> a) => a.All(x => x > 0); sealed class Own : List<long>, IEnumerable<long> { IEnumerator<long> IEnumerable<long>.GetEnumerator() => null; }", "T/Own of the assembly is one", DisplayName = "a list that yields something else")]
    public void SequenceOfTheAssemblyIsRefused(string members, string reason)
    {
        var image = Compile(members, "using System.Collections.Generic; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        StringAssert.Contains(extraction.Unsupported, "T::M takes an IEnumerable<T>, and ");
        StringAssert.Contains(extraction.Unsupported, reason);
        Assert.AreEqual((TestImage.Method(image), 0), (extraction.Refusal!.Method, extraction.Refusal.Offset));
    }

    /// <summary>An <c>ImmutableArray</c> is the array in it, and its members are described as IL on that array (ADR-77).</summary>
    [TestMethod] // issue 571
    [DataRow("public static int M(ImmutableArray<int> a) => a.Length;", "get_Length")]
    [DataRow("public static bool M(ImmutableArray<byte> a) => a.IsEmpty;", "get_IsEmpty")]
    [DataRow("public static bool M(ImmutableArray<Cell> a) => a.IsDefault;", "get_IsDefault")]
    [DataRow("public static bool M(ImmutableArray<Tone> a) => a.IsDefaultOrEmpty;", "get_IsDefaultOrEmpty")]
    [DataRow("public static long M(ImmutableArray<long> a) => a[1];", "get_Item")]
    [DataRow("public static uint M(ImmutableArray<uint> a) => a[1];", "get_Item")]
    [DataRow("public static char M(ImmutableArray<char> a) => a[1];", "get_Item")]
    [DataRow("public static bool M(ImmutableArray<bool> a) => a[1];", "get_Item")]
    [DataRow("public static Cell M(ImmutableArray<Cell> a) => a[1];", "get_Item")]
    [DataRow("public static int M(ImmutableArray<string> a) => a.Length;", "get_Length")]
    [DataRow("public static bool M(ImmutableArray<int> a, ImmutableArray<int> b) => a == b;", "op_Equality")]
    [DataRow("public static bool M(ImmutableArray<int> a, ImmutableArray<int> b) => a != b;", "op_Inequality")]
    [DataRow("public static bool M(ImmutableArray<int> a) => a.All(x => x > 0);", "All")]
    [DataRow("public static bool M(ImmutableArray<Cell> a) => a.Any(x => x.A > 0);", "Any")]
    [DataRow("public static int M(Box b) => b.Kept.Length; public sealed class Box { public ImmutableArray<int> Kept; }", "get_Length", DisplayName = "in a field")]
    [DataRow("public static int M(ImmutableArray<int> a) => Own(a); static int Own(ImmutableArray<int> b) { var c = b; return c.Length; }", "get_Length", DisplayName = "handed on")]
    public void MembersOfAnImmutableArrayAreDescribed(string members, string member)
    {
        var image = Compile(members, "using System.Collections.Immutable; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: _ => 0);

        Assert.IsNotNull(extraction.Image, extraction.Unsupported);
        Assert.IsNull(extraction.Uncovered);
        Assert.Contains(m => m.ReadsImmutable && m.Name.EndsWith("::" + member, StringComparison.Ordinal), extraction.Image.Methods);
    }

    /// <summary>Only its described members take the value. None of them makes one, and nothing reads it as the array it is in the model.</summary>
    [TestMethod] // issue 571
    [DataRow("public static int M(int[] a) => ImmutableArray.Create(a).Length;", DisplayName = "making one")]
    [DataRow("public static int M(int a) { ImmutableArray<int> b = default; return b.Length; }", DisplayName = "the one of default, made here")]
    [DataRow("public static int M(ImmutableArray<int> a) { a = default; return a.Length; }", DisplayName = "the one of default, stored")]
    [DataRow("public static int M(int a) { ImmutableArray<int> b = [a]; return b.Length; }", DisplayName = "a collection expression")]
    [DataRow("public static bool M(ImmutableArray<int> a) => Own(a); static bool Own(System.Collections.Generic.IEnumerable<int> a) => a.All(x => x > 0);", DisplayName = "boxed")]
    [DataRow("public static object M(ImmutableArray<int> a) => a;", DisplayName = "boxed as an object")]
    [DataRow("public static bool M(ImmutableArray<int> a) { foreach (var x in a) if (x < 0) return false; return true; }", DisplayName = "foreach")]
    [DataRow("public static int M(ImmutableArray<int> a) => a.First();", DisplayName = "First")]
    [DataRow("public static bool M(ImmutableArray<int> a) => a.Contains(1);", DisplayName = "Contains")]
    [DataRow("public static int M(ImmutableArray<int> a) => a.Add(1).Length;", DisplayName = "Add")]
    [DataRow("public static int M(ImmutableArray<short> a) => a.Length;", DisplayName = "entries the model does not describe")]
    [DataRow("public static string M(ImmutableArray<string> a) => a[1];", DisplayName = "a string as an entry, which the model of a described member does not tell from an object")]
    [DataRow("public static int M(ImmutableArray<Cell> a) => a.As<Sub>().Length;", DisplayName = "As, which can give the one of default")]
    [DataRow("public static int M(ImmutableArray<(int, int)> a) => a[1].Item1;", DisplayName = "a tuple as an entry")]
    [DataRow("public struct Pair { public int A; } public static int M(ImmutableArray<Pair> a) => a[1].A;", DisplayName = "a struct as an entry")]
    public void OtherUsesOfAnImmutableArrayAreRefused(string members)
    {
        var image = Compile(members, "using System.Collections.Immutable; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: _ => 0);

        Assert.IsNull(extraction.Image);
        StringAssert.Contains(extraction.Unsupported, "outside the profile");
    }

    /// <summary>Structs and tuples as entries: what asks a condition for each takes them (ADR-77). An array of them is not described.</summary>
    [TestMethod] // issue 571
    [DataRow("public static bool M(List<Pair> a) => a.All(x => x.A > 0);", null)]
    [DataRow("public static bool M(IReadOnlyCollection<Pair> a) => a.Any(x => x.IsNone);", null, DisplayName = "a property of the struct")]
    [DataRow("public static bool M(IEnumerable<Pair> a) => a.All(x => x.A > 0);", null)]
    [DataRow("public static bool M(IEnumerable<(int, Pair)> a) => a.All(x => x.Item1 > x.Item2.A);", null)]
    [DataRow("public static bool M(ImmutableArray<(int, int)> a) => a.Any(x => x.Item1 > x.Item2);", null)]
    [DataRow("public static int M(List<Pair> a) => a[1].A;", null, DisplayName = "the entry of a list")]
    [DataRow("public static bool M(List<string> a) => a.All(x => x != null);", "System.Linq.Enumerable::All asks a function for entries that are strings", DisplayName = "a string as an entry, which no function takes")]
    [DataRow("public static int M(IEnumerable<int> a) => a.Count(x => x > 0);", null)]
    [DataRow("public static bool M(IEnumerable<int> a) => a.Any();", null)]
    [DataRow("public static int M(IEnumerable<int> a) => a.Count() + a.First(x => x > 0);", null)]
    [DataRow("public static int M(IEnumerable<int> a) => a.FirstOrDefault(x => x > 0);", null)]
    [DataRow("public static int M(List<Pair> a) => a.Count(x => x.A > 0);", "a generic method outside the profile")]
    [DataRow("public static int M(List<Pair> a) => a.First(x => x.A > 0).A;", "a generic method outside the profile")]
    [DataRow("public static int M(IEnumerable<(int, int)> a) => a.FirstOrDefault(x => x.Item1 > 0).Item1;", "a generic method outside the profile", DisplayName = "zeros and not null without a match")]
    [DataRow("public static int M(ImmutableArray<int> a) => a.First(x => x > 0);", "a generic method outside the profile")]
    [DataRow("public static int M(Pair[] a) => a[1].A;", "outside the profile", DisplayName = "an array of structs")]
    [DataRow("public static bool M(IEnumerable<int?> a) => a.All(x => x > 0);", "a generic method outside the profile", DisplayName = "a Nullable as an entry")]
    public void EntriesThatAreStructsAreDescribed(string members, string? reason)
    {
        var image = Compile(members + " public struct Pair { public int A; public readonly bool IsNone => A == 0; }", "using System.Collections.Generic; using System.Collections.Immutable; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: _ => 0);

        Assert.AreEqual(reason is null, extraction.Image is not null && extraction.Uncovered is null, extraction.Unsupported ?? extraction.Uncovered);
        StringAssert.Contains(extraction.Unsupported ?? extraction.Uncovered ?? "", reason ?? "");
    }

    /// <summary>A query calls its functions when it is read. Nothing in the model is one.</summary>
    [TestMethod] // issue 571
    [DataRow("public static bool M(IEnumerable<int> a) => a.Where(x => x > 0).All(x => x > 1);", "uses a query of Where or Select for something else")]
    [DataRow("public static bool M(IEnumerable<int> a) => Own(a.Select(x => x + 1)); static bool Own(IEnumerable<int> a) => a.All(x => x > 0);", "uses a query of Where or Select for something else")]
    [DataRow("public static bool M(IEnumerable<int> a) { foreach (var x in a) if (x < 0) return false; return true; }", "::GetEnumerator")]
    [DataRow("public static bool M(IEnumerable<int> a, IEnumerable<int> b) => a.SequenceEqual(b, EqualityComparer<int>.Create((x, y) => x == y));", "SequenceEqual on an IEnumerable<T>", DisplayName = "the number of calls depends on whether .NET can ask for the length")]
    public void QueryAndOtherReadingOfASequenceIsRefused(string members, string reason)
    {
        var image = Compile(members, "using System.Collections.Generic; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);

        StringAssert.Contains(extraction.Unsupported ?? extraction.Uncovered, reason);
    }

    /// <summary>Where, Select, ToArray and ToList (ADR-75): the classes of a query, its methods and the loop of the end, in which nothing is a loop of the method.</summary>
    [TestMethod] // issue 569
    [DataRow("public static int[] M(int[] a) => a.Where(x => x > 0).ToArray();", "ToArray, Where")]
    [DataRow("public static List<int> M(List<int> a) => a.Select(x => x + 1).ToList();", "Select, ToList")]
    [DataRow("public static List<long> M(IReadOnlyList<int> a) => a.Select(x => (long)x).Where(x => x > 1).ToList();", "Select, ToList, Where", DisplayName = "entries of another type")]
    [DataRow("public static int M(int[] a) { var q = a.Where(x => x > 0); return q.ToArray().Length - q.ToList().Count; }", "ToArray, ToList, Where", DisplayName = "a query in a local variable, used twice")]
    [DataRow("public static int[] M(int[] a, bool b) { IEnumerable<int> q = a; if (b) q = q.Where(x => x > 0); return q.ToArray(); }", "ToArray, Where", DisplayName = "a query on one path")]
    [DataRow("public sealed class C { public int V; } public static C[] M(List<C> a) => a.Where(x => x != null).ToArray();", "ToArray, Where")]
    [DataRow("public static List<int> M(int[] a) => a.ToList();", "ToList")]
    [DataRow("public static int[] M(IEnumerable<int> a) => [.. a];", "ToArray", DisplayName = "a spread alone")]
    public void QueriesOverASequenceAreRead(string members, string names)
    {
        foreach (var optimization in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = TestAssemblies.Compile("Queries", $"using System; using System.Collections.Generic; using System.Linq; {Types} public static class T {{ {members} }}", optimization: optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
            Assert.IsNotNull(extraction.Image, extraction.Unsupported);
            Assert.IsNull(extraction.Uncovered, extraction.Uncovered);
            const string linq = "System.Linq.Enumerable::";
            Assert.AreEqual(names, string.Join(", ", extraction.Image.Methods.Where(m => m.Token >> 24 == 0x2B).Select(m => m.Name[linq.Length..]).Distinct().Order(StringComparer.Ordinal)));
            CollectionAssert.AllItemsAreUnique(extraction.Image.Methods.Select(m => m.Token).Concat(extraction.Image.Externals.Select(e => e.Token)).Concat(extraction.Image.Fields.Select(f => f.Token)).Concat(extraction.Image.Classes.Select(c => c.Token)).ToList());
        }
    }

    /// <summary>A query that somebody else gets, or that is used for something else than an end, is refused and never accepted silently (ADR-75).</summary>
    [TestMethod] // issue 569
    [DataRow("static IEnumerable<int> Kept; public static void M(int[] a) { Kept = a.Where(x => x > 0); }", DisplayName = "a static field")]
    [DataRow("public sealed class C { public IEnumerable<int> Q; } public static void M(C c, int[] a) { c.Q = a.Select(x => x); }", DisplayName = "a field")]
    [DataRow("public static IEnumerable<int> M(int[] a) => a.Where(x => x > 0);", DisplayName = "the result")]
    [DataRow("static IEnumerable<int> Out(int[] a) => a.Where(x => x > 0); public static int M(int[] a) => Out(a).ToArray().Length;", DisplayName = "the result of another method")]
    [DataRow("static int In(IEnumerable<int> q) => 1; public static int M(int[] a) => In(a.Where(x => x > 0));", DisplayName = "an argument")]
    [DataRow("static int In(IEnumerable<int> q) => 1; public static int M(int[] a, bool b) { IEnumerable<int> q = a; if (b) q = a.Where(x => x > 0); return In(q); }", DisplayName = "an argument on one path")]
    [DataRow("public static int M(int[] a) { var q = a.Where(x => x > 0); Func<int> f = () => q.ToArray().Length; return f(); }", DisplayName = "captured")]
    [DataRow("public static bool M(int[] a) => a.Where(x => x > 0) == null;", DisplayName = "compared with null")]
    [DataRow("public static bool M(int[] a) => a.Where(x => x > 0) == a.Where(x => x > 0);", DisplayName = "compared")]
    [DataRow("public static bool M(int[] a) => a.Where(x => x > 0) is int[];", DisplayName = "asked for its type")]
    [DataRow("public static object M(int[] a) { object q = a.Where(x => x > 0); return q; }", DisplayName = "in a variable of another type")]
    [DataRow("public static int M(int[] a) { IEnumerable<int>[] q = new IEnumerable<int>[1]; q[0] = a.Where(x => x > 0); return 1; }", DisplayName = "in an array")]
    [DataRow("public static bool M(int[] a) => a.Where(x => x > 0).Any();")]
    [DataRow("public static int M(int[] a) => a.Where(x => x > 0).Count();")]
    [DataRow("public static int M(int[] a) => a.Select(x => x + 1).First(x => x > 0);")]
    [DataRow("public static bool M(int[] a) => a.Select(x => x + 1).All(x => x > 0);")]
    [DataRow("public static int M(int[] a) { var n = 0; foreach (var x in a.Where(x => x > 0)) n = x; return n; }", DisplayName = "foreach")]
    public void AQueryThatLeavesTheMethodIsRefused(string members)
    {
        foreach (var optimization in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = TestAssemblies.Compile("Queries", $"using System; using System.Collections.Generic; using System.Linq; {Types} public static class T {{ {members} }}", optimization: optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
            Assert.IsNotNull(extraction.Unsupported ?? extraction.Uncovered, members);
            Console.WriteLine($"{members}: {extraction.Unsupported ?? extraction.Uncovered}");
        }
    }

    [TestMethod] // issue 569
    [DataRow("public static int[] M(int[] a) => a.Where((x, i) => x > i).ToArray();", DisplayName = "with the position")]
    [DataRow("public static int[] M(int[] a) => a.Select((x, i) => x + i).ToArray();", DisplayName = "with the position in Select")]
    [DataRow("public static int?[] M(int[] a) => a.Select(x => (int?)x).ToArray();")]
    [DataRow("public static int M((int A, int B)[] a) => a.Where(x => x.A > 0).ToArray().Length;", DisplayName = "a tuple")]
    [DataRow("public struct P { public int X; } public static int M(List<P> a) => a.Where(x => x.X > 0).ToList().Count;", DisplayName = "a list of structs")]
    [DataRow("public struct P { public int X; } public static int M(List<P> a) => a.ToList().Count;", DisplayName = "a copy of a list of structs")]
    [DataRow("public struct P { public int X; } public static int M(List<P> a) => a.Select(x => x.X).ToArray().Length;", DisplayName = "numbers of structs")]
    [DataRow("public static int M(List<(int A, int B)> a) => a.Where(x => x.A > 0).ToList().Count;", DisplayName = "a list of tuples")]
    [DataRow("public static int M(int[] a) => a.Select(x => (x, x)).ToList().Count;", DisplayName = "numbers to tuples")]
    [DataRow("public static int M(int[] a) => a.Skip(1).ToArray().Length;")]
    [DataRow("public static int M(int[] a) => a.ToHashSet().Count;")]
    public void OtherQueriesStayUnknown(string members)
    {
        var image = Compile(members, "using System.Collections.Generic; using System.Linq; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        StringAssert.Contains(extraction.Unsupported ?? extraction.Uncovered, "outside the profile");
    }

    /// <summary>An empty result of ToArray is the array that Array.Empty gives: one row for both.</summary>
    [TestMethod] // issue 569
    public void TheEmptyArrayOfAQueryIsTheOneOfTheProgram()
    {
        foreach (var (members, token) in new[] { ("public static bool M(int[] a) => a.Where(x => x > 0).ToArray() == Array.Empty<int>();", 0x2B), ("public static bool M(int[] a) => Array.Empty<long>() == null && a.Where(x => x > 0).ToArray() == a;", 0x74) })
        {
            var image = Compile(members, "using System; using System.Collections.Generic; using System.Linq; " + Types);
            var program = ProgramExtractor.Extract(image, TestImage.Method(image), []).Image!;
            var empty = program.Statics.Single(s => s.Empty is { Shape: ProgramShape.Int32 });
            Assert.AreEqual(token, empty.Token >> 24);
            Assert.AreEqual(empty.Token, (int)program.Methods.Single(m => m.Name.EndsWith("::ToArray", StringComparison.Ordinal)).Code.Instructions.Single(i => i.Op == ProgramOp.Ldsfld).Operand);
        }
    }

    private const string Shown = """
        public enum Tone { Low, Mid = 5 } public enum Small : byte { No, Yes = 200 } public enum Unsigned : ushort { A = 65535 } public enum Signed : sbyte { A = -1 } public enum Short : short { A = -300 }
        [System.Flags] public enum Rights { None, Read } public enum Twice { One = 1, Eins = 1 } public enum Wide : long { A } public enum Much : uint { A } public enum NoneOfThem : ulong { }
        public class Holder { public Tone T; public int V; } public class Counted { public long N; } public struct Point { public int X; public override string ToString() => null; }
        """;

    /// <summary>The text of an int and of an enum (ADR-64).</summary>
    [TestMethod]
    [DataRow("public static string M(int a) => a.ToString(CultureInfo.InvariantCulture);", "", true)]
    [DataRow("public static string M(Holder a) => a.V.ToString(CultureInfo.InvariantCulture);", "", true)]
    [DataRow("public static string M(long a) => a.ToString(CultureInfo.InvariantCulture);", "", true)] // issue 574
    [DataRow("public static string M(Counted a) => a.N.ToString(CultureInfo.InvariantCulture);", "", true)]
    [DataRow("public static string M(long a, int b) => a.ToString(CultureInfo.InvariantCulture) + b.ToString(CultureInfo.InvariantCulture);", "", true)]
    [DataRow("public static string M(Tone a) => a.ToString();", "Low,Mid", false)]
    [DataRow("public static string M(Holder a) => a.T.ToString();", "Low,Mid", false)]
    [DataRow("public static string M(Small a) => a.ToString();", "No,Yes", false)]
    [DataRow("public static string M(Unsigned a) => a.ToString();", "A", false)]
    [DataRow("public static string M(Signed a) => a.ToString();", "A", false)]
    [DataRow("public static string M(Short a) => a.ToString();", "A", false)]
    [DataRow("public static string M(Tone a, int b) => a.ToString() + b.ToString(CultureInfo.InvariantCulture);", "Low,Mid", true)]
    [DataRow("public static string M(Tone a, Small b) => a.ToString() + b.ToString();", "Low,Mid,No,Yes", false)]
    [DataRow("public static string M(Unsigned a, Signed b) => a.ToString() + b.ToString();", "A", false, DisplayName = "one name of two enums is one text")]
    public void TextOfANumberOrANameIsRead(string members, string names, bool number) // issue 115
    {
        var image = Compile(members + Shown, "using System.Globalization; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
        Expect.Covered(extraction);
        Assert.AreEqual(names, string.Join(",", extraction.Image!.Texts.Values.Order(StringComparer.Ordinal)));
        Assert.AreEqual(number, extraction.Image.Externals.Any(e => e.Kind == ExternalKind.Invariant));
        Assert.AreEqual(names.Length > 0, extraction.Image.Externals.Any(e => e.Kind == ExternalKind.NameOf));
        Assert.DoesNotContain(i => i.Op is ProgramOp.Constrained or ProgramOp.Ldarga or ProgramOp.Ldflda, extraction.Image.Methods[0].Code.Instructions);
        StringAssert.Contains(ProgramText.Section(extraction, "M"), ".decimal");
        CollectionAssert.AllItemsAreUnique(extraction.Image.Methods.Select(m => m.Token).Concat(extraction.Image.Externals.Select(e => e.Token)).ToList());
    }

    private const string OtherNumber = "Described is only ToString(CultureInfo.InvariantCulture) of an int or a long";
    private const string OtherUse = "Described are ToString(CultureInfo.InvariantCulture) of an int or a long and ToString() of an enum of the assembly, on a variable or a field";

    [TestMethod]
    [DataRow("public static string M(int a) => a.ToString();", OtherNumber)]
    [DataRow("public static string M(int a) => a.ToString(\"N2\");", OtherNumber)]
    [DataRow("public static string M(int a) => a.ToString(\"N2\", CultureInfo.InvariantCulture);", OtherNumber)]
    [DataRow("public static string M(long a) => a.ToString();", OtherNumber)] // issue 574
    [DataRow("public static string M(long a) => a.ToString(\"N2\");", OtherNumber)]
    [DataRow("public static string M(long a) => a.ToString(\"N2\", CultureInfo.InvariantCulture);", OtherNumber)]
    [DataRow("public static string M(long a) => a.ToString(CultureInfo.CurrentCulture);", OtherUse)]
    [DataRow("public static string M(ulong a) => a.ToString(CultureInfo.InvariantCulture);", OtherNumber)]
    [DataRow("public static string M(uint a) => a.ToString(CultureInfo.InvariantCulture);", OtherNumber)]
    [DataRow("public static string M(byte a) => a.ToString(CultureInfo.InvariantCulture);", OtherNumber)]
    [DataRow("public static string M(double a) => a.ToString(CultureInfo.InvariantCulture);", OtherNumber)]
    [DataRow("public static string M(int a) => a.ToString(CultureInfo.CurrentCulture);", OtherUse)]
    [DataRow("public static string M(int a, System.IFormatProvider b) => a.ToString(b);", OtherUse)]
    [DataRow("public static string M(int[] a) => a[0].ToString(CultureInfo.InvariantCulture);", "opcode 0x8F", DisplayName = "an entry of an array")]
    [DataRow("public static string M(Rights a) => a.ToString();", "an enum with [Flags], whose text can join several names")]
    [DataRow("public static string M(Twice a) => a.ToString();", "where One and Eins have the same value")]
    [DataRow("public static string M(Wide a) => a.ToString();", "an enum of uint, long or ulong")]
    [DataRow("public static string M(Much a) => a.ToString();", "an enum of uint, long or ulong")]
    [DataRow("public static string M(NoneOfThem a) => a.ToString();", "an enum of uint, long or ulong")]
    [DataRow("public static string M(int a) => ((System.DayOfWeek)a).ToString();", "calls a method of System.DayOfWeek through its type", DisplayName = "an enum of .NET")]
    [DataRow("public static string M(Point a) => a.ToString();", "through its type", DisplayName = "a struct")]
    [DataRow("public static bool M(Tone a) => a.Equals(null);", "asks for the text of a value (IL offset 3) in a way that is outside the profile", DisplayName = "another member of an enum")]
    [DataRow("public static string M(Tone a, object b) => b.ToString() + a.ToString();", "for the text of a value and for something else", DisplayName = "the object first")]
    [DataRow("public static string M(Tone a, object b) => a.ToString() + b.ToString();", "for the text of a value and for something else", DisplayName = "the enum first")]
    public void OtherTextsOfValuesStayOutside(string members, string reason) // issue 115
    {
        var image = Compile(members + Shown, "using System.Globalization; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
        Expect.Refused(reason, extraction.Unsupported ?? extraction.Uncovered);
    }

    /// <summary>The questions for a key (ADR-62).</summary>
    [TestMethod]
    [DataRow("public static bool M(HashSet<int> a) => a.Contains(1);", 1, false)]
    [DataRow("public static bool M(List<char> a) => a.Contains('x');", 1, false)]
    [DataRow("public static bool M(IReadOnlySet<string> a) => a.Contains(\"x\");", 1, false)]
    [DataRow("public static bool M(Dictionary<int, object> a) => a.ContainsKey(1);", 1, false, DisplayName = "the value does not matter")]
    [DataRow("public static int M(IReadOnlyDictionary<string, int> a) => a[\"x\"];", 2, false)]
    // issue 565
    [DataRow("public static int M(Dictionary<int, int> a) => a.GetValueOrDefault(1);", 2, false)]
    [DataRow("public static long M(IReadOnlyDictionary<string, long> a, string k) => a.GetValueOrDefault(k, 7);", 2, false)]
    [DataRow("public static long M(Dictionary<long, long> a) { a.TryGetValue(7, out var v); return v; }", 0, true)]
    [DataRow("public static long M(Dictionary<string, long> a, string k) => a.TryGetValue(k, out var v) ? v : 0;", 0, true)]
    [DataRow("public class C { public HashSet<byte> Seen; } public static bool M(C a) => a.Seen.Contains(3);", 1, false)]
    [DataRow("public static bool M(HashSet<int> a) => a.Contains(1);" + OwnSet, 1, false, DisplayName = "a class of the assembly cannot stand behind a class")]
    public void QuestionForAKeyIsRead(string members, int asks, bool tries) // issue 117
    {
        var image = Compile(members, "using System.Collections.Generic; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
        Expect.Covered(extraction);
        Assert.AreEqual(asks, extraction.Image!.Externals.Count(e => e.Kind == ExternalKind.Ask));
        Assert.AreEqual(tries, extraction.Image.Externals.Any(e => e.Kind == ExternalKind.TryGet));
        Assert.AreEqual(tries, extraction.Image.Methods[0].Code.Instructions.Any(i => i.Op == ProgramOp.TryGet));
        Assert.HasCount(members.Contains("class C ", StringComparison.Ordinal) ? 1 : 0, extraction.Image.Keyed);
        StringAssert.Contains(ProgramText.Section(extraction, "M"), tries ? ".tryGet .int64" : ".ask 0");
    }

    [TestMethod]
    [DataRow("public static bool M(ISet<int> a) => a.Contains(1);", "ICollection`1::Contains, which is not part of the assembly", DisplayName = "an interface that can change it")]
    [DataRow("public static bool M(SortedSet<int> a) => a.Contains(1);", "SortedSet`1::Contains, which is not part of the assembly")]
    [DataRow("public static bool M(HashSet<int> a) => a.Add(1);", "HashSet`1::Add, which is not part of the assembly")]
    [DataRow("public static bool M(Dictionary<int, int> a) => a.ContainsValue(1);", "Dictionary`2::ContainsValue, which is not part of the assembly")]
    [DataRow("public static bool M(Dictionary<int, int> a) { a[1] = 2; return true; }", "Dictionary`2::set_Item, which is not part of the assembly")]
    [DataRow("public static bool M(HashSet<double> a, double k) => a.Contains(k);", "HashSet`1::Contains, which is not part of the assembly", true, DisplayName = "keys without a number")]
    [DataRow("public static bool M(HashSet<object> a) => a.Contains(null);", "HashSet`1::Contains, which is not part of the assembly", DisplayName = "keys that can be equal in their own way")]
    [DataRow("public static bool M(HashSet<int?> a) => a.Contains(1);", "HashSet`1::Contains, which is not part of the assembly")]
    [DataRow("public static bool M(Dictionary<int, string> a) => a[1] == null;", "Dictionary`2::get_Item, which is not part of the assembly")]
    [DataRow("public static bool M(Dictionary<int, string> a) => a.GetValueOrDefault(1) == null;", "uses a generic method", DisplayName = "a default of another type")] // issue 565
    [DataRow("public static bool M(IReadOnlySet<int> a) => a.Contains(1);" + OwnSet, "IReadOnlySet`1::Contains, which is not part of the assembly", DisplayName = "a class of the assembly behind the interface")]
    [DataRow("static int v; public static bool M(Dictionary<int, int> a) => a.TryGetValue(1, out v);", "The opcode 0x7F at IL offset 2 is outside the profile", DisplayName = "the value goes into a field")]
    [DataRow("public static bool M(Dictionary<int, int> a, int k) => a.TryGetValue(1, out k);", "T::M uses the address of a variable or a field for something else than reading a struct", DisplayName = "the value goes into a parameter")]
    public void OtherQuestionsForAKeyStayUnknown(string members, string reason, bool floatingPoint = false) // issue 117
    {
        var image = Compile(members, "using System.Collections.Generic; " + Types);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], floatingPoint: floatingPoint, texts: IrText.Number);
        Expect.Refused(reason, extraction.Unsupported ?? extraction.Uncovered);
    }

    [TestMethod]
    [DataRow("{ var alias = a; alias.Add(null); return a.Count; }", "::Add, which is not part of the assembly")]
    [DataRow("{ a.Clear(); return 0; }", "::Clear, which is not part of the assembly")]
    [DataRow("{ a[0] = null; return 0; }", "::set_Item, which is not part of the assembly")]
    [DataRow("=> System.Linq.Enumerable.SequenceEqual(a, b) ? 1 : 0;", "uses a generic method", DisplayName = "without a comparer Equals of the entries decides")]
    [DataRow("=> (int)System.Linq.Enumerable.LongCount(a);", "uses a generic method")]
    [DataRow("=> a.Capacity;", "::get_Capacity, which is not part of the assembly")]
    public void OtherMethodsOfListsStayUnknown(string body, string reason)
    {
        var image = Compile(Using + body);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Expect.Refused(reason, extraction.Uncovered ?? extraction.Unsupported);
    }

    [TestMethod]
    [DataRow("public static int M(int[] a) { var s = 0; for (var i = 0; i < a.Length; i++) s = unchecked(s + a[i]); return s; }", null)]
    [DataRow("static int S(int[] a) { var s = 0; for (var i = 0; i < a.Length; i++) s = unchecked(s + a[i]); return s; } public static int M(int[] a) => S(a);", "T::S contains a loop; loops are not covered without Spec.Decreases and Spec.Invariant in them")]
    [DataRow("public static int M(int[] a) => a.Length > 3 ? 1 : M(a);", "T::M calls T::M again before that ends; recursion is not covered")]
    public void OnlyTheMethodItselfMayLoopAndOnlyIfTheContractSaysWhatTheLoopKeeps(string members, string? reason)
    {
        var image = Compile(members);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], loops: true);
        Expect.Accepted(extraction.Unsupported);
        Assert.AreEqual(reason, extraction.Uncovered);
        Expect.Refused(reason ?? "T::M contains a loop; loops are not covered without Spec.Decreases and Spec.Invariant in them", ProgramExtractor.Extract(image, TestImage.Method(image), []).Uncovered);
    }

    private const string Counting = "static int S(int[] a, int x) { var n = 0; for (var i = 0; i < a.Length; i++) if (a[i] == x) n++; return n; } ";

    [TestMethod]
    [DataRow(Counting + "public static int M(int[] a) => S(a, 1);", false, "T::S contains a loop; loops are not covered without Spec.Decreases and Spec.Invariant in them")]
    [DataRow(Counting + "public static int M(int[] a) => S(a, 1);", true, null)]
    [DataRow(Counting + "public static int M(int[] a) { for (var i = 0; i < a.Length; i++) if (S(a, a[i]) > 1) return i; return 0; }", true, null)]
    [DataRow("static int S(int[] a) => a.Length > 3 ? 1 : S(a); public static int M(int[] a) => S(a);", true, "T::S calls T::S again before that ends; recursion is not covered")]
    public void CalledMethodsMayLoopOnlyIfTheOrderDoesNotMatter(string members, bool counts, string? reason)
    {
        var image = Compile(members);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], loops: true, counts: counts);
        Expect.Accepted(extraction.Unsupported);
        Assert.AreEqual(reason, extraction.Uncovered);
    }

    private static byte[] Tiny(params byte[] il) => [(byte)((il.Length << 2) | 2), .. il];

    private static byte[] Fat(byte flags, int size, params byte[] il)
    {
        var body = new byte[12 + il.Length];
        (body[0], body[1], body[2]) = (flags, 0x30, 3);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(4), size);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(8), 0x11000001);
        il.CopyTo(body, 12);
        return body;
    }

    // issue 351
    [TestMethod]
    [DataRow(0x22, "LdcR4", "ldc.r4", 4)]
    [DataRow(0x23, "LdcR8", "ldc.r8", 8)]
    public void FloatingLiteralsKeepWidthAndBits(int opcode, string operation, string name, int width)
    {
        byte[] bits = [1, 0, 0x80, 0xff, 0, 0, 0xf0, 0xff];
        var (code, reason) = ProgramDecoder.Decode(Tiny([0, (byte)opcode, .. bits[..width], 0x26, 0x2a]), false);
        Expect.Accepted(reason);
        var literal = code!.Instructions[1];
        Assert.AreEqual(operation, literal.Op.ToString());
        Assert.AreEqual(width == 4 ? 0xff800001UL : 0xfff00000ff800001UL, unchecked((ulong)literal.Operand));
        Assert.AreEqual(2 + width, literal.Next);
        Assert.AreEqual(CilOp.Pop, code.Instructions[2].Core);
        for (var n = 0; n < width; n++)
        {
            var damaged = ProgramDecoder.Decode(Tiny([0, (byte)opcode, .. bits[..n]]), false);
            Assert.IsNull(damaged.Code);
            Assert.AreEqual($"The operand of '{name}' at IL offset 1 is cut off.", damaged.Reason);
        }
    }

    // issue 351
    [TestMethod]
    [DataRow("1.5f", "22")]
    [DataRow("1.5d", "23")]
    public void FloatingLiteralsStayOutsideVerificationUntilStackSupport(string literal, string opcode)
    {
        var extraction = Extract($"public static int M(int i) => System.Math.Sign({literal}) + i;");
        Assert.IsNull(extraction.Image);
        Expect.Refused($"The opcode 0x{opcode} at IL offset 0 is outside the profile.", extraction.Unsupported);
    }

    // issue 351
    [TestMethod]
    public void FloatingStackOnlyComparesMatchingWidths()
    {
        static string? Invalid(params byte[] il)
        {
            var body = Tiny(il);
            var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [], ProgramKind.Int32, 0, [],
                body, ProgramDecoder.Decode(body, false).Code!, "T::M");
            return ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], [])).Invalid;
        }

        byte[] single = [0x22, 1, 0, 0, 0];
        byte[] wide = [0x23, 0, 0, 0, 0, 0, 0, 0, 0];
        foreach (var load in new[] { single, wide })
        {
            foreach (byte op in new byte[] { 1, 2, 3, 4, 5 })
            {
                Expect.Accepted(Invalid([.. load, 0x25, 0x65, 0xfe, op, 0x2a]));
            }

            for (byte op = 0x2e; op <= 0x37; op++)
            {
                Expect.Accepted(Invalid([.. load, 0x25, op, 2, 0x16, 0x2a, 0x17, 0x2a]));
            }

            Expect.Refused($"finds other values than it needs, or one of a type outside the profile (IL offset {load.Length + 1})", Invalid([.. load, 0x25, 0x58, 0x26, 0x16, 0x2a]));
            Expect.Refused($"finds other values than it needs, or one of a type outside the profile (IL offset {load.Length})", Invalid([.. load, 0x66, 0x26, 0x16, 0x2a]));
            Expect.Refused($"finds other values than it needs, or one of a type outside the profile (IL offset {load.Length + 1})", Invalid([.. load, 0x16, 0xfe, 1, 0x2a]));
            Expect.Refused($"finds other values than it needs, or one of a type outside the profile (IL offset {load.Length})", Invalid([.. load, 0x2a]));
        }

        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 14)", Invalid([.. single, .. wide, 0xfe, 1, 0x2a]));
    }

    // issue 351
    [TestMethod]
    [DataRow("Single", ".single")]
    [DataRow("Double", ".double")]
    public void FloatingSlotsPreserveWidthAcrossStores(string name, string lean)
    {
        Assert.IsTrue(Enum.TryParse<ProgramShape>(name, out var shape), name);
        var kind = new ProgramKind(shape);
        Assert.IsFalse(kind.IsInteger);
        Assert.AreEqual(lean, ProgramText.Kind(kind, ProgramText.Token));
        var other = new ProgramKind(Enum.Parse<ProgramShape>(name == "Single" ? "Double" : "Single"));

        string? Invalid(ProgramKind arg, ProgramKind local, ProgramKind field, ProgramKind result)
        {
            const int owner = 0x02000001;
            byte[] il = [0x03, 0x0a, 0x02, 0x06, 0x7d, 1, 0, 0, 4, 0x02, 0x7b, 1, 0, 0, 4, 0x2a];
            var body = Fat(0x13, il.Length, il);
            var method = new ProgramMethod(0x06000001, owner, true, false, [ProgramKind.Of(owner), arg], result,
                0x11000001, [local], body, ProgramDecoder.Decode(body, true).Code!, "T::M");
            var image = new ProgramImage(method.Token, [method], [], [new ProgramField(0x04000001, owner, field, "T::X")],
                [new ProgramClass(owner, [owner], true, "T")], [], []);
            return ProgramPaths.Analyze(image).Invalid;
        }

        Expect.Accepted(Invalid(kind, kind, kind, kind));
        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 1)", Invalid(other, kind, kind, kind));
        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 1)", Invalid(kind, other, kind, kind));
        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 4)", Invalid(kind, kind, other, kind));
        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 15)", Invalid(kind, kind, kind, other));
        Expect.Refused("finds other values than it needs, or one of a type outside the profile (IL offset 1)", Invalid(ProgramKind.Int32, kind, kind, kind));
    }

    [TestMethod]
    public void SwitchAndLocalsAreDecoded()
    {
        var (code, reason) = ProgramDecoder.Decode(Tiny(0x02, 0x45, 2, 0, 0, 0, 1, 0, 0, 0, 0xFE, 0xFF, 0xFF, 0xFF, 0x2A, 0x2A), false);
        Expect.Accepted(reason);
        CollectionAssert.AreEqual(new[] { 15, 12 }, code!.Instructions[1].Targets.ToArray());
        Assert.AreEqual(14, code.Instructions[1].Next);

        (code, reason) = ProgramDecoder.Decode(Fat(0x13, 4, 0x02, 0x13, 0x05, 0x2A), true);
        Expect.Accepted(reason);
        Assert.AreEqual(3, code!.MaxStack);
        Assert.AreEqual((ProgramOp.Stloc, 5L), (code.Instructions[1].Op, code.Instructions[1].Operand));
        Assert.AreEqual(0x11000001, ProgramDecoder.LocalsToken(Fat(0x13, 1, 0x2A)));
        Assert.AreEqual(0, ProgramDecoder.LocalsToken(Tiny(0x2A)));
    }

    [TestMethod]
    public void DamagedBodiesAreRefusedWithTheReason()
    {
        void Refused(string reason, byte[] body, bool locals = false)
        {
            var (code, actual) = ProgramDecoder.Decode(body, locals);
            Assert.IsNull(code);
            StringAssert.Contains(actual, reason);
        }

        Refused("is empty", []);
        Refused("names 3 bytes of code, the body has 1", [(3 << 2) | 2, 0x2A]);
        Refused("neither tiny nor a fat one", [0x00, 0x2A]);
        Refused("neither tiny nor a fat one", [0x13, 0x30, 0x2A]);
        Refused("cut off", Fat(0x1B, 1, 0x2A));
        Refused("cut off", Fat(0x1B, 1, 0x2A, 0, 0));
        Refused("other sections", Fat(0x1B, 1, 0x2A, 0, 0, 0, 0x02, 4, 0, 0));
        Refused("cut off", Fat(0x1B, 1, 0x2A, 0, 0, 0, 0x01, 8, 0, 0, 2, 0, 0, 0));
        Refused("a catch and a finally are in it, a fault block is not", Fat(0x1B, 1, 0x2A, 0, 0, 0, 0x01, 16, 0, 0, 4, 0, 0, 0, 1, 2, 0, 1, 0, 0, 0, 0));
        Refused("has a catch without a type; the runtime does not run such a method", Fat(0x1B, 1, 0x2A, 0, 0, 0, 0x01, 16, 0, 0, 0, 0, 0, 0, 1, 2, 0, 1, 0, 0, 0, 0));
        Refused("flag that ECMA-335 does not know", Fat(0x17, 1, 0x2A));
        Refused("SkipLocalsInit", Fat(0x03, 1, 0x2A), locals: true);
        Expect.Accepted(ProgramDecoder.Decode(Fat(0x03, 1, 0x2A), false).Reason, "Without local variables there is nothing to initialize.");
        Refused("names 2 bytes of code, the body has 1", Fat(0x13, 2, 0x2A));
        Refused("opcode 0x8C at IL offset 1", Tiny(0x02, 0x8C, 0, 0, 0, 0));
        Refused("opcode 0xFE1C at IL offset 0", Tiny(0xFE, 0x1C));
        Refused("operand of 'initobj' at IL offset 0 is cut off", Tiny(0xFE, 0x15));
        Refused("operand of 'call' at IL offset 0 is cut off", Tiny(0x28, 0, 0));
        Refused("operand of 'switch' at IL offset 0 is cut off", Tiny(0x45, 0xFF, 0xFF, 0xFF, 0xFF));
        Refused("operand of 'switch' at IL offset 0 is cut off", Tiny(0x45, 1));
        Refused("jumps before the start", Tiny(0x2B, 0x80));
        Refused("jumps before the start", Tiny(0x02, 0x45, 1, 0, 0, 0, 0, 0, 0, 0x80, 0x2A));
    }

    /// <summary>Damaged bodies that decode are refused by the check of the stack, as <c>Program.valid</c> in Lean does.</summary>
    [TestMethod]
    [DataRow("the stack is deeper than the method header allows", new byte[] { 0x16, 0x16, 0x16, 0x16, 0x16, 0x16, 0x16, 0x16, 0x16, 0x2A })]
    [DataRow("no instruction starts here (IL offset 3)", new byte[] { 0x2B, 0x01, 0x2A })]
    [DataRow("no instruction starts here (IL offset 1)", new byte[] { 0x16 }, DisplayName = "end without ret")]
    [DataRow("finds other values than it needs", new byte[] { 0x65, 0x2A }, DisplayName = "empty stack")]
    [DataRow("finds other values than it needs", new byte[] { 0x14, 0x2A }, DisplayName = "null as an integer")]
    [DataRow("finds other values than it needs", new byte[] { 0x07, 0x2A }, DisplayName = "local variable that does not exist")]
    [DataRow("paths meet here with different values on the stack (IL offset 4)", new byte[] { 0x02, 0x2C, 0x01, 0x16, 0x2B, 0xFE })]
    public void StackThatDoesNotFitIsRefused(string reason, byte[] il)
    {
        var body = Tiny(il);
        var code = ProgramDecoder.Decode(body, false).Code!;
        var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [ProgramKind.Int32], ProgramKind.Int32, 0, [], body, code, "T::M");
        Expect.Refused(reason, ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], [])).Invalid);
    }

    /// <summary>Every instruction that takes values is refused on an empty stack, and every operation on two values for two different ones.</summary>
    [TestMethod]
    public void InstructionWithoutItsOperandsIsRefused()
    {
        byte[] token = [1, 0, 0, 0x0A];
        byte[][] alone =
        [
            [0x25], [0x26], [0x65], [0x69], [0x6A], [0xB7], [0x7A], [0x10, 0], [0x13, 0], [0x2C, 0], [0x2D, 0], [0x2E, 0], [0x2F, 0], [0x34, 0], [0x45, 0, 0, 0, 0],
            [0xFE, 0x01], [0xFE, 0x02], [0xFE, 0x03], [0xFE, 0x05], [0x58], [0x8E], [0x94], [0x96], [0x9A], [0x7B, .. token], [0x7D, .. token], [0x80, .. token], [0x28, .. token], [0x6F, .. token], [0x73, .. token],
        ];
        byte[] mixed = [0x16, 0x16, 0x6A];
        byte[] nulls = [0x14, 0x14];
        var cases = alone
            .Concat(new byte[][] { [0x58], [0xFE, 0x01], [0xFE, 0x02], [0xFE, 0x03], [0x2E, 0], [0x2F, 0], [0x34, 0], [0x8E], [0x94] }.Select(i => (byte[])[.. mixed, .. i]))
            .Concat(new byte[][] { [0x58], [0xFE, 0x02], [0xFE, 0x05], [0x2F, 0], [0x34, 0], [0x94] }.Select(i => (byte[])[.. nulls, .. i]))
            // The length is a native integer: it is converted before anything else reads it.
            .Concat(new byte[][] { [0x2C, 0], [0x2D, 0], [0x65], [0x6A] }.Select(i => (byte[])[0x14, 0x8E, .. i]));
        foreach (var il in cases)
        {
            StackThatDoesNotFitIsRefused("finds other values than it needs", [.. il, 0x2A]);
        }
    }

    /* Nullable (ADR-20) */

    [TestMethod]
    [DataRow("public static int M(int? a) => a.HasValue ? a.Value : 0;", "get_HasValue", "get_Value")]
    [DataRow("public static int M(int? a) => a ?? 5;", "GetValueOrDefault")]
    [DataRow("public static long M(long? a) => a ?? 5L;", "GetValueOrDefault", DisplayName = "constant that is widened")]
    [DataRow("public static bool M(bool? a) => a.GetValueOrDefault();", "GetValueOrDefault")]
    [DataRow("public static int? M(int a) => a;", ".ctor")]
    [DataRow("public static int M(int a) { int? x = a; if (a > 3) x = null; return x.Value; }", ".ctor", "get_Value", DisplayName = "local variable set in place and emptied")]
    [DataRow("public static byte? M(DayOfWeek a, byte? b) => b;", DisplayName = "only passed on")]
    // issue 233
    [DataRow("public static int M(int? a, int b) => a ?? b;", "GetValueOrDefault", DisplayName = "a parameter where there is no value")]
    [DataRow("public static int M(int? a, int b) { var c = b * 2; if (c > 9) c = 9; return (a ?? c) + c; }", "GetValueOrDefault", DisplayName = "a local variable where there is no value")]
    [DataRow("class Kept { public int? N; } static int M(Kept k, int b) => k.N ?? b;", "GetValueOrDefault", DisplayName = "a parameter where the field has no value")]
    [DataRow("public static int M(int? a, int b) => a.GetValueOrDefault(b);", "GetValueOrDefault", DisplayName = "the call written out")]
    public void MethodsOfNullableAreDescribed(string members, params string[] expected)
    {
        var foreign = new Dictionary<string, ProgramKind> { ["System.DayOfWeek"] = ProgramKind.Int32 };
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile(members, optimization: optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], foreign);
            var program = Expect.Image(extraction);
            var described = program.Methods.Where(m => program.Optionals.Contains(m.Owner)).ToList();
            CollectionAssert.IsSubsetOf(expected, described.Select(m => m.Name[(m.Name.LastIndexOf(':') + 1)..]).ToList());
            Assert.IsNotEmpty(program.Optionals);
            Assert.DoesNotContain(i => ProgramAddresses.IsAddress(i.Op), program.Methods.SelectMany(m => m.Code.Instructions), "No address is left.");
            StringAssert.Contains(ProgramText.Section(extraction, "M"), "  optionals := [0x7E0000");
        }
    }

    [TestMethod]
    public void FieldOfNullableIsResetInPlaceAndNamedByTheContract()
    {
        const string types = Types + "public class Slot { public int? N; public DayOfWeek? D; }";
        var image = Compile("public static void M(Slot s) { s.N = null; }", types);
        var value = new FieldName("System.Nullable`1<System.Int32>", "value");
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [new FieldName("Slot", "N"), value]);

        Expect.Accepted(extraction.Unsupported);
        var type = extraction.Image!.Classes.Single(c => ProgramOptional.IsClass(c.Token));
        Assert.AreEqual("System.Nullable`1<System.Int32>", type.Name);
        Assert.AreEqual(ProgramOptional.Field(type.Token).Token, extraction.Named[value]);
        var code = extraction.Image.Methods[0].Code.Instructions;
        CollectionAssert.AreEqual(new[] { ProgramOp.Core, ProgramOp.Core, ProgramOp.Ldnull, ProgramOp.Stfld, ProgramOp.Core }, code.Select(i => i.Op).ToArray());
        CollectionAssert.AreEqual(code.Skip(1).Select(i => i.Offset).ToArray(), code.SkipLast(1).Select(i => i.Next).ToArray(), "Every instruction follows the one before.");
        Assert.IsNull(ProgramOptional.Named("System.Nullable`1<System.Double>"));
    }

    [TestMethod]
    [DataRow("public static bool M(double? a) => a.HasValue;", "uses the address of a variable or a field", DisplayName = "value outside the profile")]
    [DataRow("public static string M(int? a) => a.ToString();", "through its type (constrained.", DisplayName = "another method")]
    [DataRow("static int S(ref int a) => a; public static int M(int a) => S(ref a);", "uses the address of a variable or a field (IL offset 0)", DisplayName = "reference to a parameter")]
    [DataRow("public static object M(int? a) => a;", "opcode 0x8C", DisplayName = "boxed")]
    [DataRow("public static int M(int? a, int b) => a.GetValueOrDefault(b + 1);", "uses the address of a variable or a field (IL offset 0)", DisplayName = "a calculation as the argument")]
    [DataRow("public static TimeSpan M() { TimeSpan t = default; return t; }", "finds other values than it needs, or one of a type outside the profile (IL offset 2)", DisplayName = "initobj of another struct")]
    [DataRow("public static void M(ref int? a) { a = null; }", "uses the address of a variable or a field (IL offset 1)", DisplayName = "initobj behind something else than an address")]
    public void OtherUsesOfAddressesAreRefused(string members, string reason)
    {
        var extraction = Extract(members);
        Assert.IsNull(extraction.Image);
        Expect.Refused(reason.Replace("a field (IL", "a field for something else than reading a struct of the assembly or a Nullable<T> of an integer type, bool or an enum, asking a BigInteger for IsZero or IsOne, or making a decimal (IL", StringComparison.Ordinal), extraction.Unsupported);
    }

    /// <summary>In the model a Nullable is a reference; valid code never uses it as one. Lean refuses the same (ConformanceExamples.lean).</summary>
    [TestMethod]
    [DataRow(new byte[] { 0x02, 0x2D, 0x00, 0x16, 0x2A }, DisplayName = "brtrue")]
    [DataRow(new byte[] { 0x02, 0x02, 0xFE, 0x01, 0x2A }, DisplayName = "ceq")]
    [DataRow(new byte[] { 0x02, 0x14, 0xFE, 0x03, 0x2A }, DisplayName = "cgt.un with null")]
    [DataRow(new byte[] { 0x02, 0x7A }, DisplayName = "throw")]
    public void NullableIsNoReferenceForTheCheckOfTheStack(byte[] il)
    {
        var type = ProgramOptional.Class(ProgramShape.Int32);
        ProgramAnalysis Analyze(int owner)
        {
            var body = Tiny(il);
            var method = new ProgramMethod(0x06000001, owner, true, false, [ProgramKind.Of(type)], ProgramKind.Int32, 0, [], body, ProgramDecoder.Decode(body, false).Code!, "T::M");
            return ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], []));
        }

        Expect.Refused("finds other values than it needs", Analyze(0x02000002).Invalid);
        Expect.Accepted(Analyze(type).Invalid, "The described methods themselves look into it.");
    }

    /* Structs of the assembly (ADR-23) */

    private const string StructTypes = Types + """
        public readonly struct Pair { public Pair(int a, long b) { A = a; B = b; } public int A { get; } public long B { get; } public int Plus(Pair other) => A + other.A; public Pair Swap() => new Pair((int)B, A); }
        public struct Loose { public int A; public int? N; public void Reset() { A = 0; } public void Nothing() { } public int Set() { A = 1; return A; } public Loose Self() => this; }
        public class Holder { public Pair P; public Pair[] All; }
        public struct Generic1<X> { public int A; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct Union { [System.Runtime.InteropServices.FieldOffset(0)] public int A; }
        [System.Runtime.InteropServices.ExtendedLayout(System.Runtime.InteropServices.ExtendedLayoutKind.CUnion)] public struct CUnion { public int A; public int B; }
        [System.Runtime.InteropServices.ExtendedLayout(System.Runtime.InteropServices.ExtendedLayoutKind.CStruct)] public struct CStruct { public int A; public int B; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public struct InOrder { public int A; public int B; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)] public struct AnyOrder { public int A; public int B; }
        public struct Counted { public static int Made; public int A; static Counted() { Made = 1; } }
        """;

    [TestMethod]
    [DataRow("public static int M(Pair p) => p.A;", 1)]
    [DataRow("public static int M(Pair p, Pair q) => p.Plus(q.Swap());", 5, DisplayName = "a method called on the result of another")]
    [DataRow("public static Pair M(int a) => new Pair(a, 1L);", 1)]
    [DataRow("public static Pair M(int a) { var p = new Pair(a, 1L); var q = new Pair(p.A, p.B); return a > 0 ? p : q; }", 3, DisplayName = "made in place from another")]
    [DataRow("public static int M(Pair p, bool b) { Pair q = default; if (b) q = p; return q.A; }", 2, DisplayName = "initobj")]
    [DataRow("public static int M(Loose l) => l.A + (l.N ?? 3);", 0, DisplayName = "fields that are not readonly, and a Nullable in one")]
    [DataRow("public static bool M(Pair p, Cell c) => c == null;", 0, DisplayName = "only passed")]
    [DataRow("public static int M(InOrder s) => s.B;", 0, DisplayName = "sequential layout")]
    [DataRow("public static int M(AnyOrder s) => s.B;", 0, DisplayName = "automatic layout")]
    public void StructOfTheAssemblyIsAValue(string members, int called)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile(members, StructTypes, optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
            var program = Expect.Covered(extraction);
            var type = program.Classes.Single(c => c.IsStruct);
            CollectionAssert.AreEqual(new[] { type.Token }, program.Structs.ToArray());
            Assert.AreEqual(called, program.Methods.Count(m => m.Owner == type.Token));
            Assert.DoesNotContain(i => ProgramAddresses.IsAddress(i.Op), program.Methods.SelectMany(m => m.Code.Instructions), "No address is left.");
            StringAssert.Contains(ProgramText.Section(extraction, "M"), $"  structs := [{new TokenLabels(program).Text(type.Token)}]\n");
        }

        Assert.IsEmpty(Program("public static int M(Cell c) => c.A;").Structs, "Neighbouring case: a class.");
    }

    [TestMethod]
    [DataRow("public static int M(Loose l) { l.A = 1; return l.A; }", "The method T::M has an invalid path: the instruction finds other values than it needs, or one of a type outside the profile (IL offset 3)", DisplayName = "written by the method")]
    [DataRow("public static int M(Loose l) => l.Set();", "Loose::Set has an invalid path", DisplayName = "written by its own method")]
    [DataRow("public static int M(Loose l) { l.Reset(); return l.A; }", "Loose::Reset returns nothing; such a method of a struct is outside the profile.")]
    [DataRow("public static int M(Loose l) { l.Nothing(); return l.A; }", "Loose::Nothing returns nothing")]
    [DataRow("public static Loose M(Loose l) => l.Self();", "opcode 0x71", DisplayName = "copied through its address")]
    [DataRow("public static int M(Holder h) => h.P.A;", "uses the address of a variable or a field", DisplayName = "in a field")]
    [DataRow("public static Pair M(Holder h) => h.P;", "one of a type outside the profile", DisplayName = "in a field, taken whole")]
    [DataRow("public static Pair M(Holder h) => h.All[0];", "opcode 0xA3", DisplayName = "in an array")]
    [DataRow("public static object M(Pair p) => p;", "opcode 0x8C", DisplayName = "boxed")]
    [DataRow("static int S(ref Pair p) => p.A; public static int M(Pair p) => S(ref p);", "finds other values than it needs, or one of a type outside the profile (IL offset 2)", DisplayName = "passed by reference")]
    [DataRow("public static int M(Generic1<int> g) => g.A;", "uses a field of a generic type", DisplayName = "generic")]
    [DataRow("public static int M(Union u) => u.A;", "Union is not an ordinary class", DisplayName = "explicit layout")]
    [DataRow("public static int M(CUnion u) => u.B;", "CUnion is not an ordinary class", DisplayName = "extended layout, fields that share their bytes")]
    [DataRow("public static int M(CStruct u) => u.B;", "CStruct is not an ordinary class", DisplayName = "extended layout, fields one after the other")]
    [DataRow("public static int M(Counted c) => c.A;", "Counted is not an ordinary class", DisplayName = "static constructor")]
    [DataRow("public static int M(Pair p, Pair q) => p.Plus(p = q);", "finds other values than it needs, or one of a type outside the profile (IL offset 4)", DisplayName = "stored while its address is in use")]
    public void StructOutsideTheModelIsRefused(string members, string reason)
    {
        var image = Compile(members, StructTypes);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Assert.IsNull(extraction.Image);
        Expect.Refused(reason, extraction.Unsupported);
    }

    /// <summary>The runtime starts a local variable with zeros; in the model there would be none. C# does not compile such code.</summary>
    [TestMethod]
    [DataRow(true, new byte[] { 0x06, 0x26, 0x02, 0x2A }, DisplayName = "never set")]
    [DataRow(true, new byte[] { 0x02, 0x2D, 0x02, 0x03, 0x0A, 0x06, 0x26, 0x02, 0x2A }, DisplayName = "set on one path")]
    [DataRow(false, new byte[] { 0x03, 0x0A, 0x06, 0x26, 0x02, 0x2A }, DisplayName = "set")]
    [DataRow(false, new byte[] { 0x02, 0x2D, 0x04, 0x03, 0x0A, 0x2B, 0x02, 0x03, 0x0A, 0x06, 0x26, 0x02, 0x2A }, DisplayName = "set on both paths")]
    public void StructInALocalVariableIsSetBeforeItIsRead(bool refused, byte[] il)
    {
        const int type = 0x02000003;
        var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [ProgramKind.Int32, ProgramKind.Of(type)], ProgramKind.Int32, 0x11000001, [ProgramKind.Of(type)],
            Tiny(il), ProgramDecoder.Decode(Tiny(il), false).Code!, "T::M");
        var analysis = ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [new ProgramClass(type, [type], true, "S") { IsStruct = true }], [], []));
        Assert.AreEqual(refused, analysis.Invalid?.Contains("reads a struct in a local variable that it has not set on every path", StringComparison.Ordinal) ?? false, analysis.Invalid);
        Assert.AreEqual(refused, analysis.Invalid is not null);
    }

    /// <summary>C# asks for a store before every read, except for a struct without fields, or with only such structs in it: all of its fields are set.</summary>
    [TestMethod]
    [DataRow("public static int M() { Nil n; return n.Seven(); }", "The method T::M reads a struct in a local variable that it has not set on every path (IL offset 0).", DisplayName = "not set")]
    [DataRow("public static int M() { Nil n = default; return n.Seven(); }", null, DisplayName = "set")]
    public void StructWithoutFieldsIsSetBeforeItIsReadAsWell(string method, string? reason)
        => Assert.AreEqual(reason, TestAssemblies.Refusal(Compile(method, "public readonly struct Nil { public int Seven() => 7; }"), []));

    /* A constructor in place that throws (issue 140) */

    private const string Halves = StructTypes + "public readonly struct Half { public readonly int A; public readonly int B; public Half(int a) { A = 1; B = checked(a + a); } }";

    /// <summary>
    /// IL writes the fields one after the other into the variable. If the constructor throws, the first of them stands there, and the model said that the old value does: a rule that says so was proven.
    /// C# does not write such code. Here another variable is put in the place of the one in the <c>try</c> or in that of the one behind it.
    /// </summary>
    [TestMethod]
    [DataRow("public static int M(int a) { Half t = default; try { var s = new Half(a); return s.A + s.B; } catch (OverflowException) { return t.A; } }", "1201>1200 077B>067B", "a local variable that it has not set on every path", 33, DisplayName = "set before and read in the handler")]
    [DataRow("public static int M(int a) { Half t = default; try { var s = new Half(a); return s.A + s.B; } catch (OverflowException) { return t.A; } }", "067B>077B", "a local variable that it has not set on every path", 33, DisplayName = "not set before")]
    [DataRow("public static int M(int a) { var n = 0; Half t = default; try { var s = new Half(a); n = s.A + s.B; } catch (OverflowException) { } return n + t.A; }", "1202>1201 087B>077B", "a local variable that it has not set on every path", 38, DisplayName = "read behind the handler")]
    [DataRow("public static int M(int a) { var n = 0; Half t = default; try { var s = new Half(a); n = s.A + s.B; } finally { n += t.A; } return n; }", "1202>1201 087B>077B", "a local variable that it has not set on every path", 35, DisplayName = "read in a finally")]
    [DataRow("public static int M(Half p, int a) { try { var s = new Half(a); return s.A + s.B; } catch (OverflowException) { return p.A; } }", "1200>0F00 067B>027B", "a parameter that a constructor may have left half written", 25, DisplayName = "a parameter")]
    public void VariableAConstructorHasLeftHalfWrittenIsNotRead(string method, string changes, string what, int offset)
    {
        var image = Compile(method, Halves);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        foreach (var change in changes.Split(' '))
        {
            image = TestAssemblies.WithCode(image, TestImage.Method(image), change[..4], change[5..]);
        }

        Assert.AreEqual($"The method T::M reads a struct in {what} (IL offset {offset}).", TestAssemblies.Refusal(image, []));
    }

    /// <summary>C# writes in place in a <c>try</c> only where nobody can see the variable after an exception; otherwise it makes the value and stores it.</summary>
    [TestMethod]
    [DataRow("(int a) { try { var s = new Half(a); return s.A; } catch (OverflowException) { return -1; } }", false, true, DisplayName = "declared in the try")]
    [DataRow("(int a) { try { var s = new Half(a); return s.A + s.B; } catch (OverflowException) { return -1; } }", true, true, DisplayName = "declared in the try and read twice")]
    [DataRow("(int a) { Half s = default; try { s = new Half(a); return s.A; } catch (OverflowException) { return s.A; } }", false, false, DisplayName = "set before and read in the handler")]
    [DataRow("(int a) { Half s; try { s = new Half(a); } catch (OverflowException) { return -1; } return s.A + s.B; }", false, false, DisplayName = "read behind the try")]
    [DataRow("(int a, Half s) { try { s = new Half(a); return s.A + s.B; } catch (OverflowException) { return s.A; } }", false, false, DisplayName = "a parameter")]
    [DataRow("(int a, Half s) { s = new Half(s.A + a); return s.A + s.B; }", true, true, DisplayName = "a parameter without a try, made from its old value")]
    public void ConstructorInPlaceIsAcceptedWhereNobodyReadsTheRest(string method, bool release, bool debug)
    {
        foreach (var (optimization, inPlace) in new[] { (OptimizationLevel.Release, release), (OptimizationLevel.Debug, debug) })
        {
            var image = Compile("public static int M" + method, Halves, optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
            Expect.Covered(extraction);
            Assert.AreEqual(inPlace, extraction.Image!.Methods[0].Code.Instructions.Any(i => i.Op == ProgramOp.Unset), optimization.ToString());
        }
    }

    /// <summary>The arguments lie on the stack when the variable loses its value. The four instructions stand in the five bytes of the call.</summary>
    [TestMethod]
    [DataRow((byte)0x12, ProgramOp.Stloc, 6L, DisplayName = "a local variable")]
    [DataRow((byte)0x0F, ProgramOp.Starg, 7L, DisplayName = "a parameter")]
    public void ConstructorInPlaceTakesTheOldValueFirst(byte address, ProgramOp store, long variable)
    {
        var structs = new ProgramAddresses.Structs(new HashSet<int> { 9 }, new HashSet<int>(), new HashSet<int> { 5 }, [.. Enumerable.Repeat(ProgramKind.Of(9), 4)], [.. Enumerable.Repeat(ProgramKind.Of(9), 4)]);
        var (code, left) = ProgramAddresses.Resolve(ProgramDecoder.Decode(Tiny([address, 3, 0x03, 0x28, 5, 0, 0, 0, 0x2A]), false).Code!, new HashSet<int>(), new HashSet<int>(), structs);
        Assert.IsNull(left);
        CollectionAssert.AreEqual(
            new[] { (0, ProgramOp.Ldnull, ProgramAddresses.Target, 2), (2, ProgramOp.Core, 1L, 3), (3, ProgramOp.Unset, variable, 4), (4, ProgramOp.Newobj, 5L, 5), (5, store, 3L, 6), (6, ProgramOp.Core, ProgramAddresses.Target, 8), (8, ProgramOp.Core, 0L, 9) },
            code.Instructions.Select(i => (i.Offset, i.Op, i.Operand, i.Next)).ToArray());
    }

    [TestMethod]
    public void AddressIsReplacedOnlyWhereItsUseFollowsAtOnce()
    {
        const int reader = 1, constructor = 2, orElse = 3;
        static byte[] Call(int token) => [0x28, (byte)token, 0, 0, 0];
        static (ProgramCode Code, ProgramInstruction? Left) Resolve(params byte[] il) => ProgramAddresses.Resolve(ProgramDecoder.Decode(Tiny(il), false).Code!, new HashSet<int> { reader, orElse }, new HashSet<int> { constructor }, defaults: new HashSet<int> { orElse });
        void Left(ProgramOp op, params byte[] il) => Assert.AreEqual(op, Resolve(il).Left?.Op);

        Assert.IsNull(Resolve([0x0F, 0, .. Call(reader), 0x2A]).Left);
        Assert.IsNull(Resolve([0x0F, 0, 0x1B, 0x6A, .. Call(reader), 0x2A]).Left);
        Left(ProgramOp.Ldarga, [0x0F, 0, 0x00, .. Call(reader), 0x2A]);
        Left(ProgramOp.Ldarga, [0x0F, 0, 0x2B, 0x00, .. Call(reader), 0x2A]);
        Left(ProgramOp.Ldarga, [0x0F, 0]);
        // One load of a variable, and the call of a method with one argument (issue 233).
        foreach (var load in new byte[] { 0x03, 0x06 })
        {
            Assert.IsNull(Resolve([0x0F, 0, load, .. Call(orElse), 0x2A]).Left);
            Left(ProgramOp.Ldarga, [0x0F, 0, load, .. Call(reader), 0x2A]);
            Left(ProgramOp.Ldarga, [0x0F, 0, load, load, .. Call(orElse), 0x2A]);
            Left(ProgramOp.Ldarga, [0x0F, 0, 0x1B, load, .. Call(orElse), 0x2A]);
            Left(ProgramOp.Ldarga, [0x0F, 0, load]);
            Left(ProgramOp.Ldarga, [0x0F, 0, load, .. Call(orElse), 0x2B, 0xF8]);
            Left(ProgramOp.Ldarga, [0x0F, 0, load, .. Call(orElse), 0x2B, 0xF9]);
            Assert.IsNull(Resolve([0x0F, 0, load, .. Call(orElse), 0x2B, 0xF6]).Left);
        }

        Left(ProgramOp.Call, [0x02, .. Call(reader), 0x2A]);
        Assert.IsNull(Resolve([0x12, 0, 0x03, .. Call(constructor), 0x2A]).Left);
        Left(ProgramOp.Call, [0x02, 0x03, .. Call(constructor), 0x2A]);
        Left(ProgramOp.Ldloca, [0x12, 0, 0x03, 0x2B, 0x00, .. Call(constructor), 0x2A]);
        Left(ProgramOp.Ldloca, [0x12, 0, 0x2A]);
        Assert.IsNull(Resolve(0x0F, 0, 0xFE, 0x15, 0, 0, 0, 0, 0x2A).Left);
        Assert.AreEqual(ProgramOp.Starg, Resolve(0x0F, 0, 0xFE, 0x15, 0, 0, 0, 0, 0x2A).Code.Instructions[1].Op);
        Left(ProgramOp.Initobj, 0x02, 0xFE, 0x15, 0, 0, 0, 0, 0x2A);
        Left(ProgramOp.Ldarga, 0x0F, 0, 0x2B, 0x00, 0xFE, 0x15, 0, 0, 0, 0, 0x2A);
    }

    /* Strings (ADR-21) */

    private static ProgramExtraction Texts(string members, string types = Types, Func<string, BigInteger>? number = null)
    {
        var image = Compile(members, types);
        return ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: number ?? IrText.Number);
    }

    /// <summary>A comparison of two strings adds its paths once (ADR-38), so what stands before or behind it does not matter. An own comparison that returns a number multiplies them.</summary>
    [TestMethod]
    [DataRow("a.A == b.A && a.B == b.B && a.C == b.C && a.N == b.N && a.M == b.M && a.K == b.K", null, DisplayName = "three strings and three numbers")]
    [DataRow("a.N == b.N && a.M == b.M && a.K == b.K && a.A == b.A && a.B == b.B && a.C == b.C", null, DisplayName = "three numbers and three strings")]
    [DataRow("a.A == b.A && a.B == b.B && a.C == b.C && a.D == b.D && a.E == b.E && a.F == b.F", null, DisplayName = "six strings")]
    [DataRow("Order(a.A, b.A) + Order(a.B, b.B) == 0", null, DisplayName = "two strings compared by a method that returns a number")]
    [DataRow("Order(a.A, b.A) + Order(a.B, b.B) + Order(a.C, b.C) + Order(a.D, b.D) == 0", "the method has more than 512 paths", DisplayName = "four strings compared by a method that returns a number")]
    public void SeveralStringsOfTwoObjectsAreCoveredUpToTheNumberOfPaths(string comparison, string? reason)
    {
        var extraction = Texts("public class P { public string? A, B, C, D, E, F; public int N, M, K; } static int Order(string? x, string? y) => x == y ? 0 : 1; " +
            "public static bool M(P a, P? b) => b != null && " + comparison + ";");

        Expect.Accepted(extraction.Unsupported);
        Assert.IsNotNull(extraction.Image, "The search for counterexamples needs it.");
        Assert.AreEqual(reason, extraction.Uncovered);
    }

    [TestMethod]
    [DataRow("public static bool M(string a) => a == \"x\";", "op_Equality")]
    [DataRow("public static bool M(string a, string b) => a != b;", "op_Inequality")]
    [DataRow("public static bool M(string a, string b) => string.Equals(a, b);", "Equals")]
    [DataRow("public static bool M(string a, string b) => a.Equals(b);", "Equals")]
    [DataRow("public static bool M(string a, string b) => string.Equals(a, b, System.StringComparison.Ordinal);", "Equals")]
    [DataRow("public static bool M(string a, string b) => a.Equals(b, System.StringComparison.Ordinal);", "Equals")]
    [DataRow("public static bool M(string a) => string.IsNullOrEmpty(a);", "IsNullOrEmpty")]
    [DataRow("public static bool M(string a) => a is \"\";", "op_Equality")]
    [DataRow("public static bool M(string a) => a.Length == 3;", "get_Length")]
    [DataRow("public static bool M(string a) => a[2] == 'x';", "get_Chars")]
    [DataRow("public static bool M(string a) => a.StartsWith(\"xy\", System.StringComparison.Ordinal);", "StartsWith")] // issue 116
    [DataRow("public static int M(string a) => a switch { \"x\" => 1, \"\" => 2, _ => 3 };", "get_Length", DisplayName = "a switch with the empty string asks for the length")]
    [DataRow("static string N; public static string M(string a) => a;", null, DisplayName = "only passed on")]
    [DataRow("static string N(int a) { if (a > 1) return \"x\"; return null; } public static bool M(int a) => N(a) == null;", null, DisplayName = "made in the method")]
    [DataRow("public static bool M(string a) => a == null;", null, DisplayName = "compared with null")]
    [DataRow("public static bool M(string a) => a != null;", null, DisplayName = "compared with null, the other way round")]
    public void StringsAreDescribed(string members, string? method)
    {
        var extraction = Texts(members);
        Expect.Accepted(extraction.Unsupported);
        Assert.IsTrue(extraction.Image!.HasTexts);
        Assert.AreEqual(method is not null, extraction.Image.Methods.Any(m => m.Name == "System.String::" + method));
        StringAssert.Contains(ProgramText.Section(extraction, "M"), "  text := some 0x7B000001\n");
    }

    [TestMethod]
    public void LiteralIsAMethodThatMakesItsNumber()
    {
        var image = Texts("public static bool M(string a) => a == \"high\" || a == \"low\";").Image!;
        CollectionAssert.IsSubsetOf(new[] { "high", "low" }, image.Texts.Values.ToList());
        var literals = image.Methods.Where(m => m.Token >> 24 == 0x70).ToList();
        string Constant(ProgramInstruction call) => image.Externals.Single(e => e.Kind == ExternalKind.TextNumber && call.Op == ProgramOp.Call && e.Token == call.Operand).Operation!;
        CollectionAssert.AreEquivalent(new[] { "high", "low" }.Select(t => $".const {IrText.Number(t)}").ToArray(), literals.Select(l => Constant(l.Code.Instructions[0])).ToArray());
        CollectionAssert.AreEquivalent(new long[] { 4, 3 }, literals.Select(l => l.Code.Instructions[1].Operand).ToArray(), "The length is known, too.");
        Assert.DoesNotContain(i => image.Texts.ContainsKey((int)i.Operand), image.Methods.SelectMany(m => m.Code.Instructions).Where(i => i.Op == ProgramOp.Ldstr));
        Expect.Refused("have the same number", Texts("public static bool M(string a) => a == \"high\" || a == \"low\";", number: _ => 1).Unsupported);
    }

    /* Tokens of the model (ADR-29) */

    private const string LiteralFirst = "if (code == \"free\") return default; return new Price(cents);";
    private const string DefaultFirst = "Price price = default; if (code == \"free\") price = new Price(cents); return price;";

    /// <summary>A class for every row in front of the struct. Row 1 is always the module.</summary>
    private static string Before(int types) => string.Concat(Enumerable.Range(0, types).Select(i => $"public class Before{i} {{ }} ")) + "public readonly struct Price { public readonly int Cents; public Price(int cents) { Cents = cents; } }";

    /// <summary>The zeros of a struct have the row of its type in their token. The constructor of a string had the token of row 3, so a literal and <c>default</c> of the second type excluded each other (issue 229).</summary>
    [TestMethod]
    public void StructOfZerosAndLiteralGoTogetherInEveryRowAndOrder()
    {
        foreach (var body in new[] { LiteralFirst, DefaultFirst })
        {
            for (var before = 0; before < 5; before++)
            {
                var extraction = Texts($"public static Price M(string code, int cents) {{ {body} }}", Before(before));
                Expect.Accepted(extraction.Unsupported, $"{before} types before the struct: {body}");
                var names = extraction.Image!.Methods.ToDictionary(m => m.Token, m => m.Name);
                Assert.AreEqual("Price::initobj", names[ProgramStruct.Zero(0x02000002 + before)]);
                Assert.AreEqual("System.String::.ctor", names[ProgramStrings.Made.Token]);
            }
        }
    }

    [TestMethod]
    public void NoTokenOfTheModelStandsForTwoThings()
    {
        const string members = "public static Price M(string code, int? cents) { if (code == \"free\" || code[1] == 'x') return default; return new Price(cents.Value); }";
        for (var before = 0; before < 5; before++)
        {
            var extraction = Texts(members, Before(before));
            Expect.Accepted(extraction.Unsupported);
            var image = extraction.Image!;
            var made = image.Methods.Select(m => (m.Token, m.Name)).Concat(image.Externals.Select(e => (e.Token, e.Name))).Concat(image.Fields.Select(f => (f.Token, f.Name))).Concat(image.Classes.Select(c => (c.Token, c.Name)))
                .Where(t => t.Token >= SyntheticTokens.Literals).ToList();
            CollectionAssert.AllItemsAreUnique(made.Select(t => t.Token).ToList());
            var ranges = SyntheticTokens.Ranges.ToDictionary(r => r.Start >> 24, r => r.Use);
            CollectionAssert.AreEquivalent(
                new[]
                {
                    ("literals", "System.String::a literal"), ("structs of zeros", "Price::initobj"),
                    ("strings", "System.String"), ("strings", "System.String::value"), ("strings", "System.String::length"), ("strings", "System.String::.ctor"), ("strings", "System.String::character 1"),
                    ("numbers of texts", "System.String::number"), ("strings", "System.String::same number"),
                    ("exceptions of described methods", "System.IndexOutOfRangeException::.ctor"), ("exceptions of described methods", "System.InvalidOperationException::.ctor"),
                    ("fields of Nullable", "System.Nullable`1<System.Int32>::value"), ("classes of Nullable", "System.Nullable`1<System.Int32>"),
                },
                made.Select(t => (ranges[t.Token >> 24], t.Name)).ToArray());
        }
    }

    [TestMethod]
    [DataRow("public static bool M(string a, string b) => (object)a == (object)b;", DisplayName = "compared as objects")]
    [DataRow("public static object M(string a) => a;", DisplayName = "returned as an object")]
    [DataRow("static bool S(object a, object b) => a == b; public static bool M(string a, string b) => S(a, b);", DisplayName = "passed as objects")]
    [DataRow("public static bool M(string a) { System.Func<string, bool> f = x => x == \"y\"; return f(a); }", DisplayName = "through a delegate")]
    [DataRow("static string N(int a) => \"x\"; public static bool M(string a) { System.Func<int, object> f = N; object g = f(1); return g == f(2) || a == \"y\"; }", DisplayName = "as the result of a delegate")]
    public void StringIsNoObjectForTheCheckOfTheStack(string members) => Expect.Refused("finds other values than it needs, or one of a type outside the profile", Texts(members).Unsupported);

    [TestMethod]
    [DataRow("public static string M(string a, object c) => string.Concat((object)a, c);", "System.String::Concat", DisplayName = "objects")]
    [DataRow("public static bool M(string a) => string.IsNullOrWhiteSpace(a);", "System.String::IsNullOrWhiteSpace")]
    [DataRow("public static bool M(string a) => a.Equals((object)\"x\");", "System.Object::Equals")]
    [DataRow("public static bool M(string a) => a.StartsWith(\"x\");", "System.String::StartsWith", DisplayName = "a start by the culture")] // issue 116
    [DataRow("public static bool M(string a) => a.EndsWith(\"x\", false, null);", "System.String::EndsWith", DisplayName = "an end by a culture")]
    [DataRow("public static bool M(string a) => a.Contains(\"x\", System.StringComparison.Ordinal);", "System.String::Contains")]
    [DataRow("public static bool M(string a) => a.Contains('x');", "System.String::Contains", DisplayName = "contains a character")]
    [DataRow("public static int M(string a) => a.IndexOf('x');", "System.String::IndexOf")]
    public void OtherMethodsOfStringStayOutside(string members, string name) => Expect.Refused(name + ", which is not part of the assembly", Texts(members).Unsupported);

    /// <summary>A search at the start or the end of a string (issue 116, ADR-60).</summary>
    [TestMethod]
    [DataRow("public static bool M(string a) => a.StartsWith(\"xyz\", System.StringComparison.Ordinal);", "StartsWith", new[] { 0, 1, 2 })]
    [DataRow("public static bool M(string a) => a.EndsWith(\"xyz\", System.StringComparison.Ordinal);", "EndsWith", new[] { 0x1000, 0x1001, 0x1002 })]
    [DataRow("public static bool M(string a) => a.StartsWith(\"x\", System.StringComparison.Ordinal);", "StartsWith", new[] { 0 }, DisplayName = "one character at the start")]
    [DataRow("public static bool M(string a) => a.StartsWith(\"\", System.StringComparison.Ordinal);", "StartsWith", new int[0], DisplayName = "the empty text at the start")]
    [DataRow("public static bool M(string a) => a.EndsWith(\"\", System.StringComparison.Ordinal);", "EndsWith", new int[0], DisplayName = "the empty text at the end")]
    [DataRow("public static bool M(string a, char c) => a.StartsWith(c);", "StartsWith", new[] { 0 }, DisplayName = "a character")]
    [DataRow("public static bool M(string a, char c) => a.EndsWith(c);", "EndsWith", new[] { 0, 0x1000 }, DisplayName = "a character at the end")]
    public void SearchAtTheStartOrTheEndIsDescribed(string members, string method, int[] characters)
    {
        var extraction = Texts(members);
        Expect.Accepted(extraction.Unsupported);
        Assert.Contains(m => m.Name == "System.String::" + method, extraction.Image!.Methods);
        CollectionAssert.AreEquivalent(characters, extraction.Image.Externals.Where(e => e.Kind == ExternalKind.Character).Select(e => e.Index).ToArray());
    }

    [TestMethod]
    [DataRow("a.StartsWith(b, System.StringComparison.Ordinal)", DisplayName = "a text that is no constant")]
    [DataRow("a.EndsWith(\"x\", System.StringComparison.OrdinalIgnoreCase)", DisplayName = "without the case")]
    [DataRow("a.EndsWith(\"x\", (System.StringComparison)c)", DisplayName = "a comparison that is no constant")]
    public void SearchForSomethingElseThanAConstantTextIsRefused(string search) // issue 116
        => Expect.Refused("with something else than a constant text of up to 256 characters and StringComparison.Ordinal (IL offset ", Texts($"public static bool M(string a, string b, int c) => {search};").Unsupported);

    [TestMethod]
    public void SearchForATextIsDescribedUpToItsLongestLength() // issue 116
    {
        string Code(int length) => $"public static bool M(string a) => a.StartsWith(\"{new string('x', length)}\", System.StringComparison.Ordinal);";
        Expect.Accepted(Texts(Code(ProgramStrings.MaxSought)).Unsupported);
        Expect.Refused("constant text of up to 256 characters", Texts(Code(ProgramStrings.MaxSought + 1)).Unsupported);
    }

    /// <summary>A search asks a question like a comparison does, so its answers meet again (ADR-38).</summary>
    [TestMethod]
    public void SearchesOneAfterTheOtherAreCountedOnce() // issue 116
    {
        var members = $"public static bool M(string a) => {string.Join(" || ", Enumerable.Range(0, 12).Select(i => $"a.EndsWith(\"x{i}yz\", System.StringComparison.Ordinal)"))};";
        var extraction = Texts(members);
        Expect.Covered(extraction);
    }

    [TestMethod]
    public void AssemblyWithAStringOfItsOwnIsRefusedAndOneWithAnotherNamespaceIsNot()
    {
        const string code = "public static bool M(string a) => a == \"x\";";
        Expect.Refused("a type System.String of its own", Texts(code, Types + " namespace System { public class String { public long value; } }").Unsupported);
        Expect.Accepted(Texts(code, Types + " namespace Another { public class String { public long value; } }").Unsupported);
    }

    /* Joined texts (ADR-31) */

    [TestMethod]
    [DataRow("public static string M(string a, string b) => a + b;", new[] { 2 })]
    [DataRow("public static string M(string a, string b) => $\"{a}: {b}\";", new[] { 3 })]
    [DataRow("public static string M(string a, string b) => \"x\" + a + \"y\" + b;", new[] { 4 })]
    [DataRow("public static string M(string a, string b) => string.Concat(a, string.Concat(\"x\", \"y\", b));", new[] { 2, 3 })]
    [DataRow("static string N(int a) => a > 1 ? \"x\" : null; public static bool M(int a) => (N(a) + N(1)) == null;", new[] { 2 }, DisplayName = "of texts the method makes")]
    [DataRow("static string N; public static int M(int a) { var t = string.Concat(null, (string)null); return a; }", new[] { 2 }, DisplayName = "with nothing else that asks for strings")]
    public void JoinOfTwoToFourStringsIsDescribed(string members, int[] parts)
    {
        var extraction = Texts(members);
        Expect.Accepted(extraction.Unsupported);
        var joins = extraction.Image!.Externals.Where(e => e.Kind == ExternalKind.Join).ToList();
        CollectionAssert.AreEquivalent(parts, joins.Select(e => e.Parameters.Count).ToArray());
        Assert.IsTrue(joins.All(e => e.Name == "System.String::Concat" && !e.OnlyBeforeThrow && e.Returns == ProgramKind.Of(ProgramStrings.Class)));
        foreach (var count in parts)
        {
            StringAssert.Contains(ProgramText.Section(extraction, "M"), $", .join {count})");
        }
    }

    [TestMethod]
    [DataRow("public static string M(string a, string b) => \"x\" + a + \"y\" + b + \"z\";", DisplayName = "five parts")]
    [DataRow("public static string M(string a, string b) => string.Concat(new[] { a, b });", DisplayName = "a new array")]
    [DataRow("public static string M(string[] a) => string.Concat(a);", DisplayName = "an array of the caller")]
    public void JoinOfAnArrayIsDescribed(string members)
    {
        var extraction = Texts(members);
        Expect.Accepted(extraction.Unsupported);
        var join = extraction.Image!.Externals.Single(e => e.Kind != ExternalKind.TextNumber);
        Assert.AreEqual(ExternalKind.JoinAll, join.Kind);
        CollectionAssert.AreEqual(new[] { ProgramKind.ArrayOf(ProgramKind.Of(ProgramStrings.Class)) }, join.Parameters.ToArray());
        StringAssert.Contains(ProgramText.Section(extraction, "M"), ", .joinAll)");
    }

    /// <summary>What stands next to it and stays outside, with the reason SEL1101 names.</summary>
    [TestMethod]
    [DataRow("public static string M(string a, char c) => a + c;", "uses System.ReadOnlySpan`1::.ctor, but its type is a struct in .NET", DisplayName = "a character")]
    [DataRow("public static string M(int n) => $\"{n}\";", "builds a text with AppendFormatted ", DisplayName = "a number in a hole")]
    [DataRow("public static string M(string s) => $\"{s,5}\";", "builds a text with AppendFormatted ", DisplayName = "an alignment")]
    [DataRow("public static string M(string a, string b) => string.Join(\"-\", a, b);", "The opcode 0x51 at IL offset 22 is outside the profile", DisplayName = "string.Join")]
    [DataRow("public static string M(string a, string b) => string.Concat((System.Collections.Generic.IEnumerable<string>)new[] { a, b });", "System.String::Concat", DisplayName = "a sequence")]
    [DataRow("public static string M(string a, string b) => string.Concat(a, b, a, b, a);", "The opcode 0x51 at IL offset 17 is outside the profile", DisplayName = "five arguments, which C# hands over as a span")]
    public void OtherWaysToPutATextTogetherStayOutside(string members, string reason)
    {
        var extraction = Texts(members);
        Assert.IsNull(extraction.Image);
        Expect.Refused(reason, extraction.Unsupported);
    }

    [TestMethod]
    public void MessageOfAnExceptionAsksForNoDescription()
    {
        var image = Texts("public static int M(int a, string b) { if (a < 0) throw new System.ArgumentException(\"bad \" + b.GetType()); return a; }".Replace("b.GetType()", "nameof(a)", StringComparison.Ordinal)).Image!;
        Assert.IsTrue(image.HasTexts, "The parameter is a string.");
        var thrown = Compile("static string N() => null; public static int M(int a) { if (a < 0) throw new System.ArgumentException(\"bad \" + N()); return a; }");
        var program = ProgramExtractor.Extract(thrown, TestImage.Method(thrown), [], texts: IrText.Number).Image!;
        Assert.IsFalse(program.HasTexts);
        Assert.AreEqual(ExternalKind.Opaque, program.Externals.Single(e => e.Name == "System.String::Concat").Kind);
    }

    [TestMethod]
    public void TextsOfTheProgramAndTheRuleStandInTheOrderOfTheirNumbers()
    {
        var extraction = Texts("public static bool M(string a) => a == \"high\" || a == \"l\\ud83d\\ude00\";");
        var both = extraction with { Image = extraction.Image! with { RuleTexts = new Dictionary<BigInteger, string> { [IrText.Number("high")] = "high", [IrText.Number("\uffff")] = "\uffff" } } };
        var text = ProgramText.Section(both, "M");
        var lines = text[text.IndexOf("  literals := [", StringComparison.Ordinal)..];
        StringAssert.Contains(lines, $"(0x{IrText.Number("high").ToString("X24", System.Globalization.CultureInfo.InvariantCulture)}, [104, 105, 103, 104]),");
        StringAssert.Contains(lines, "[108, 55357, 56832]),");
        // Hexadecimal digits that begin with F are those of a negative BigInteger; here they never are.
        StringAssert.Contains(lines, "(0xFFFF00000000");
        StringAssert.Contains(lines, ", [65535])]");
        Assert.AreEqual(3, lines.Split("(0x").Length - 1, "No text stands there twice.");
    }

    [TestMethod]
    public void JoinIsOnlyTheMethodWithStrings()
    {
        var text = ProgramKind.Of(ProgramStrings.Class);
        Assert.IsNotNull(ProgramStrings.Join(1, "Concat", true, [text, text]));
        Assert.IsNotNull(ProgramStrings.Join(1, "Concat", true, [text, text, text, text]));
        Assert.IsNull(ProgramStrings.Join(1, "Concat", true, [text]));
        Assert.IsNull(ProgramStrings.Join(1, "Concat", true, [text, text, text, text, text]));
        Assert.IsNull(ProgramStrings.Join(1, "Concat", true, [text, ProgramKind.Object]));
        Assert.IsNull(ProgramStrings.Join(1, "Concat", false, [text, text]));
        Assert.AreEqual(ExternalKind.JoinAll, ProgramStrings.Join(1, "Concat", true, [ProgramKind.ArrayOf(text)])!.Kind);
        Assert.IsNull(ProgramStrings.Join(1, "Concat", true, [ProgramKind.ListOf(text)]));
        Assert.IsNull(ProgramStrings.Join(1, "Concat", true, [ProgramKind.ArrayOf(ProgramKind.Int32)]));
        Assert.IsNull(ProgramStrings.Join(1, "Join", true, [ProgramKind.ArrayOf(text)]));
        Assert.IsNull(ProgramStrings.Join(1, "Join", true, [text, text]));
    }

    [TestMethod]
    public void CharactersAreDescribedAtTheIndicesTheProgramNames()
    {
        var image = Texts("public static bool M(string a) => a[0] == 'x' && a[2] == 'y' && a != \"high\";").Image!;
        CollectionAssert.AreEquivalent(new[] { "System.String::value", "System.String::length" }, image.Fields.Where(f => f.Owner == ProgramStrings.Class).Select(f => f.Name).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 2 }, image.Externals.Where(e => e.Kind == ExternalKind.Character).Select(e => e.Index).Order().ToArray());
        var character = image.Externals.Single(e => e is { Kind: ExternalKind.Character, Index: 2 });
        Assert.AreEqual("System.String::character 2", character.Name);
        Assert.AreEqual(2, character.Index);
        StringAssert.Contains(ProgramText.Section(Texts("public static bool M(string a) => a[0] == 'x' && a[2] == 'y' && a != \"high\";"), "M"), $"({ProgramText.Token(character.Token)}, .character 2)");
        Assert.Contains(e => e.Token == DescribedExceptions.NoCharacter.Token && e.Exception == "indexOutOfRange", image.Externals);
        var read = image.Methods.Single(m => m.Name == ProgramStrings.CharacterName);
        Assert.Contains(i => i is { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: 'g' }, read.Code.Instructions, "The character of a literal is known.");
        Assert.DoesNotContain(e => e.Token == DescribedExceptions.NoCharacter.Token, Texts("public static bool M(string a) => a.Length == 2;").Image!.Externals);
    }

    [TestMethod]
    [DataRow("public static bool M(string a, int i) => a[i] == 'x';", DisplayName = "a variable")]
    [DataRow("public static bool M(string a) => a[256] == 'x';", DisplayName = "too far behind")]
    [DataRow("public static bool M(string a) => a[-1] == 'x';", DisplayName = "in front of the text")]
    public void CharacterAtAnotherIndexStaysOutside(string members) => Expect.Refused("at an index that is no constant from 0 to 255", Texts(members).Unsupported);

    [TestMethod]
    [DataRow("public static bool M(string a) => a[255] == 'x';")]
    [DataRow("public static bool M(string a) => a[0] == 'x';")]
    public void CharacterAtTheFirstAndTheLastIndexIsDescribed(string members) => Expect.Accepted(Texts(members).Unsupported);

    [TestMethod]
    [DataRow("public static bool M(string a, bool b) => (b ? \"x\" : null) == a;", DisplayName = "null second")]
    [DataRow("public static bool M(string a, bool b) => (b ? null : \"x\") == a;", DisplayName = "null first")]
    [DataRow("static bool N(Cell c, int n) => c == null; public static bool M(Cell a, bool b) => N(b ? a : null, 1);", DisplayName = "an object")]
    public void NullMeetsAReferenceOnTheStack(string members) => Expect.Accepted(Texts(members).Unsupported);

    [TestMethod]
    public void StringStaysAnObjectWhereNothingComparesIt()
    {
        var image = Compile("public static int M(int a) { if (a < 0) throw new System.ArgumentException(\"a\" + a.GetType()); return a; }".Replace(" + a.GetType()", "", StringComparison.Ordinal));
        Assert.IsFalse(ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number).Image!.HasTexts);
        var compared = Compile("public static bool M(string a) => a == \"x\";");
        Expect.Refused("The method T::M uses a string (IL offset 1).", ProgramExtractor.Extract(compared, TestImage.Method(compared), []).Unsupported); // Without numbers nothing is known about strings.
        Assert.IsTrue(Texts("public static int M(string a) { if (a == \"x\") throw new System.ArgumentException(\"message\", nameof(a)); return 1; }").Image!.HasTexts, "A string is an object for an exception.");
        var list = Compile("public static bool M(string[] a, string b) => b == \"x\";");
        Assert.AreEqual(ProgramStrings.Class, ProgramExtractor.Extract(list, TestImage.Method(list), [], texts: IrText.Number).Image!.Methods[0].Parameters[0].Class, "An array of strings (ADR-29).");
    }

    /// <summary>Lean runs a literal in front of another argument only where strings are described; the literals at the end it skips (ADR-12). A join has a meaning only there as well (ADR-31).</summary>
    [TestMethod]
    [DataRow("(\"none\", n.Text)", true, DisplayName = "a literal before a value")]
    [DataRow("(\"none\", null, new System.Exception(n.Text))", true, DisplayName = "a literal and null before a value")]
    [DataRow("(n.Text, nameof(a))", false, DisplayName = "a literal at the end")]
    [DataRow("(\"none\", \"s\")", false, DisplayName = "literals alone")]
    [DataRow("(n.Text)", false, DisplayName = "no literal")]
    [DataRow("(n.Text + n.Text)", true, DisplayName = "a joined text without a literal")]
    [DataRow("(n.Text.Trim())", false, DisplayName = "a text made in another way")]
    public void LiteralBeforeAnotherArgumentOfAnExceptionOrAJoinedTextAsksForTextsIfTheRuleNamesExceptions(string arguments, bool described)
    {
        // A string in the signature would ask for them anyway.
        var image = Compile("public static int M(Named n, int a) { if (a < 0) throw new System.ArgumentException" + arguments + "; return a; }", "public sealed class Named { public string Text; }");
        ProgramExtraction Extract(Func<string, BigInteger>? texts, bool throws) => ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: texts, throws: throws);
        Assert.AreEqual(described, Extract(IrText.Number, true).Image!.HasTexts);
        Assert.IsFalse(Extract(IrText.Number, false).Image!.HasTexts, "Without Spec.Throws the path has to be excluded anyway.");
        Assert.IsFalse(Extract(null, true).Image!.HasTexts);
    }

    [TestMethod]
    public void TextsAreNotDescribedWhereTheMethodWouldBeOutsideTheModelThen()
    {
        var image = Compile("static bool N(object o) => o == null; public static int M(Named n, int a) { if (a < 0) throw new System.ArgumentException(\"none\", n.Text); return N(n.Text) ? 1 : a; }", "public sealed class Named { public string Text; }");
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number, throws: true);
        Expect.Accepted(extraction.Unsupported);
        Assert.IsFalse(extraction.Image!.HasTexts, "A described string is no object of the program.");
    }

    /* Constants in static fields (ADR-22) */

    [TestMethod]
    [DataRow("static readonly int F = 7; public static int M(int a) => a + F;")]
    [DataRow("static readonly long F = -7; static readonly bool G = true; public static long M(int a) => G ? F : a;")]
    [DataRow("static readonly ulong F = ulong.MaxValue; public static ulong M(int a) => F;")]
    [DataRow("static readonly string F = \"x\"; public static bool M(string a) => a == F;")]
    [DataRow("public static int M(int a) => Limits.Most;", DisplayName = "of another type")]
    public void ReadonlyFieldWithAConstantIsRead(string members)
    {
        var extraction = Texts(members, Types + "public static class Limits { public static readonly int Most = 9; public static readonly string Name = null; }");
        Expect.Accepted(extraction.Unsupported);
        Assert.Contains(m => m.Token >> 24 == 0x04 && m.Parameters.Count == 0, extraction.Image!.Methods);
        Assert.DoesNotContain(i => i.Op == ProgramOp.Ldsfld, extraction.Image.Methods.SelectMany(m => m.Code.Instructions));
    }

    [TestMethod]
    [DataRow("static int F = 7; public static int M(int a) => F;", DisplayName = "not readonly")]
    [DataRow("static readonly int F = 7; static readonly int G = int.Parse(\"1\"); public static int M(int a) => F;", DisplayName = "next to an initializer that can throw")]
    [DataRow("static readonly int F = int.Parse(\"1\"); public static int M(int a) => F;", DisplayName = "computed")]
    [DataRow("static readonly int F; public static int M(int a) => F;", DisplayName = "without an initializer")]
    [DataRow("static readonly int F = 7; static int S(in int a) => a; static int Other() => S(in F); public static int M(int a) => F;", DisplayName = "with its address taken")]
    [DataRow("[System.ThreadStatic] static readonly int F = 7; public static int M(int a) => F;", DisplayName = "one for every thread")]
    [DataRow("public static int M(int a) => Late.F;", DisplayName = "with a static constructor in the source")]
    public void OtherStaticFieldStaysOutside(string members)
        => Expect.Refused("::F; outside the profile is every static field but a readonly one", Texts(members, Types + "public static class Late { public static readonly int F = 7; static Late() { } }").Unsupported);

    /* Objects in static fields (ADR-30) */

    private const string Kept = Types + """
        public class Node { public int V; public Node Next; public string Name; public long W = 4; public Node(int v) { V = v; } public Node(int v, Node next, string name) { V = v; Next = next; Name = name; } }
        public sealed class Leaf : Node { public bool Big = true; public Leaf(int v) : base(v, null, "leaf") { } }
        public class Self { public static readonly Self Only = new Self(); public static readonly int Limit = 3; }
        public class Loud { public static int Seen; static Loud() { Seen = 1 / int.Parse("0"); } public int V; }
        public class Louder : Loud { }
        public class Calm { public static readonly int Zero = int.Parse("0"); public int V; }
        public class Calling { public int V; public Calling() { V = System.Environment.ProcessId; } }
        public class Property { public int V { get; set; } public Property() { V = 2; } }
        public class Holder { public System.Collections.Generic.List<int> L = new(); }
        public class Twice { public int V; public Twice() : this(1) { } public Twice(int v) { V = v; } }
        public class Reader { public int V; public Reader() { V = Self.Limit; } }
        public class Above : Calling { }
        public class Oops : System.Exception { }
        public class Box<X> { public X V; }
        public struct Money { public int V; public Money(int v) { V = v; } }
        public class Key { public override int GetHashCode() => throw new System.Exception(); }
        """;

    private static ProgramExtraction Constants(string members, OptimizationLevel optimization)
    {
        var image = Compile(members, Kept, optimization);
        return ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
    }

    /// <summary>What may stand next to a constant. None of it can throw or run code that reads the constant.</summary>
    [TestMethod]
    [DataRow("static readonly Node Root = new Node(1);")]
    [DataRow("static readonly Node Root = new Node(1, new Node(2), \"x\");", DisplayName = "an object in an object")]
    [DataRow("static readonly Node Root = new Leaf(1);", DisplayName = "an object of a derived class")]
    [DataRow("static readonly Node First = new Node(1); static readonly Node Next = new Node(F, First, null);", DisplayName = "fields that got their value before")]
    [DataRow("static readonly Calm C = new Calm();", DisplayName = "a class whose own initializer does not run")]
    [DataRow("static readonly object O = new object(); static readonly System.Threading.Lock L = new();")]
    [DataRow("static readonly System.Collections.Generic.List<Node> L = new(); static readonly System.Collections.Generic.HashSet<Key> H = new(); static readonly System.Collections.Generic.Dictionary<Key, int> D = new();", DisplayName = "empty collections")]
    [DataRow("static readonly System.Collections.Generic.HashSet<string> H = new(System.StringComparer.Ordinal); static readonly System.Collections.Generic.Dictionary<string, int> D = new(System.StringComparer.Ordinal);", DisplayName = "with StringComparer.Ordinal")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<int, string> D = new() { [1] = \"a\", [2] = \"b\", [1] = null };", DisplayName = "entries, two under one key")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<string, Node> D = new(System.StringComparer.Ordinal) { [\"a\"] = new Node(1), [\"\"] = null };", DisplayName = "entries under strings")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<Tone, long> D = new() { [Tone.High] = 1 }; static readonly System.Collections.Generic.Dictionary<Wide, bool> E = new() { [Wide.A] = true }; static readonly System.Collections.Generic.Dictionary<long, long> G = new() { [5000000000] = 5000000000 };", DisplayName = "entries under enums and long")]
    [DataRow("static readonly Func<int, int> D = x => x + 1; static readonly Own O = x => x;", DisplayName = "lambdas")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<string, Func<int, int>> D = new() { [\"a\"] = x => x + 1, [\"b\"] = x => int.Parse(\"1\") };", DisplayName = "lambdas in a dictionary")]
    [DataRow("static readonly DayOfWeek D = DayOfWeek.Friday; static int G = 4;", DisplayName = "an enum of .NET and a field that can change")]
    public void ConstantCountsNextToWhatIsHarmless(string others)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var extraction = Constants($"public static readonly int F = 7; {others} static readonly long After = -7; public static long M(int a) => F + After;", optimization);
            Expect.Accepted(extraction.Unsupported);
            CollectionAssert.AreEqual(new[] { "0A1D2A", "121FF96A2A" }, extraction.Image!.Methods.Where(m => m.Token >> 24 == 0x04).OrderBy(m => m.Token).Select(m => Convert.ToHexString([.. m.Body])).ToArray(), string.Join(" ", extraction.Image.Methods.Select(m => Convert.ToHexString([.. m.Body]))));
            Assert.IsEmpty(extraction.Image.Statics);
        }
    }

    [TestMethod]
    [DataRow("static readonly int G = int.Parse(\"1\");", "use System.Int32::Parse (IL offset 11)", DisplayName = "a call into .NET")]
    [DataRow("static int S() => F; static readonly int G = S();", "use T::S (IL offset 6)", DisplayName = "a method that reads the constant")]
    [DataRow("static readonly int Z = 0; static readonly int G = 1 / Z;", "use div (IL offset 18)", DisplayName = "a division by zero")]
    [DataRow("static readonly int G = F + 1;", "use add (IL offset 12)", DisplayName = "a sum")]
    [DataRow("static readonly Node G = Later; static readonly Node Later = new Node(1);", "use T::Later before it has its value (IL offset 6)", DisplayName = "a field that gets its value later")]
    [DataRow("static readonly int G = Counter.Total;", "use Counter::Total before it has its value (IL offset 6)", DisplayName = "a field of another type")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<int, int> G = new() { { 1, 1 }, { 1, 2 } };", "use System.Collections.Generic.Dictionary`2::Add", DisplayName = "a key added twice")]
    [DataRow("static readonly System.Collections.Generic.HashSet<int> G = new() { 1 };", "use System.Collections.Generic.HashSet`1::Add", DisplayName = "a set with entries")]
    [DataRow("static readonly System.Collections.Generic.List<int> G = [1];", "use jumps, protected regions, local variables or a special form", DisplayName = "a list with entries")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<string, int> G = new() { [null] = 1 };", "use System.Collections.Generic.Dictionary`2::set_Item", DisplayName = "null as a key")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<Key, int> G = new() { [new Key()] = 1 };", "use jumps, protected regions, local variables or a special form", DisplayName = "an object as a key")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<object, int> G = new() { [\"a\"] = 1 };", "use jumps, protected regions, local variables or a special form", DisplayName = "a key of type object")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<int, int> G = new() { [F] = 1 };", "use jumps, protected regions, local variables or a special form", DisplayName = "a field as a key")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<int, int> G = new(-1);", "use System.Collections.Generic.Dictionary`2::.ctor", DisplayName = "a capacity")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<string, int> G = new(System.StringComparer.OrdinalIgnoreCase);", "use System.StringComparer::get_OrdinalIgnoreCase", DisplayName = "another comparer")]
    [DataRow("static readonly System.Collections.Generic.Dictionary<string, int> G = new((System.Collections.Generic.IEqualityComparer<string>)null);", "use System.Collections.Generic.Dictionary`2::.ctor", DisplayName = "no comparer")]
    [DataRow("static readonly System.Collections.Generic.List<Money> G = new();", "use System.Collections.Generic.List`1::.ctor", DisplayName = "a list of a struct")]
    [DataRow("static readonly System.Collections.Generic.Queue<int> G = new();", "use System.Collections.Generic.Queue`1::.ctor", DisplayName = "another collection")]
    [DataRow("static readonly System.Text.StringBuilder G = new();", "use System.Text.StringBuilder::.ctor", DisplayName = "another class of .NET")]
    [DataRow("static readonly int[] G = new int[3];", "use newarr", DisplayName = "an array")]
    [DataRow("static readonly int[] G = [];", "use a generic method", DisplayName = "the empty array")]
    [DataRow("static readonly double G = 1.5;", "use ldc.r8", DisplayName = "a floating-point number")]
    [DataRow("static readonly decimal G = 1.5m;", "use System.Decimal::.ctor", DisplayName = "a decimal")]
    [DataRow("static readonly bool Y = true; static readonly bool G = !Y;", "use ceq", DisplayName = "a comparison")]
    [DataRow("static readonly Node G = F == 7 ? new Node(1) : new Node(2);", "use jumps, protected regions, local variables or a special form", DisplayName = "a decision")]
    [DataRow("static int S(int a) => a; static readonly Func<int, int> G = S;", "use ldftn", DisplayName = "a delegate to a method")]
    [DataRow("static readonly Predicate<int> G = x => x > 1;", "use T/<>c::<>9 before it has its value", DisplayName = "another delegate type of .NET")]
    [DataRow("static readonly Loud G = new Loud();", "create an object with Loud::.ctor, and Loud has a static constructor, which runs first", DisplayName = "a class with a static constructor that throws")]
    [DataRow("static readonly Louder G = new Louder();", "create an object with Louder::.ctor, and Loud has a static constructor, which runs first", DisplayName = "a base class with a static constructor")]
    [DataRow("static readonly Calling G = new Calling();", "create an object with Calling::.ctor, and Calling::.ctor does more than fill the new object", DisplayName = "a constructor that calls something")]
    [DataRow("static readonly Above G = new Above();", "create an object with Above::.ctor, and Calling::.ctor does more than fill the new object", DisplayName = "the constructor of the base class calls something")]
    [DataRow("static readonly Reader G = new Reader();", "create an object with Reader::.ctor, and Reader::.ctor does more than fill the new object", DisplayName = "a constructor that reads a constant")]
    [DataRow("static readonly Property G = new Property();", "create an object with Property::.ctor, and Property::.ctor does more than fill the new object", DisplayName = "a constructor that sets a property")]
    [DataRow("static readonly Holder G = new Holder();", "create an object with Holder::.ctor, and Holder::.ctor does more than fill the new object", DisplayName = "a constructor that makes a list")]
    [DataRow("static readonly Twice G = new Twice();", "create an object with Twice::.ctor, and Twice::.ctor does more than fill the new object", DisplayName = "a constructor that calls another one of its class")]
    [DataRow("static readonly Oops G = new Oops();", "create an object with Oops::.ctor, which needs Oops, a type that is not simple", DisplayName = "a foreign base class")]
    [DataRow("static readonly Box<int> G = new Box<int>();", "use a generic type of the assembly::.ctor", DisplayName = "a generic class")]
    [DataRow("static readonly Money G = new Money(1);", "create an object with Money::.ctor, which needs Money, a type that is not simple", DisplayName = "a struct")]
    public void ConstantIsRefusedNextToWhatMayThrowOrRunOtherCode(string others, string reason)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var unsupported = Constants($"public static readonly int F = 7; {others} public static int M(int a) => F;", optimization).Unsupported;
            StringAssert.StartsWith(unsupported, "T::M uses the static field T::F; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type " + reason);
            StringAssert.EndsWith(unsupported, ", so they may throw or run other code.");
        }
    }

    [TestMethod]
    [DataRow("static readonly Node F = new Node(1); public static Node M(int a) => F;", "Node", DisplayName = "an object of the assembly")]
    [DataRow("static readonly Node F = new Leaf(1); public static Node M(int a) => F;", "Leaf", DisplayName = "the class is that of the object, not that of the field")]
    [DataRow("static readonly object F = new Node(1); public static bool M(int a) => F is Node;", "Node", DisplayName = "in a field of type object")]
    [DataRow("public static Self M(int a) => Self.Only;", "Self", DisplayName = "of the class itself")]
    [DataRow("static readonly object F = new object(); public static bool M(int a) => F == null;", null)]
    [DataRow("static readonly System.Collections.Generic.Dictionary<int, int> F = new() { [1] = 2 }; public static bool M(int a) => F == null;", null, DisplayName = "a dictionary, of which nothing is known")]
    public void ReadonlyFieldWithANewObjectIsNeverNull(string members, string? type)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var extraction = Constants(members, optimization);
            Expect.Accepted(extraction.Unsupported);
            var kept = extraction.Image!.Statics.Single();
            Assert.AreEqual<(int, string?)>((0, type), (kept.Method, extraction.Image.Classes.SingleOrDefault(c => c.Token == kept.Class)?.Name));
            var labels = new TokenLabels(extraction.Image);
            StringAssert.Contains(ProgramText.Section(extraction, "M"), $"({labels.Text(kept.Token)}, .instance {labels.Text(kept.Class)})");
        }
    }

    [TestMethod]
    [DataRow("static Node F = new Node(1);", "it is not readonly")]
    [DataRow("static readonly Node G = new Node(1), F = G;", "it gets neither a constant nor a new object", DisplayName = "the object of another field")]
    [DataRow("static readonly Func<int, int> F = x => x;", "it gets neither a constant nor a new object", DisplayName = "a delegate")]
    [DataRow("[ThreadStatic] static readonly Node F = new Node(1);", "every thread has it for itself")]
    [DataRow("static readonly Node F;", "not exactly one instruction of the assembly stores to it, or something can take its address", DisplayName = "without an initializer")]
    [DataRow("static readonly Node F = new Node(1); static ref readonly Node Out() => ref F;", "not exactly one instruction of the assembly stores to it, or something can take its address", DisplayName = "with its address taken")]
    public void OtherFieldWithAnObjectStaysOutside(string members, string reason)
        => Assert.AreEqual($"T::M uses the static field T::F; outside the profile is every static field but a readonly one with a constant or a new object: {reason}.",
            Constants(members + " public static object M(int a) => F;", OptimizationLevel.Release).Unsupported);

    /// <summary>Without its mark a static constructor in the source runs at another moment. With a mark put there afterwards, what is in it still has to be right.</summary>
    [TestMethod]
    [DataRow("public static readonly int F; static S() { F = 1; }", null)]
    [DataRow("public static readonly int F; static S() { F = 1; F = 2; }", "not exactly one instruction", DisplayName = "two stores")]
    [DataRow("public static readonly int F; static S() { F = 1; if (F > 0) Counter.Total = 1; }", "use jumps, protected regions, local variables or a special form")]
    [DataRow("public static readonly int F; static S() { F = 1; Counter.Total = 1; }", "use stsfld", DisplayName = "a store to another type")]
    [DataRow("public static readonly int F; static S() { F = 1; try { F.GetHashCode(); } finally { } }", "not exactly one instruction", DisplayName = "an address")]
    [DataRow("public static readonly int F; static S() { F = 1; new Node(1); }", "use pop", DisplayName = "an object nobody keeps")]
    [DataRow("public static readonly int F; static S() { F = 1; Node x = new Node(1), y = new Node(2); x.Next = y; y.Next = x; }", "use jumps, protected regions, local variables or a special form", DisplayName = "a local variable")]
    [DataRow("public static readonly int F, G; static S() { F = G = 1; }", "it gets neither", DisplayName = "a constant for two fields")]
    [DataRow("public static readonly int F; static S() { }", "not exactly one instruction", DisplayName = "no store")]
    [DataRow("public static readonly int F = 1; public static void Set() { } static S() { System.Threading.Thread.Sleep(0); }", "use System.Threading.Thread::Sleep")]
    public void StaticConstructorInTheSourceIsReadToo(string members, string? reason)
    {
        var image = Compile("public static int M(int a) => S.F;", $"{Kept} public static class S {{ {members} }}");
        Expect.Refused(": its type has a static constructor in the source, or is not marked beforefieldinit.", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        var marked = TestAssemblies.WithTypeFlag(image, "S", TypeAttributes.BeforeFieldInit);
        var unsupported = ProgramExtractor.Extract(marked, TestImage.Method(marked), []).Unsupported;
        Expect.Answer(reason, unsupported);
    }

    private const string Layouts = """
        using System; using System.Runtime.InteropServices; using System.Runtime.CompilerServices; using System.Collections.Generic;
        [StructLayout(LayoutKind.Explicit)] public class Shared { [FieldOffset(0)] public object O; [FieldOffset(0)] public int I; }
        [StructLayout(LayoutKind.Explicit)] public struct Mixed { [FieldOffset(0)] public object O; [FieldOffset(0)] public int I; }
        [StructLayout(LayoutKind.Sequential, Size = 1000000000)] public struct Huge { public int V; }
        [InlineArray(1000000000)] public struct Many { public int V; }
        public struct S0 { public long A, B, C, D, E, F, G, H; } public struct S1 { public S0 A, B, C, D, E, F, G, H; } public struct S2 { public S1 A, B, C, D, E, F, G, H; } public struct S3 { public S2 A, B, C, D, E, F, G, H; } public struct S4 { public S3 A, B, C, D, E, F, G, H; }
        public class OfMixed { public Mixed M; } public class OfHuge { public Huge A, B, C; } public class OfMany { public Many M; } public class OfS4 { public S4 S; } public class Under : OfMixed { }
        public interface I<X> { } public class A<X> : I<A<A<X>>> { } public class Endless : I<A<int>> { }
        public class Ends { public static int N; ~Ends() { N++; } }
        public struct Pair { public int A; public long B; } public class OfPair { public Pair P; public Pair? Q; public Guid G; public DateTime D; } public sealed record Line(int A, string B) : IComparable<Line> { public int CompareTo(Line o) => 0; }
        public class Asks { public Asks(Shared s) { } } public class Writes { Shared s; public Writes() { s = null; } } public class Declares { public Shared S; } public class Passes : Asks { public Passes() : base(null) { } }
        public struct Locked { [MethodImpl(MethodImplOptions.Synchronized)] public void X() { } } public class OfLocked { public Locked L; } public class Odd { [MethodImpl(MethodCodeType = MethodCodeType.Runtime)] public extern void X(); }
        [StructLayout(LayoutKind.Sequential, Size = 9999)] public struct Large { }
        public class Limits1 { void X<U>() where U : Shared { } } public class Limits2 { static void X<U, V>() where U : Pair2, IEquatable<U> where V : U { } } public class Pair2 { }
        public class Wide1 { public virtual object X() => null; } public class Narrow1 : Wide1 { public override Shared X() => null; } public class Narrow2 : Wide1 { public override Pair2 X() => null; }
        public record First(int A); public sealed record Second(int A, int B) : First(A);
        public class Calls { [MethodImpl(MethodImplOptions.InternalCall)] static extern void X<U>(); } public class Imports { [DllImport("x")] static extern void X(); extern void Y(); [MethodImpl(MethodImplOptions.Synchronized)] void Z() { } }
        public class Around { Mixed M; public class Inner { } public enum Tone { Low } } public class AroundGood { public class Inner { } }
        public class Result { public virtual Action<OfMixed> Go() => null; } public class Special : Result { public override Action<object> Go() => null; } public class Later : Special { }
        public struct Tags { System.Buffers.StandardFormat A; public DateTime B; }
        public delegate int Of(Mixed m); [StructLayout(LayoutKind.Sequential, Size = 64)] public class Sized { public int V; }
        """;

    private static string? Next(string field, string owner = "", string types = "", string constant = "public static readonly int F = 5;")
    {
        var image = Compile("public static int M(int a) => O.F;", $"{Layouts} {types} public {(owner.Length == 0 ? "class" : owner)} O {{ {constant} {field} }}");
        return ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
    }

    /// <summary>C# compiles types the runtime refuses to load. The first use of one throws, also next to a constant.</summary>
    [TestMethod]
    [DataRow("static readonly object G = new Shared();", "Shared, a type that is not simple", DisplayName = "fields that share their bytes")]
    [DataRow("static readonly object G = new OfMixed();", "Mixed, a type that is not simple", DisplayName = "a struct in the class")]
    [DataRow("static readonly object G = new Under();", "Mixed, a type that is not simple", DisplayName = "a struct in the base class")]
    [DataRow("static readonly object G = new OfHuge();", "Huge, a type that is not simple", DisplayName = "a size of a gigabyte")]
    [DataRow("static readonly object G = new OfMany();", "Many, a type that is not simple", DisplayName = "an inline array")]
    [DataRow("static readonly object G = new OfS4();", "S4, a type that is not simple", DisplayName = "structs in structs in structs")]
    [DataRow("static readonly object G = new Endless();", "Endless, a type that is not simple", DisplayName = "an endless generic type")]
    [DataRow("static readonly object G = new List<Shared>();", "List`1::.ctor", DisplayName = "in a list")]
    [DataRow("static readonly object G = new List<Shared[]>();", "List`1::.ctor", DisplayName = "in an array in a list")]
    [DataRow("static readonly object G = new List<A<int>>();", "List`1::.ctor", DisplayName = "an endless generic type in a list")]
    [DataRow("static readonly Func<Mixed, int> G = x => 1;", "O/<>c::<>9", DisplayName = "in a delegate type")]
    [DataRow("static readonly Of G = x => 1;", "O/<>c::<>9", DisplayName = "in a delegate type of the assembly")]
    [DataRow("static readonly object G = new Asks(null);", "and Asks::.ctor needs Shared, a type that is not simple", DisplayName = "the type of a parameter")]
    [DataRow("static readonly object G = new Passes();", "and Asks::.ctor needs Shared, a type that is not simple", DisplayName = "the type of a parameter of the base class")]
    [DataRow("static readonly object G = new Writes();", "Shared, a type that is not simple", DisplayName = "the type of a field that is written")]
    [DataRow("static readonly Shared G = null;", "use stsfld", DisplayName = "the type of a static field that is written")]
    [DataRow("static readonly object G = new Declares();", "Shared, a type that is not simple", DisplayName = "the type of a field that nobody writes")]
    [DataRow("static readonly object G = new List<(Large, Large, Large, Large, Large, Large, Large)[]>();", "List`1::.ctor", DisplayName = "a large tuple in an array")]
    [DataRow("static readonly object G = new List<int[,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,,]>();", "List`1::.ctor", DisplayName = "an array with 33 dimensions")]
    [DataRow("static readonly object G = new List<int[,,]>(); static (Pair, long) H;", "List`1::.ctor", DisplayName = "an array with 3 dimensions and a tuple")]
    [DataRow("static readonly object G = new OfLocked();", "Locked, a type that is not simple", DisplayName = "a synchronized method in a struct")]
    [DataRow("static readonly object G = new Odd();", "Odd, a type that is not simple", DisplayName = "a method the runtime would have to write")]
    [DataRow("static readonly object G = new Limits1();", "Limits1, a type that is not simple", DisplayName = "a constraint of a generic method")]
    [DataRow("static void X<U>() where U : List<Mixed> { }", "Mixed, a type that may not load", DisplayName = "a constraint in the class of the field")]
    [DataRow("static readonly object G = new Limits2();", "Limits2, a type that is not simple", DisplayName = "a constraint that names the parameters")]
    [DataRow("static readonly object G = new Narrow1();", "Narrow1, a type that is not simple", DisplayName = "a covariant result")]
    [DataRow("static readonly object G = new Narrow2(); static readonly First H = new Second(1, 2);", "Narrow2, a type that is not simple", DisplayName = "covariant results that load")]
    [DataRow("static readonly object G = new Calls();", "Calls, a type that is not simple", DisplayName = "a generic method of the runtime")]
    [DataRow("static readonly object G = new Imports();", "Imports, a type that is not simple", DisplayName = "imported and synchronized methods")]
    [DataRow("static readonly object G = new Around.Inner();", "Mixed, a type that is not simple", DisplayName = "the class around the class")]
    [DataRow("static readonly object G = new Dictionary<Around.Tone, int>();", "Dictionary`2::.ctor", DisplayName = "the class around an enum")]
    [DataRow("static readonly object G = new AroundGood.Inner();", null, DisplayName = "a nested class")]
    [DataRow("static readonly object G = new Special();", "Special, a type that is not simple", DisplayName = "the result of an overridden method")]
    [DataRow("static readonly object G = new Later();", "Special, a type that is not simple", DisplayName = "the same in a base class")]
    [DataRow("static readonly List<Tags[]> G = new();", "List`1::.ctor", DisplayName = "small structs of .NET")]
    [DataRow("static Mixed G;", "Mixed, a type that may not load", DisplayName = "in a static field nobody sets")]
    [DataRow("static Huge? G;", "its type needs a type that may be too large to load", DisplayName = "in a nullable static field")]
    [DataRow("static readonly object G = new Ends();", "Ends has a finalizer, which runs at some time", DisplayName = "a finalizer")]
    [DataRow("static readonly object G = new OfPair(); static Pair P; static DateTime? D; static KeyValuePair<Pair, Line> K;", "OfPair::.ctor, which needs Pair, a type that is not simple", DisplayName = "ordinary structs")]
    [DataRow("static readonly Line G = new Line(1, \"a\"); static readonly object H = new Sized();", "Line::.ctor, which needs Line, a type that is not simple", DisplayName = "a record and a fixed size")]
    [DataRow("static O P; static readonly O Q = new O();", null, DisplayName = "the class itself")]
    public void TypeThatMayNotLoadSpoilsTheConstantsNextToIt(string field, string? reason)
    {
        var unsupported = Next(field);
        Expect.Answer(reason, unsupported);
    }

    private const string Declared = """
        namespace System.Runtime.InteropServices { [AttributeUsage(AttributeTargets.All)] class UnmanagedCallersOnlyAttribute(string s) : Attribute { public string S => s; } }
        namespace System.Runtime.CompilerServices { [AttributeUsage(AttributeTargets.All)] class IsByRefLikeAttribute(string s) : Attribute { public string S => s; } }
        namespace Other { [AttributeUsage(AttributeTargets.All)] class UnmanagedCallersOnlyAttribute : Attribute { } [AttributeUsage(AttributeTargets.All)] class IsByRefLikeAttribute : Attribute { } }
        public class Outside { [AttributeUsage(AttributeTargets.All)] public class UnmanagedCallersOnlyAttribute : Attribute { } }
        [IsByRefLike("x")] public enum Marked { A, B } [Other.IsByRefLike] public enum Plain { A, B } [IsByRefLike("x")] public struct Held { } [Other.IsByRefLike] public struct Free { }
        """;

    /// <summary>C# refuses to call a method marked for native callers, but only if the attribute is the one of .NET. The runtime throws for every one of that name.</summary>
    [TestMethod]
    [DataRow("[UnmanagedCallersOnly(\"x\")] static int S() => 1; public static int M(int a) => S();", "T::S is generic, synchronized or has another special form", DisplayName = "a call")]
    [DataRow("[UnmanagedCallersOnly(\"x\")] public static int M(int a) => a;", "T::M is generic, synchronized or has another special form", DisplayName = "the method itself")]
    [DataRow("class C { public int V; [UnmanagedCallersOnly(\"x\")] public C() { V = 1; } } public static int M(int a) => new C().V;", "T/C::.ctor is generic, synchronized or has another special form", DisplayName = "a constructor")]
    [DataRow("public static int M(int a) { Func<int> f = [UnmanagedCallersOnly(\"x\")] () => 5; return f(); }", "T/<>c::<M>b__0_0 is generic, synchronized or has another special form", DisplayName = "a lambda")]
    [DataRow("[UnmanagedCallersOnly(\"x\")] static int S() => 1; public static int M(int a) { Func<int> f = S; return f(); }", "T::S is generic, synchronized or has another special form", DisplayName = "a method group")]
    [DataRow("class C { [UnmanagedCallersOnly(\"x\")] public C() { } } class O { public static readonly int F = 5; static readonly C G = new C(); } public static int M(int a) => O.F;", "create an object with T/C::.ctor, and T/C::.ctor does more than fill the new object", DisplayName = "a constructor in an initializer")]
    [DataRow("[UnmanagedCallersOnly(\"x\")] static int S() => 1; public static int M(int a) => a;", null, DisplayName = "a method nobody calls")]
    [DataRow("[Other.UnmanagedCallersOnly] static int S() => 1; public static int M(int a) => S();", null, DisplayName = "the name in another namespace")]
    [DataRow("[Outside.UnmanagedCallersOnly] static int S() => 1; public static int M(int a) => S();", null, DisplayName = "the name in another class")]
    [DataRow("class O { public static readonly int F = 5; static readonly Marked G = Marked.B; } public static int M(int a) => O.F;", "its type needs T/O, a type that may not load", DisplayName = "an enum marked as a ref struct")]
    [DataRow("class O { public static readonly int F = 5; static Marked G; } public static int M(int a) => O.F;", "its type needs T/O, a type that may not load", DisplayName = "the same, never set")]
    [DataRow("class O { public static readonly int F = 5; static readonly Marked[] G = null; } public static int M(int a) => O.F;", "use stsfld (IL offset 7)", DisplayName = "an array of it")]
    [DataRow("class O { public static readonly int F = 5; static readonly object G = new Dictionary<Marked, int>(); } public static int M(int a) => O.F;", "use System.Collections.Generic.Dictionary`2::.ctor (IL offset 6)", DisplayName = "a dictionary of it")]
    [DataRow("class O { public static readonly int F = 5; Marked G; } public static int M(int a) => O.F;", "its type needs T/O, a type that may not load", DisplayName = "in an object")]
    [DataRow("[IsByRefLike(\"x\")] struct O { public static readonly int F = 5; static readonly O[] G = null; } public static int M(int a) => O.F;", "use stsfld (IL offset 7)", DisplayName = "the type of the field in its own initializer")]
    [DataRow("class O { public static readonly int F = 5; static Held? G; } public static int M(int a) => O.F;", "its type needs Held, a type that may not load", DisplayName = "a marked struct in a struct of .NET")]
    [DataRow("struct W { (Held, int) G; } class O { public static readonly int F = 5; W G; } public static int M(int a) => O.F;", "its type needs Held, a type that may not load", DisplayName = "the same in a struct of an object")]
    [DataRow("class O : List<Held> { public static readonly int F = 5; } public static int M(int a) => O.F;", "its type needs Held, a type that may not load", DisplayName = "in the base class")]
    [DataRow("class O : List<Free> { public static readonly int F = 5; static Free? G; } public static int M(int a) => O.F;", null, DisplayName = "structs without the mark")]
    [DataRow("class O { public static readonly int F = 5; static readonly Plain G = Plain.B; static readonly Plain[] H = null; } public static int M(int a) => O.F;", null, DisplayName = "an enum marked in another namespace")]
    public void AttributeThatTheRuntimeReadsCountsWhoeverDeclaresIt(string members, string? reason)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile(members, "using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Runtime.CompilerServices;\n" + Declared, optimization);
            var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
            Expect.Answer(reason, unsupported);
        }
    }

    [TestMethod]
    [DataRow("ref struct Inner { public int V; } public ref struct O { Inner I; Span<int> S; public static readonly int F = 5; }", DisplayName = "a ref struct in a ref struct")]
    public void RefStructMayHoldAConstant(string types)
    {
        var image = Compile("public static int M(int a) => O.F;", "using System;\n" + types);
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
    }

    /// <summary>What a simple class is: the classes an initializer may create.</summary>
    [TestMethod]
    [DataRow("public class C { public int A; public string S; public object O; public C Next; public D Other; public Level L; public int P { get; set; } public virtual int V() => 1; public C(int a) { A = a; } } public class D : E { public override int V() => 3; } public abstract class E { public abstract int V(); } public class F : E { public override int V() => 2; }", "new C(1)", null)]
    [DataRow("public enum Level { Low } public static class Outer { public const int K = 3; public class In { } public delegate int Of(In a); }", "new Outer.In()", null, DisplayName = "nested")]
    [DataRow("public class C : System.IDisposable { public void Dispose() { } }", "new C()", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "an interface")]
    [DataRow("public class C { void X<U>() { } }", "new C()", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "a generic method")]
    [DataRow("public class C { void X<U>() where U : IEquatable<int[,]> { } }", "new C()", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "an array with two dimensions in a constraint")]
    [DataRow("public class C { public List<int> L; }", "new C()", null, DisplayName = "a list in a field")]
    [DataRow("public class C { public int[] A; public Action<C> B; public System.IDisposable D; }", "new C()", null, DisplayName = "an array and types of .NET in fields")]
    [DataRow("public class C { public int[,] A; }", "new C()", "create an object with C::.ctor, which needs a type that is not simple", DisplayName = "an array with two dimensions in a field")]
    [DataRow("public class C { public int? A; }", "new C()", "create an object with C::.ctor, which needs a type that is not simple", DisplayName = "a struct of .NET in a field")]
    [DataRow("public class B { } [StructLayout(LayoutKind.Sequential)] public class C : B { }", "new C()", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "a sequential class on an ordinary one")]
    [DataRow("[StructLayout(LayoutKind.Sequential)] public class C { }", "new C()", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "a sequential class")]
    [DataRow("public record C(int A);", "new C(1)", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "a record")]
    [DataRow("[System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeImport] public class C { }", "new C()", "create an object with C::.ctor, which needs C, a type that is not simple", DisplayName = "a type of the Windows Runtime")]
    [DataRow("public class Outer { Mixed M; public enum In { A } }", "new List<Outer.In>()", "use System.Collections.Generic.List`1::.ctor (IL offset 6)", DisplayName = "an enum in a class that does not load")]
    public void InitializerCreatesOnlySimpleClasses(string types, string created, string? reason)
    {
        const string attribute = "namespace System.Runtime.InteropServices.WindowsRuntime { class WindowsRuntimeImportAttribute : Attribute { } }";
        var unsupported = Next($"static readonly object G = {created};", types: types.Replace("public Level L;", "public Outer2.Level L;", StringComparison.Ordinal) + " public static class Outer2 { public enum Level { Low } } " + attribute);
        Expect.Answer(reason, unsupported);
    }

    /// <summary>The type with the fields may be any other one, as long as nothing speaks against it.</summary>
    [TestMethod]
    [DataRow("class O : IComparable<O>, IDisposable { %; public int CompareTo(O o) => 0; public void Dispose() { } int? N; Pair P; static (Pair, long)? Q; static DateTime D; int[,] A; List<Mixed> L; static T[] X<T>(T a) where T : IEquatable<T> => null; }", null)]
    [DataRow("record O(int A) : First(A) { %; }", null, DisplayName = "a derived record")]
    [DataRow("class O : Wide1 { %; public override Pair2 X() => null; [DllImport(\"x\")] static extern void Y(); [MethodImpl(MethodImplOptions.Synchronized)] void Z() { } }", null, DisplayName = "a covariant result that loads")]
    [DataRow("[StructLayout(LayoutKind.Sequential, Size = 64)] class O { %; }", null, DisplayName = "sequential")]
    [DataRow("struct O { %; public O(int a) { } static O P; static O? Q; }", null, DisplayName = "a struct that holds itself")]
    [DataRow("static class O { %; static void X<U, V>() where U : Pair2, IEquatable<U> where V : U { } }", null, DisplayName = "constraints")]
    [DataRow("class O : Under { %; }", "OfMixed, a type that may not load")]
    [DataRow("class O : OfHuge { %; }", "OfHuge, a type that may not load")]
    [DataRow("class O { %; OfS4 A; static S4 B; }", "S4, a type that may not load")]
    [DataRow("class O { %; static Many B; }", "Many, a type that may not load")]
    [DataRow("class O { %; Locked B; }", "Locked, a type that may not load")]
    [DataRow("class O { %; static void X<U>() where U : Shared { } }", "Shared, a type that may not load")]
    [DataRow("class O : Wide1 { %; public override Shared X() => null; }", "Shared, a type that may not load")]
    [DataRow("class O : Result { %; public override Action<object> Go() => null; }", "OfMixed, a type that may not load")]
    [DataRow("class O { %; [MethodImpl(MethodCodeType = MethodCodeType.Runtime)] extern void X(); }", "O, a type that may not load")]
    [DataRow("class O { %; [MethodImpl(MethodImplOptions.InternalCall)] static extern void X<U>(); }", "O, a type that may not load")]
    [DataRow("[StructLayout(LayoutKind.Sequential)] class O : Pair2 { %; }", "O, a type that may not load")]
    [DataRow("class O : I<A<int>> { %; }", "a generic type of the assembly, which may not load")]
    [DataRow("class O { %; void X<U>() where U : IEquatable<int[,]> { } }", "O, a type that may not load")]
    public void OwnerOfAConstantIsCheckedAsFarAsItGoes(string owner, string? reason)
    {
        var image = Compile("public static int M(int a) => O.F;", $"{Layouts} {(owner[0] == '[' ? owner[..(owner.IndexOf(']', StringComparison.Ordinal) + 1)] + " public" + owner[(owner.IndexOf(']', StringComparison.Ordinal) + 1)..] : "public " + owner).Replace("%;", "public static readonly int F = 5;", StringComparison.Ordinal)}");
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason is null ? null : "its type needs " + reason, unsupported);
    }

    [TestMethod]
    public void OwnerThatMayNotLoadIsRefused()
    {
        Expect.Refused("its type needs O, a type that may not load", Next("[FieldOffset(0)] public object A; [FieldOffset(0)] public int B;", "partial class",
            "[StructLayout(LayoutKind.Explicit)] public partial class O { }"));
        Expect.Accepted(Next("public object A; public int B;"));
        Expect.Accepted(Next("public O(int a) { }", "struct"), "Neighbouring case: a struct.");
    }

    /// <summary>The runtime knows both attributes by their names, also when the assembly declares them itself.</summary>
    [TestMethod]
    [DataRow("namespace System { class ThreadStaticAttribute : Attribute { } }", "[ThreadStatic] public static readonly int F = 5;", "every thread has it for itself")]
    [DataRow("namespace Other { class ThreadStaticAttribute : Attribute { } }", "[Other.ThreadStatic] public static readonly int F = 5;", null, DisplayName = "another attribute of that name")]
    [DataRow("public static class Reach { [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = \"F\")] extern static ref int A(O o); public static void Pre() { A(null) = 7; } }", "public static readonly int F = 5;", "or something can take its address", DisplayName = "an accessor for the field")]
    [DataRow("public static class Reach { [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = \".cctor\")] extern static void A(O o); public static void Pre() { A(null); } }", "public static readonly int F = 5;", "or something can take its address", DisplayName = "an accessor for the static constructor")]
    [DataRow("public static class Reach { [UnsafeAccessor(UnsafeAccessorKind.StaticField)] extern static ref int F(O o); public static void Pre() { F(null) = 7; } }", "public static readonly int F = 5;", "or something can take its address", DisplayName = "an accessor that has the name of the field itself")]
    [DataRow("public static class Reach { [UnsafeAccessor(UnsafeAccessorKind.Field, Name = \"V\")] extern static ref int A(Sized o); }", "public static readonly int F = 5;", null, DisplayName = "an accessor for another field")]
    public void AttributeCountsByItsName(string types, string constant, string? reason)
    {
        var unsupported = Next("", "class", types, constant);
        Expect.Answer(reason, unsupported);
    }

    private const string StoredOtherwise = "outside the profile is every static field but a readonly one with a constant or a new object: not exactly one instruction of the assembly stores to it, or something can take its address.";

    /// <summary>Another method of the assembly names the field with an instruction for the fields of objects, which ignores the object, or takes its token (ECMA-335 III.4.10 to III.4.17). No compiler writes that.</summary>
    [TestMethod]
    [DataRow("static void P(Cell c) { c.A = 9; }", ILOpCode.Stfld)]
    [DataRow("static int S(ref int a) => a; static int P(Cell c) => S(ref c.A);", ILOpCode.Ldflda)]
    [DataRow("static int P(Cell c) => c.A;", ILOpCode.Ldfld)]
    [DataRow("static object P(Cell c) => typeof(Cell);", ILOpCode.Ldtoken)]
    [DataRow("static int S(ref int a) => a; static int P(Cell c) => S(ref Counter.Total);", ILOpCode.Ldsflda)]
    [DataRow("static void P(Cell c) => Counter.Total = 9;", ILOpCode.Stsfld)]
    [DataRow("static int P(Cell c) => Counter.Total;", ILOpCode.Ldsfld, true, DisplayName = "a load")]
    [DataRow("static int P(Cell c) => 0x02000001;", ILOpCode.Ldc_i4, true, DisplayName = "a number that looks like the token")]
    public void FieldThatAnotherMethodCanWriteIsNoConstant(string method, ILOpCode code, bool accepted = false)
    {
        foreach (var field in new[] { "int F = 7", "Kept F = new Kept()", "string F = \"a\"" })
        {
            var type = field.Split(' ')[0];
            var image = Compile($"public static {type} M(int a) => O.F; {method}", $"{Types} public class Kept {{ }} public class O {{ public static readonly {field}; }}");
            Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number), "Neighbouring case: the method names another field.");

            var unsupported = TestAssemblies.Refusal(TestAssemblies.WithInstruction(image, TestImage.Method(image, "P"), code, code, TestImage.Field(image, "F", "O")), [], texts: IrText.Number);
            Assert.AreEqual(accepted ? null : "T::M uses the static field O::F; " + StoredOtherwise, unsupported, field);
        }
    }

    /// <summary>
    /// A reference to a member can name a field of the assembly itself: with its own name as the assembly, or with that of a library in which the type once was and which forwards it today.
    /// C# compiles both like any other reference if it gets the library as it was.
    /// </summary>
    [TestMethod]
    [DataRow("Lib::Its.O.F = 9;", "Its.O", true, DisplayName = "a store")]
    [DataRow("S(ref Lib::Its.O.F);", "Its.O", true, DisplayName = "the address")]
    [DataRow("a = Lib::Its.O.F;", "Its.O", true, DisplayName = "a load")]
    [DataRow("Lib::Its.O.In.F = 9;", "Its.O.In", true, DisplayName = "a store to a field of a nested type")]
    [DataRow("Lib::Its.O.In.F = 9;", "Its.O", false, DisplayName = "a store to a field of the type in it")]
    [DataRow("Lib::Its.O.F = 9;", "Its.O.In", false, DisplayName = "a store to a field of the type around it")]
    [DataRow("Lib::Its.O.G = 9;", "Its.O", false, DisplayName = "a store to another field")]
    [DataRow("Lib::Its.P.F = 9;", "Its.O", false, DisplayName = "a store to another type")]
    [DataRow("Lib::Its.Box<int>.F = 9;", "Its.O", false, DisplayName = "a store to a generic type")]
    [DataRow("Its.Q.F = 9;", "Its.O", false, DisplayName = "a store to another type of the assembly")]
    [DataRow("Its.Cube<int>.F = 9;", "Its.O", false, DisplayName = "a store to a generic type of the assembly")]
    public void ReferenceThatCanNameTheFieldIsAStore(string statement, string type, bool refused)
    {
        foreach (var library in new[] { "Facade", "Extract" })
        {
            Assert.AreEqual(refused ? $"T::M uses the static field {type.Replace("O.", "O/", StringComparison.Ordinal)}::F; {StoredOtherwise}" : null, TestAssemblies.Refusal(Forwarded(statement, type, library), [], texts: IrText.Number), library);
        }
    }

    /// <summary>The same with instructions and references that C# does not write.</summary>
    [TestMethod]
    [DataRow(ILOpCode.Stfld)]
    [DataRow(ILOpCode.Ldflda)]
    [DataRow(ILOpCode.Ldsflda)]
    [DataRow(ILOpCode.Ldtoken)]
    public void InstructionDoesNotMatterForAReference(ILOpCode to)
    {
        byte[] Image(string type)
        {
            var image = Forwarded($"Lib::Its.{type}.F = 9;", "Its.O", "Facade");
            return TestAssemblies.WithInstruction(image, TestImage.Method(image, "P"), ILOpCode.Stsfld, to);
        }

        Assert.AreEqual("T::M uses the static field Its.O::F; " + StoredOtherwise, TestAssemblies.Refusal(Image("O"), [], texts: IrText.Number));
        Expect.Accepted(TestAssemblies.Refusal(Image("P"), [], texts: IrText.Number), "Neighbouring case: a field of another type.");
    }

    /// <summary>Behind a reference can also stand a type of the assembly itself or a specification of one that is not generic. What it means is not looked at.</summary>
    [TestMethod]
    public void ReferenceWithAnotherParentIsAStore()
    {
        var image = Forwarded("Its.Cube<int>.F = new int[a, a].Length;", "Its.O", "Facade");
        Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number), "Neighbouring case: the parent is a generic type.");

        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var type = md.TypeDefinitions.Single(t => md.GetString(md.GetTypeDefinition(t).Name) == "O");
        var array = Enumerable.Range(1, md.GetTableRowCount(TableIndex.TypeSpec)).Select(MetadataTokens.TypeSpecificationHandle)
            .Single(t => md.GetBlobReader(md.GetTypeSpecification(t).Signature).ReadSignatureTypeCode() == SignatureTypeCode.Array);
        foreach (var parent in new EntityHandle[] { type, array })
        {
            Assert.AreEqual("T::M uses the static field Its.O::F; " + StoredOtherwise, TestAssemblies.Refusal(TestAssemblies.WithParent(image, "F", parent), [], texts: IrText.Number));
        }
    }

    /// <summary>The same holds for the fields in which C# keeps the object of its lambdas and the delegate (ADR-05).</summary>
    [TestMethod]
    [DataRow("<>9")]
    [DataRow("<>9__0_0")]
    public void CacheOfALambdaThatAnotherMethodCanWriteIsRefused(string field)
    {
        var image = Compile("public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } static void P(Cell c) { c.Next = null; }", Types);
        Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number), "Neighbouring case: the method writes a field of an object.");
        Assert.AreEqual($"T::M uses the static field T/<>c::{field}; outside the profile is every static field but a readonly one with a constant or a new object: "
            + (field == "<>9" ? "not exactly one instruction of the assembly stores to it, or something can take its address." : "it is not readonly."),
            TestAssemblies.Refusal(TestAssemblies.WithInstruction(image, TestImage.Method(image, "P"), ILOpCode.Stfld, ILOpCode.Stfld, TestImage.Field(image, field, "<>c")), [], texts: IrText.Number));
    }

    /// <summary>
    /// The instructions for the fields of objects take a static field as well: the runtime ignores the object, does not look whether it is null, and uses the one place all objects share
    /// (ECMA-335 III.4.10, III.4.11 and III.4.28). The model has a place for every object. No compiler writes that; here the flag of a field C# uses in the ordinary way is changed.
    /// </summary>
    [TestMethod]
    [DataRow("int {0}(int a) => new Cell().A;", "Cell", "A", ILOpCode.Ldfld)]
    [DataRow("int {0}(int a) {{ Cell c = null; return a > 0 ? c.A : 0; }}", "Cell", "A", ILOpCode.Ldfld, DisplayName = "ldfld without an object")]
    [DataRow("int {0}(Point a) => a.X;", "Point", "X", ILOpCode.Ldfld, DisplayName = "ldfld with a struct")]
    [DataRow("int {0}(int a) {{ new Cell().A = 5; return a; }}", "Cell", "A", ILOpCode.Stfld)]
    [DataRow("int {0}(int a) => new Last().Maybe.HasValue ? a : 0;", "Last", "Maybe", ILOpCode.Ldflda)]
    public void StaticFieldIsNoFieldOfAnObject(string method, string type, string field, ILOpCode code)
    {
        var types = Types.Replace("class Last : Sub {", "class Last : Sub { public int? Maybe;", StringComparison.Ordinal);
        foreach (var name in new[] { "M", "P" })
        {
            var written = "public static " + string.Format(System.Globalization.CultureInfo.InvariantCulture, method, name);
            var image = Compile(name == "M" ? written : $"public static int M({(type == "Point" ? type : "int")} a) => P(a); {written}", types);
            Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number), "Neighbouring case: every object has the field.");

            // The instruction the row is about is really there.
            var token = TestImage.Field(image, field, type);
            _ = TestAssemblies.WithInstruction(image, TestImage.Method(image, name), code, code, token);
            Assert.AreEqual($"T::{name} uses the static field {type}::{field} as a field of an object; that is outside the profile.",
                TestAssemblies.Refusal(TestAssemblies.WithFieldFlag(image, token, FieldAttributes.Static), [], texts: IrText.Number));
        }
    }

    /// <summary>The other way round the runtime does not run the method (ECMA-335 III.4.14 and III.4.30).</summary>
    [TestMethod]
    [DataRow("public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); }", "<>c", "<>9__0_0", "T::M uses T/<>c::<>9__0_0, a field of an object, as a static field; that is not valid code.")]
    [DataRow("public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); }", "<>c", "<>9",
        "T::M uses the static field T/<>c::<>9__0_0; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.", DisplayName = "the field a static constructor writes")]
    [DataRow("public static int M(int a) => O.F;", "O", "F", "T::M uses O::F, a field of an object, as a static field; that is not valid code.")]
    [DataRow("public static int M(int a) => O.F;", "<>c", "<>9",
        "T::M uses the static field O::F; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type use O/<>c::<>9 before it has its value (IL offset 6), so they may throw or run other code.",
        DisplayName = "the field of a lambda in the same initializer")]
    public void FieldOfAnObjectIsNoStaticField(string method, string type, string field, string refused)
    {
        var image = Compile(method, Types + $"public class O {{ public static readonly int F = 5; {(method.Contains("O.F", StringComparison.Ordinal) ? "static readonly Func<int, int> G = x => x + 1;" : "")} }}");
        Expect.Accepted(TestAssemblies.Refusal(image, [], texts: IrText.Number), "Neighbouring case: a static field.");
        Assert.AreEqual(refused, TestAssemblies.Refusal(TestAssemblies.WithFieldFlag(image, TestImage.Field(image, field, type), FieldAttributes.Static), [], texts: IrText.Number));
    }

    /// <summary>An assembly with the type <paramref name="type"/> and its field F, whose other method uses a library that has the type as well.</summary>
    private static byte[] Forwarded(string statement, string type, string library)
    {
        var lib = TestAssemblies.Compile(library, "namespace Its { public class O { public static int F, G; public class In { public static int F; } } public class P { public static int F; } public class Box<X> { public static int F; } }");
        return TestAssemblies.Compile("Extract", $$"""
            extern alias Lib;
            namespace Its
            {
                public class O { public static readonly int F = 7; public class In { public static readonly int F = 7; } }
                public class Q { public static int F; }
                public class Cube<X> { public static int F; }
            }
            public static class T { public static int M(int a) => {{type}}.F; static void S(ref int a) { } static void P(int a) { {{statement}} } }
            """, references: lib);
    }

    /// <summary>What a library declares is in another file; only its enums are read there.</summary>
    [TestMethod]
    [DataRow("static Lib.Bad G;", "its type needs a type of a library outside of .NET, which may not load")]
    [DataRow("static readonly object G = new Holds(); class Holds { Lib.Bad B; }", "create an object with O/Holds::.ctor, which needs a type that is not simple")]
    [DataRow("static readonly object G = new Child(); class Child : Lib.Base { }", "create an object with O/Child::.ctor, which needs O/Child, a type that is not simple")]
    [DataRow("static readonly object G = new Has(); class Has : Lib.IBase { }", "create an object with O/Has::.ctor, which needs O/Has, a type that is not simple")]
    [DataRow("static readonly object G = new Takes(null); class Takes { public Takes(Lib.Base b) { } }", "create an object with O/Takes::.ctor, and O/Takes::.ctor needs a type that is not simple")]
    [DataRow("static readonly List<Lib.Base> G = new();", "use System.Collections.Generic.List`1::.ctor (IL offset 6)")]
    [DataRow("static readonly Lib.Base G = null;", "use stsfld (IL offset 7)")]
    [DataRow("static readonly Func<Lib.Bad> G = () => default;", "use O/<>c::<>9 before it has its value (IL offset 6)")]
    [DataRow("static readonly object G = new Asks(); class Asks { void X<U>() where U : Lib.Base { } }", "create an object with O/Asks::.ctor, which needs O/Asks, a type that is not simple")]
    [DataRow("static readonly object G = new Names(); class Names { Lib.Base B; }", "create an object with O/Names::.ctor, which needs a type that is not simple", DisplayName = "a field that nobody writes")]
    [DataRow("static readonly Lib.Tone G = Lib.Tone.High; static Lib.Base B; static Lib.Tone C;", null, DisplayName = "a constant of an enum, and a field that nobody writes")]
    [DataRow("static readonly List<Lib.Tone> G = new();", "use System.Collections.Generic.List`1::.ctor (IL offset 6)", DisplayName = "a list of an enum, with a type around it that is not known")]
    public void TypeOfALibraryIsNotKnownToLoad(string field, string? reason)
    {
        var library = TestAssemblies.Compile("Lib", "namespace Lib { public class Base { } public interface IBase { } public struct Bad { public int V; } public enum Tone { Low, High } }");
        var image = TestAssemblies.Compile("App", $"using System; using System.Collections.Generic; public static class T {{ public static int M(int a) => O.F; }} public class O {{ public static readonly int F = 5; {field} }}", references: library);
        using var directory = TestAssemblies.Beside(library);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), [], new Dictionary<string, ProgramKind> { ["Lib.Tone"] = ProgramKind.Int32 }, beside: directory.Path).Unsupported;
        Expect.Answer(reason, unsupported);
    }

    [TestMethod]
    [DataRow(100, null)]
    [DataRow(101, "use stsfld (IL offset 7)")]
    public void TypeArgumentsStandInEachOtherOnlySoDeep(int depth, string? reason)
    {
        var unsupported = Next($"static readonly {string.Concat(Enumerable.Repeat("List<", depth))}int{new string('>', depth)} G = null;");
        Expect.Answer(reason, unsupported);
    }

    /// <summary>What a struct of .NET takes is not known here; it counts as 128 bytes, and 64 more for its place.</summary>
    [TestMethod]
    [DataRow(166, null)]
    [DataRow(167, "its type needs Wide2, a type that may not load")]
    public void StructsOfTheFrameworkCountAsLarge(int fields, string? reason)
    {
        var unsupported = Next("static Wide2 G;", types: $"public struct Wide2 {{ {string.Concat(Enumerable.Range(0, fields).Select(i => $"System.Text.Rune R{i};"))} }}");
        Expect.Answer(reason, unsupported);
    }

    [TestMethod]
    [DataRow(100, 1, null)]
    [DataRow(101, 1, "create an object with Much::.ctor, and Much::.ctor does more than fill the new object")]
    [DataRow(1, 6000, null)]
    [DataRow(1, 7000, "use jumps, protected regions, local variables or a special form", DisplayName = "21 000 instructions")]
    public void CodeBeyondTheLimitsOfTheRuntimeIsRefused(int parameters, int objects, string? reason)
    {
        var arguments = string.Join(", ", Enumerable.Repeat("1", parameters));
        var unsupported = Next(string.Concat(Enumerable.Range(0, objects).Select(i => $"static readonly object G{i} = new Much({arguments});")),
            types: $"public class Much {{ public Much({string.Join(", ", Enumerable.Range(0, parameters).Select(i => "int p" + i))}) {{ }} }}");
        Expect.Answer(reason, unsupported);
    }

    /// <summary>The runtime takes only so many members, and a long chain of base classes ends its process.</summary>
    [TestMethod]
    [DataRow(1, 99, null)]
    [DataRow(1, 100, "create an object with C100::.ctor, which needs C0, a type that is not simple", DisplayName = "101 classes in a row")]
    [DataRow(4000, 1, null)]
    [DataRow(4000, 2, "create an object with C2::.ctor, which needs C0, a type that is not simple", DisplayName = "12 000 fields in three classes")]
    public void TypeWithMoreThanACompilerIsMeantForIsRefused(int fields, int bases, string? reason)
    {
        var body = string.Concat(Enumerable.Range(0, fields).Select(i => $"static int V{i};"));
        var chain = string.Join("\n", Enumerable.Range(0, bases + 1).Select(i => $"public class C{i} {(i == 0 ? "" : ": C" + (i - 1))} {{ {body} }}"));
        var unsupported = Next($"static readonly object G = new C{bases}();", types: chain);
        Expect.Answer(reason, unsupported);
    }

    /// <summary>All lambdas without captured variables of a class stand in one class of the compiler; one can keep it from loading.</summary>
    [TestMethod]
    [DataRow("MethodImplOptions.InternalCall", "it is not readonly")]
    [DataRow("MethodImplOptions.Unmanaged", "it is not readonly")]
    [DataRow("MethodImplOptions.NoInlining", null)]
    public void AnotherLambdaCanSpoilTheClassOfALambda(string option, string? reason)
    {
        var image = Compile($"public static int M(int a) {{ Func<int, int> f = x => x + 1; return f(a); }} static object Z() {{ Func<int> g = [MethodImpl({option})] () => 7; return g; }}", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason, unsupported);
    }

    /// <summary>.NET hands out the fields in which C# keeps delegates as well; their names are known.</summary>
    [TestMethod]
    [DataRow("Name = \"<>9__0_0\"", "UnsafeAccessorKind.StaticField", "it is not readonly")]
    [DataRow("Name = \"<>9\"", "UnsafeAccessorKind.StaticField", "it is not readonly", DisplayName = "the object of the lambdas")]
    [DataRow("Name = \".cctor\"", "UnsafeAccessorKind.StaticMethod", "it is not readonly", DisplayName = "the static constructor")]
    [DataRow("Name = \"Other\"", "UnsafeAccessorKind.StaticField", "it is not readonly", DisplayName = "another static field")]
    [DataRow("Name = \"<>9__0_0\\0x\"", "UnsafeAccessorKind.StaticField", "it is not readonly", DisplayName = "a name that the runtime reads only in part")]
    [DataRow("Name = \"_target\"", "UnsafeAccessorKind.Field", null, DisplayName = "a field of an object")]
    public void CacheOfADelegateThatAnAccessorReachesIsRefused(string name, string kind, string? reason)
    {
        var image = Compile($"public static int M(int a) {{ Func<int, int> f = x => x + 1; return f(a); }} [UnsafeAccessor({kind}, {name})] extern static ref Func<int, int> A([UnsafeAccessorType(\"T+<>c\")] object o);", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason, unsupported);
    }

    /* Types that do not load (ADR-30, issue 130) */

    /// <summary>
    /// What a method needs beside its own code. The runtime has to agree in both directions: a method that is refused throws there, one that is accepted does not. The bad path is one
    /// among others, as in the rule that was proven although it is false.
    /// </summary>
    [TestMethod]
    [DataRow("class H { public Mixed V; public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "a struct in a new object")]
    [DataRow("class H { public Pair V; public int N; } static int R() => new H().N;", null, DisplayName = "the same with a struct that loads")]
    [DataRow("class H : OfMixed { public int N; } static int R() => new H().N;", "needs OfMixed, a type that may not load", DisplayName = "in the base class")]
    [DataRow("static int R() { Mixed m = default; return m.I; }", "Mixed is not an ordinary class without type parameters", DisplayName = "a variable")]
    [DataRow("static int S(Mixed m) => m.I; static int R() => S(default);", "needs Mixed, a type that may not load", DisplayName = "a parameter")]
    [DataRow("static Mixed S() => default; static int R() => S().I;", "Mixed is not an ordinary class without type parameters", DisplayName = "a result")]
    [DataRow("class H { public static Mixed V; public static int N() => 0; } static int R() => H.N();", "needs Mixed, a type that may not load", DisplayName = "a static field of the class with the method")]
    [DataRow("class H { public static void X<U>() where U : Shared { } public static int N() => 0; } static int R() => H.N();", "needs Shared, a type that may not load", DisplayName = "a constraint in the class with the method")]
    [DataRow("class H { [MethodImpl(MethodImplOptions.InternalCall)] static extern void X<U>(); public static int N() => 0; } static int R() => H.N();", "T/H::X has metadata flags the model does not know (0x1000)", DisplayName = "a generic method of the runtime beside it")]
    [DataRow("class H : Wide1 { public override Shared X() => null; public int N; } static int R() => new H().N;", "needs Shared, a type that may not load", DisplayName = "a covariant result")]
    [DataRow("class H : Wide1 { public override Pair2 X() => null; public int N; } static int R() => new H().N;", null, DisplayName = "one that loads")]
    [DataRow("[StructLayout(LayoutKind.Sequential)] class H : Pair2 { public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "a sequential class on an ordinary one")]
    [DataRow("class H { public Huge A, B, C; public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "a size of a gigabyte")]
    [DataRow("class H { public Many A; public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "an inline array")]
    [DataRow("class H { public Locked A; public int N; } static int R() => new H().N;", "Locked::X has metadata flags the model does not know (0x20)", DisplayName = "a synchronized method in a struct")]
    [DataRow("class H { public class In { public int N; } Mixed M; } static int R() => new H.In().N;", "needs T/H, a type that may not load", DisplayName = "the class around the class")]
    [DataRow("class H : I<A<int>> { public int N; } static int R() => new H().N;", "needs A`1, a type that may not load", DisplayName = "an endless generic interface")]
    [DataRow("static int R() => new Shared[3].Length - 3;", "needs Shared, a type that may not load", DisplayName = "a new array of a class")]
    [DataRow("static int R() => new Pair2[3].Length - 3;", null, DisplayName = "one of a class that loads")]
    [DataRow("static int R() => Array.Empty<Shared>().Length;", "needs Shared, a type that may not load", DisplayName = "an empty array of a class")]
    [DataRow("static int R() => Array.Empty<Pair2>().Length;", null, DisplayName = "an empty one of a class that loads")]
    [DataRow("struct Q<X> { public X A, B, C, D; } static int R() => Array.Empty<Q<Q<Q<Q<Q<Q<Q<Q<int>>>>>>>>[]>().Length;", "needs a generic type of the assembly with a type argument that is large or may not load", DisplayName = "an array of a generic struct in itself")]
    [DataRow("[InlineArray(12)] struct Q<X> { X v; } class H { Q<Q<Q<Q<Q<Q<Q<Q<int>>>>>>>> V; public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "a field with a generic inline array in itself")]
    [DataRow("struct Q<X> { public X A, B, C, D, E, F, G, H; } static int S(Q<Q<Q<Q<int>>>> a, Q<Q<Q<Q<int>>>> b, Q<Q<Q<Q<int>>>> c, Q<Q<Q<Q<int>>>> d, Q<Q<Q<Q<int>>>> e) => 0; static int R() => S(default, default, default, default, default);", "needs a generic type of the assembly with a type argument that is large or may not load", DisplayName = "arguments of a generic struct in itself")]
    [DataRow("struct Q<X> { public X A, B; } class H { Q<Q<Q<int>>> V; public int N; } static int R() => new H().N;", null, DisplayName = "a small generic struct in itself")]
    [DataRow("static int R() { object o = null; return o is Shared ? 1 : 0; }", "The fields of Shared have an explicit or extended layout", DisplayName = "a test for a class")]
    [DataRow("static int R() { Func<int> f = () => { Mixed m = default; return m.I; }; return f(); }", "Mixed is not an ordinary class without type parameters", DisplayName = "a variable of a lambda")]
    [DataRow("class H { public Shared S; public List<Mixed> L; public int N; } static int R() => new H().N;", null, DisplayName = "classes in fields that nobody touches")]
    [DataRow("class B<X> : IEquatable<B<X>> { public X V; public B<X> Next; public bool Equals(B<X> o) => true; } struct P<X> { public X V; public X W; } class H : IEquatable<B<int>> { public P<long> Q; public B<int> C; public int[,] A; public int N; public bool Equals(B<int> o) => o == null; } static int S(B<string> b) => 0; static int R() => new H().N + S(null);", null, DisplayName = "generic types of the assembly that need no others")]
    [DataRow("class B<X> : IEquatable<B<List<X>>> { public bool Equals(B<List<X>> o) => true; } class H : B<int> { public int N; } static int R() => new H().N;", "needs T/B`1, a type that may not load", DisplayName = "a generic class that grows")]
    [DataRow("class B<X> { public X V; } class C<K, V> : B<KeyValuePair<K, V>> where V : IEquatable<List<K>> { } class E : IEquatable<List<int>> { public bool Equals(List<int> o) => true; } class D : C<int, E> { public static int N() => 0; } static int S(D d) => d == null ? 0 : 1; static int R() => D.N() + S(null);", null, DisplayName = "a generic class that puts an argument together once")]
    [DataRow("interface IK<X> { } struct A<X> : IK<X[]> { X[] v; } struct H { A<H> a; public int N; } static int S(H h) => h.N; static int R() => S(default);", null, DisplayName = "a struct with such an interface")]
    [DataRow("class A<X> : IEquatable<B<X[]>> { public int N; public bool Equals(B<X[]> o) => true; } class B<X> : IEquatable<A<X>> { public bool Equals(A<X> o) => true; } static int S(A<int> a) => 0; static int R() => S(null);", "needs T/A`1, a type that may not load", DisplayName = "two generic classes that grow by way of each other")]
    [DataRow("unsafe struct Ptr<X> where X : unmanaged { X* p; delegate*<X, void> f; } unsafe struct H { Ptr<H> a; Ptr<H> b; public int N; } static int S(H h) => h.N; static int R() => S(default);", null, DisplayName = "a struct with addresses of itself")]
    [DataRow("unsafe struct Ptr<X> where X : unmanaged { X* p; } struct H { Ptr<Q> a; public int N; } struct Q { Ptr<H> a; } static int S(H h) => h.N; static int R() => S(default);", "needs T/H, a type that may not load", DisplayName = "two structs with addresses of each other")]
    [DataRow("class B<X> where X : List<Mixed> { } class H : B<List<Mixed>> { public int N; } static int R() => new H().N;", "needs Mixed, a type that may not load", DisplayName = "a constraint of a generic class")]
    [DataRow("struct P<X> { public X V; } class H { public P<Mixed> Q; public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "a type argument")]
    [DataRow("struct A<X> { X[] v; } struct H { A<H?> a; public int N; } static int S(H h) => h.N; static int R() => S(default);", "needs T/H, a type that may not load", DisplayName = "a struct that holds itself as a type argument")]
    [DataRow("struct A<X> { X[] v; } struct H { A<Q> a; public int N; } struct Q { H h; } static int S(H h) => h.N; static int R() => S(default);", "needs T/H, a type that may not load", DisplayName = "by way of another struct")]
    [DataRow("struct A<X> { X[] v; } struct G<X> { A<G<int>> f; } class H { G<long> g; public int N; } static int R() => new H().N;", "needs T/G`1, a type that may not load", DisplayName = "a generic struct with an instance of itself")]
    [DataRow("struct A<X> { X[] v; } struct H { A<H> a; A<H[]> b; List<H?> c; static A<H?> d; public int N; } static int S(H h) => h.N; static int R() => S(default);", null, DisplayName = "a struct that holds itself without harm")]
    [DataRow("interface I2<out X> { static void Of<U>(U x) where U : X { } } class H : I2<object> { public int N; } static int R() => new H().N;", "needs T/I2`1, a type that may not load", DisplayName = "a constraint with a variant type parameter")]
    [DataRow("interface I2<X> { static void Of<U>(U x) where U : X { } } class H : I2<object> { public int N; } static int R() => new H().N;", null, DisplayName = "one that is not variant")]
    [DataRow("unsafe struct B { fixed byte b[30000]; } static int S(B a, B b, B c, B d) => 0; static int R() => S(default, default, default, default);", "has or passes arguments of more than 32000 bytes together", DisplayName = "arguments of 120 000 bytes")]
    [DataRow("static int[] Table = { 1, 2, 3, 4, 5 }; static int S(object o) => o switch { null => 0, Pair2 => 1 }; static int R() => S(null);", null, DisplayName = "a switch without a default next to a table")]
    [DataRow("abstract record E<X>(X Id); sealed record H(int Id, int N) : E<int>(Id); static int S(H h) => h is null ? 0 : h.N; static int R() => S(null);", null, DisplayName = "a record with a generic base")]
    [DataRow("struct Opt<X> { public X V; public bool Has; } class Cache<X> { public X V; } class H { Cache<Opt<Opt<int>>> A; Opt<KeyValuePair<string, (int, int)>> B; (int, (int, (int, int))) C; public int N; } static int R() => new H().N;", null, DisplayName = "generic types with structs in them")]
    [DataRow("[StructLayout(LayoutKind.Explicit)] struct Color { [FieldOffset(0)] public uint All; [FieldOffset(3)] public byte Alpha; } [InlineArray(4)] struct Four { int a; } class H { Color C; Four F; public int N; } static int R() => new H().N;", null, DisplayName = "numbers that share their bytes, and a small inline array")]
    [DataRow("struct Kids { ReadOnlyMemory<Kids> K; } class H { ReadOnlyMemory<Pair> M; Kids K; public int N; } static int R() => new H().N;", null, DisplayName = "structs of .NET")]
    [DataRow("class X : InvalidOperationException { public Mixed M; } static int S(int a) { try { if (a > 0) throw new InvalidOperationException(); return 0; } catch (X) { return 1; } catch (InvalidOperationException) { return 0; } } static int R() => S(1);", "needs T/X, a type that may not load", DisplayName = "the type of a catch")]
    [DataRow("class X : InvalidOperationException { public Mixed M; } static int S(int a) { try { if (a > 0) throw new InvalidOperationException(); return 0; } catch (Exception e) when (e is X) { return 1; } catch (InvalidOperationException) { return 0; } } static int R() => S(1);", "needs T/X, a type that may not load", DisplayName = "a type in a filter")]
    [DataRow("class X : InvalidOperationException { public Pair M; } static int S(int a) { try { if (a > 0) throw new InvalidOperationException(); return 0; } catch (X) when (a > 1) { return 1; } catch (InvalidOperationException) { return 0; } } static int R() => S(1);", null, DisplayName = "a catch of a type that loads")]
    [DataRow("class Pool<X> { [StructLayout(LayoutKind.Explicit)] public struct Tag { [FieldOffset(0)] public long All; [FieldOffset(0)] public int Index; } } static int S(List<Pool<int>.Tag> t) => 0; static int R() => S(null);", "needs T/Pool`1/Tag, a type that may not load", DisplayName = "an explicit layout in a generic type")]
    [DataRow("unsafe struct B { fixed byte b[31000]; } static int S(Func<B, B, B, B, int> f) => f == null ? 0 : f(default, default, default, default); static int R() => S(null);", "has or passes arguments of more than 32000 bytes together", DisplayName = "arguments of a delegate")]
    [DataRow("interface ISpec<in X> { ISpec<U> And<U>(ISpec<U> o) where U : X; } static int S(ISpec<string> s) => 0; static int R() => S(null);", null, DisplayName = "a constraint of an instance method with a variant type parameter")]
    [DataRow("[StructLayout(LayoutKind.Explicit)] unsafe struct Union { [FieldOffset(0)] public float F; [FieldOffset(0)] public int I; [FieldOffset(8)] public Guid G; [FieldOffset(8)] public void* P; [FieldOffset(8)] public Two T; } struct Two { public double A; public nint B; } unsafe struct Tree { Tree** Kids; Union U; delegate* unmanaged<void*, int> F; } class H { Tree T; public int N; } static int R() => new H().N;", null, DisplayName = "structs for native code")]
    [DataRow("ref struct Ref { public int V; } static int S(Func<Ref, int> f) => 0; static int R() => S(null);", null, DisplayName = "a ref struct as the argument of a delegate")]
    [DataRow("class Cache<X> { X V; } struct Money { TimeSpan A; Range? B; Index C; string D; } class H { Cache<Money> A; Cache<Range?> B; Cache<(Money, Half?)> C; public int N; } static int R() => new H().N;", null, DisplayName = "small structs of .NET in generic types")]
    [DataRow("class H { public static int N(int[,] a) => 0; } static int R() => H.N(null);", null, DisplayName = "an array with two dimensions")]
    [DataRow("class H { void X<U>() where U : IEquatable<int[,]> { } public int N; } static int R() => new H().N;", "needs T/H, a type that may not load", DisplayName = "one in a constraint")]
    [DataRow("class H : IComparable<H> { public int CompareTo(H o) => 0; public DateTime D; public int? Q; public (int, long) T; public int N; } static int R() => new H().N;", null, DisplayName = "an ordinary class")]
    public void MethodThatNeedsATypeTheRuntimeDoesNotLoadIsRefused(string members, string? reason)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile($"{members} public static int M(int a) => a == 7 ? R() : 0;", Layouts, optimization);
            var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
            Expect.Answer(reason, unsupported);
            var method = TestImage.Load(image).GetType("T")!.GetMethod("M")!;
            if (reason is null)
            {
                Assert.AreEqual(0, method.Invoke(null, [7]));
            }
            else
            {
                Assert.IsTrue(Assert.ThrowsExactly<TargetInvocationException>(() => method.Invoke(null, [7])).InnerException is TypeLoadException or BadImageFormatException or InvalidProgramException);
            }
        }
    }

    [TestMethod]
    [DataRow(100, null)]
    [DataRow(101, "T::S has more than 100 parameters; that is outside the profile.")]
    public void MethodWithMoreParametersThanTheRuntimeIsSureToTakeIsRefused(int parameters, string? reason)
        => Assert.AreEqual(reason, Extract($"static int S({string.Join(", ", Enumerable.Range(0, parameters).Select(i => "int p" + i))}) => 1; public static int M(int a) => S({string.Join(", ", Enumerable.Repeat("a", parameters))});").Unsupported);

    /// <summary>C# sees no cycle, because an immutable array holds its entries behind a reference. The runtime loads the first two and not the third, in which the entry is put together.</summary>
    [TestMethod]
    [DataRow("public struct H { ImmutableArray<H> A; public int N; }", null)]
    [DataRow("public struct H { P<H> A; } public struct P<X> { X[] A; }", null)]
    [DataRow("public struct H { P<H> A; } public struct P<X> { ImmutableArray<KeyValuePair<string, X>> A; }", "needs H, a type that may not load")]
    public void StructThatHoldsItselfBehindAReferenceLoadsOnlyInSomeForms(string types, string? reason)
    {
        var image = TestAssemblies.Compile("Kept", $"using System.Collections.Generic; using System.Collections.Immutable; {types} public static class T {{ static int S(List<H> t) => 0; static int R() => S(null); public static int M(int a) => a == 7 ? R() : 0; }}",
            references: File.ReadAllBytes(typeof(System.Collections.Immutable.ImmutableArray).Assembly.Location));
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason, unsupported);
        var method = TestImage.Load(image).GetType("T")!.GetMethod("M")!;
        if (reason is null)
        {
            Assert.AreEqual(0, method.Invoke(null, [7]));
        }
        else
        {
            Assert.IsInstanceOfType<TypeLoadException>(Assert.ThrowsExactly<TargetInvocationException>(() => method.Invoke(null, [7])).InnerException);
        }
    }

    /// <summary>What grows a second time, by more than twice, or in the field of a struct is refused without need: how large its instances get is not followed.</summary>
    [TestMethod]
    [DataRow("class B<X> { } class C<X> : B<List<X>> { } class H : C<int> { public static int N() => 0; }", null)]
    [DataRow("class B<X> { } class C<X> : B<List<X>> { } class D<X> : C<List<X>> { } class H : D<int> { public static int N() => 0; }", "needs T/D`1, a type that may not load")]
    [DataRow("class B<X> { } class C<X> : B<(X, X, X)> { } class H : C<int> { public static int N() => 0; }", "needs T/C`1, a type that may not load")]
    [DataRow("struct B<X> { X V; } struct C<X> { B<(X, X)> V; } class H { C<int> V; public static int N() => 0; }", "needs T/H, a type that may not load")]
    [DataRow("class A<X> { } class B<X> { } class C<X> : B<A<List<X>>> { } class H : C<int> { public static int N() => 0; }", "needs T/C`1, a type that may not load")]
    public void TypeThatPutsAnArgumentTogetherPassesOnlyOnce(string types, string? reason)
    {
        var image = Compile($"{types} public static int M(int a) => a == 7 ? H.N() : 0;", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason, unsupported);
        Assert.AreEqual("0", TestAssemblies.Run(image, [], 7));
    }

    /// <summary>
    /// Each type names the next one with two different type arguments, so that every further type doubles the number of instances. With 22 structs the runtime ends the process, with 12 interfaces it did not
    /// come to an end; so only the accepted ones run here.
    /// </summary>
    [TestMethod]
    [DataRow("struct", 6, true)]
    [DataRow("struct", 7, false)]
    [DataRow("struct", 12, false)]
    [DataRow("interface", 6, true)]
    [DataRow("interface", 7, false)]
    [DataRow("interface", 12, false)]
    public void TypeThatNeedsTooManyInstancesIsRefused(string kind, int levels, bool accepted)
    {
        var names = string.Join(", ", Enumerable.Range(0, levels + 1).Select(p => "P" + p));
        var rest = string.Join(", ", Enumerable.Range(1, levels).Select(p => "P" + p));
        string Next(int i, string argument) => $"N{i + 1}<{rest}, {argument}>";
        var types = string.Concat(Enumerable.Range(0, levels).Select(i => kind == "struct"
            ? $"struct N{i}<{names}> {{ static {Next(i, "int")} A; static {Next(i, "string")} B; }} "
            : $"interface N{i}<{names}> : {Next(i, "int")}, {Next(i, "string")} {{ }} "));
        var first = $"N0<{string.Join(", ", Enumerable.Repeat("byte", levels + 1))}>";
        var image = Compile($"{types} {kind} N{levels}<{names}> {{ }} static int S({first}[] p) => p == null ? 5 : 1; public static int M(int a) => S(null);", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        if (accepted)
        {
            Expect.Accepted(unsupported);
            Assert.AreEqual("5", TestAssemblies.Run(image, [], 7));
        }
        else
        {
            Expect.Refused("too many instances of generic types", unsupported);
        }
    }

    /// <summary>
    /// A struct that names itself with its type parameters in another order: with <c>int</c> for each there is one instance, but the runtime goes through all orders of the definition (120, 720, 40320).
    /// With eight parameters it ends the process, so only the accepted one runs here.
    /// </summary>
    [TestMethod]
    [DataRow(5, true)]
    [DataRow(6, false)]
    [DataRow(8, false)]
    public void OrdersOfTheTypeParametersOfADefinitionCount(int parameters, bool accepted)
    {
        var names = Enumerable.Range(0, parameters).Select(p => "P" + p).ToList();
        var swapped = string.Join(", ", names.Skip(2).Prepend(names[0]).Prepend(names[1]));
        var turned = string.Join(", ", names.Skip(1).Append(names[0]));
        var image = Compile($"struct S<{string.Join(", ", names)}> {{ static S<{swapped}>? A; static S<{turned}>? B; }} static int F(S<{string.Join(", ", names.Select(_ => "int"))}>[] p) => p == null ? 5 : 1; public static int M(int a) => F(null);", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        if (accepted)
        {
            Expect.Accepted(unsupported);
            Assert.AreEqual("5", TestAssemblies.Run(image, [], 7));
        }
        else
        {
            Expect.Refused("too many instances of generic types", unsupported);
        }
    }

    /// <summary>A field for which the runtime needs only one instance more; the limit ADR-30 names.</summary>
    [TestMethod]
    public void FieldWithAnArgumentPutTogetherIsRefusedThoughItLoads()
    {
        var image = Compile("struct Option<X> { X V; } class Cache<K, V> { Option<(K, V)> Last; } static int S(Cache<int, string> p) => p == null ? 5 : 1; public static int M(int a) => S(new Cache<int, string>()); public static int N(int a) => S(null);", Layouts);
        Expect.Refused("needs T/Cache`2, a type that may not load", ProgramExtractor.Extract(image, TestImage.Method(image, "N"), []).Unsupported);
        Assert.AreEqual("1", TestAssemblies.Run(image, [], 7));
    }

    /// <summary>The same instance again does not count, however many ways lead to it: here 2 to the power of 14.</summary>
    [TestMethod]
    [DataRow("int", DisplayName = "the same twice")]
    [DataRow("DateTime", DisplayName = "two instances of each")]
    public void InstanceThatIsNamedOftenCountsOnce(string other)
    {
        var types = string.Concat(Enumerable.Range(0, 14).Select(i => $"struct N{i}<X, Y> {{ static N{i + 1}<Y, int> A; static N{i + 1}<Y, {other}> B; }} "));
        var image = Compile($"{types} struct N14<X, Y> {{ }} static int S(N0<byte, byte>[] p) => p == null ? 5 : 1; public static int M(int a) => S(null);", Layouts);
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        Assert.AreEqual("5", TestAssemblies.Run(image, [], 7));
    }

    /// <summary>Forty structs, each with two fields that name the one before as a type argument. Without the sizes found so far, that is 2 to the power of 40 ways.</summary>
    [TestMethod]
    public void SizeOfAStructIsMeasuredOnce()
    {
        var types = string.Concat(Enumerable.Range(1, 40).Select(i => $"struct S{i} {{ A<S{i - 1}> X; A<S{i - 1}> Y; }} "));
        var image = Compile($"struct A<X> {{ X[] V; }} struct S0 {{ }} {types} static int S(List<S40> p) => 0; public static int M(int a) => S(null);", Layouts);
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        Assert.AreEqual("0", TestAssemblies.Run(image, [], 7));
    }

    /// <summary>Each struct names the next one twice with other type arguments, so that there are more sizes than anybody can measure. None of them loads, and that is known without the sizes.</summary>
    [TestMethod]
    [DataRow("int", "Guid", DisplayName = "one argument more")]
    [DataRow("(P0, int)", "(P0, Guid)", DisplayName = "an argument put together")]
    public void StructWithEverNewArgumentsIsNotMeasured(string first, string second)
    {
        const int Parameters = 40;
        var names = string.Join(", ", Enumerable.Range(0, Parameters).Select(p => "P" + p));
        var rest = string.Join(", ", Enumerable.Range(1, Parameters - 1).Select(p => "P" + p));
        var types = string.Concat(Enumerable.Range(0, Parameters).Select(i => $"struct S{i}<{names}> {{ E<S{i + 1}<{rest}, {first}>> A; E<S{i + 1}<{rest}, {second}>> B; }} "));
        var arguments = string.Join(", ", Enumerable.Repeat("int", Parameters));
        var image = Compile($"struct E<X> {{ }} {types} struct S{Parameters}<{names}> {{ }} static int S(List<S0<{arguments}>> p) => 0; public static int M(int a) => S(null);", Layouts);
        Expect.Refused("needs T/S0`40, a type that may not load", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
    }

    /// <summary>An argument takes eight bytes on the stack, however small it is. The runtime compiles no method that passes 8198 of them.</summary>
    [TestMethod]
    [DataRow("struct E { }", 4000, null)]
    [DataRow("struct E { }", 4001, "has or passes arguments of more than 32000 bytes together")]
    [DataRow("struct E { byte V; }", 4001, "has or passes arguments of more than 32000 bytes together")]
    [DataRow("struct E { }", 8198, "has or passes arguments of more than 32000 bytes together")]
    public void SmallArgumentsCountWithTheirPlaceOnTheStack(string type, int count, string? reason)
    {
        var parameters = string.Join(", ", Enumerable.Range(0, count).Select(i => "E p" + i));
        var image = Compile($"{type} delegate int D({parameters}); static int S(D d) {{ E e = default; return d != null ? d({string.Join(", ", Enumerable.Repeat("e", count))}) : 5; }} public static int M(int a) => S(null);", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason, unsupported);

        var method = TestImage.Load(image).GetType("T")!.GetMethod("M")!;
        if (count > 8000)
        {
            Assert.IsInstanceOfType<InvalidProgramException>(Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => method.Invoke(null, [7])).InnerException);
        }
        else
        {
            Assert.AreEqual(5, method.Invoke(null, [7]));
        }
    }

    /// <summary>A limit ADR-30 names: the runtime loads the struct.</summary>
    [TestMethod]
    public void StructBehindAnImmutableArrayInAStructOfTheAssemblyIsRefused()
    {
        var image = TestAssemblies.Compile("Kept", "using System.Collections.Generic; using System.Collections.Immutable; public struct H { Items<H> A; } public struct Items<X> { ImmutableArray<X> A; } public static class T { static int S(List<H> t) => 0; public static int M(int a) => S(null); }",
            references: File.ReadAllBytes(typeof(System.Collections.Immutable.ImmutableArray).Assembly.Location));
        Expect.Refused("H, a type that may not load", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        Assert.AreEqual("0", TestAssemblies.Run(image, [], 7));
    }

    /// <summary>The limits ADR-30 names: the runtime loads all of these, the refused ones are only not on a list.</summary>
    [TestMethod]
    [DataRow("[StructLayout(LayoutKind.Explicit)] struct H { [FieldOffset(0)] long A; [FieldOffset(8)] Guid B; }", "List<H>", null)]
    [DataRow("[StructLayout(LayoutKind.Explicit)] struct H { [FieldOffset(0)] long A; [FieldOffset(8)] System.Runtime.InteropServices.ComTypes.FILETIME B; }", "List<H>", "needs T/H, a type that may not load")]
    [DataRow("[StructLayout(LayoutKind.Explicit)] struct H { [FieldOffset(0)] long A; [FieldOffset(8)] Range B; }", "List<H>", "needs T/H, a type that may not load")]
    [DataRow("struct Id<X> : IEquatable<Id<X>> { public bool Equals(Id<X> o) => true; }", "List<Id<int>>", null)]
    [DataRow("interface IValue<X> { } struct Id<X> : IValue<Id<X>> { }", "List<Id<int>>", "needs T/Id`1, a type that may not load")]
    [DataRow("ref struct Ref { int V; }", "Action<Ref>", null)]
    [DataRow("ref struct Ref { int V; }", "Predicate<Ref>", "needs T/Ref, a type that may not load")]
    [DataRow("ref struct Ref { int V; } class G<X> where X : allows ref struct { }", "G<Ref>", "needs T/Ref, a type that may not load")]
    [DataRow("ref struct Ref : IEquatable<Ref> { public bool Equals(Ref o) => true; }", "Ref", "needs T/Ref, a type that may not load")]
    [DataRow("class Page<X> { X V; } struct Order { decimal F0; decimal F1; decimal F2; decimal F3; decimal F4; decimal F5; decimal F6; decimal F7; decimal F8; decimal F9; decimal F10; decimal F11; }", "Page<Order>", null, DisplayName = "12 decimals")]
    [DataRow("class Page<X> { X V; } struct Order { decimal F0; decimal F1; decimal F2; decimal F3; decimal F4; decimal F5; decimal F6; decimal F7; decimal F8; decimal F9; decimal F10; decimal F11; decimal F12; }", "Page<Order>", "needs a generic type of the assembly with a type argument that is large or may not load", DisplayName = "13 decimals")]
    [DataRow("class Page<X> { X V; } struct Order { decimal F0; decimal F1; decimal F2; decimal F3; decimal F4; decimal F5; decimal F6; decimal F7; decimal F8; decimal F9; decimal F10; decimal F11; decimal F12; }", "List<Order>", null, DisplayName = "13 decimals in a list")]
    [DataRow("class Page<X> { X V; } struct Order { int F0; int F1; int F2; int F3; int F4; int F5; int F6; int F7; int F8; int F9; int F10; int F11; int F12; int F13; int F14; int F15; int F16; int F17; int F18; int F19; int F20; int F21; int F22; int F23; int F24; int F25; int F26; int F27; int F28; int F29; int F30; int F31; int F32; int F33; int F34; int F35; int F36; int F37; int F38; int F39; int F40; int F41; int F42; int F43; int F44; int F45; int F46; int F47; int F48; int F49; int F50; int F51; int F52; int F53; int F54; int F55; int F56; int F57; int F58; int F59; int F60; int F61; int F62; }", "Page<Order>", null, DisplayName = "63 numbers")]
    [DataRow("class Page<X> { X V; } struct Order { int F0; int F1; int F2; int F3; int F4; int F5; int F6; int F7; int F8; int F9; int F10; int F11; int F12; int F13; int F14; int F15; int F16; int F17; int F18; int F19; int F20; int F21; int F22; int F23; int F24; int F25; int F26; int F27; int F28; int F29; int F30; int F31; int F32; int F33; int F34; int F35; int F36; int F37; int F38; int F39; int F40; int F41; int F42; int F43; int F44; int F45; int F46; int F47; int F48; int F49; int F50; int F51; int F52; int F53; int F54; int F55; int F56; int F57; int F58; int F59; int F60; int F61; int F62; int F63; }", "Page<Order>", "needs a generic type of the assembly with a type argument that is large or may not load", DisplayName = "64 numbers")]
    public void SomeTypesThatLoadAreRefused(string types, string parameter, string? reason)
    {
        var image = Compile($"{types} static int S({parameter} p) => 0; public static int M(int a) => a == 7 ? S(default) : 0;", Layouts);
        var unsupported = ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported;
        Expect.Answer(reason, unsupported);
        Assert.AreEqual("0", TestAssemblies.Run(image, [], 7));
    }

    /// <summary>Eight structs in each other with seven fields each have millions of ways from the outermost to the innermost.</summary>
    [TestMethod]
    public void StructThatStandsInManyFieldsIsLookedAtOnce()
    {
        var types = string.Concat(Enumerable.Range(0, 9).Select(i => $"struct S{i} {{ {(i == 0 ? "public int V;" : string.Concat(Enumerable.Range(0, 7).Select(f => $"S{i - 1} F{f};")))} }} "));
        var image = Compile($"{types} [StructLayout(LayoutKind.Explicit)] struct U {{ [FieldOffset(0)] S8 A; }} static int S(List<U> u) => 0; public static int M(int a) => S(null);", Layouts);
        Expect.Refused("needs T/U, a type that may not load", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
    }

    /// <summary>A type of a library has to be in its DLL. That the runtime loads it then is an assumption (A28).</summary>
    [TestMethod]
    public void TypeOfALibraryInAMethodHasToBeInTheLibrary()
    {
        const string source = "namespace Lib { public class Base { } public struct Value { public int V; } }";
        var library = TestAssemblies.Compile("Lib", source);
        var image = TestAssemblies.Compile("App", "public class H { public Lib.Value V; public Lib.Base B; public int N; } public static class T { public static int M(int a, Lib.Base b) => new H().N; }", references: library);
        Expect.Accepted(TestAssemblies.Refusal(image, [library], texts: IrText.Number));
        Assert.AreEqual("T::M needs Lib.Base, which Lib.dll does not have; that is outside the profile.", TestAssemblies.Refusal(image, [TestAssemblies.Compile("Lib", source.Replace("public class Base { }", "", StringComparison.Ordinal))], texts: IrText.Number));
        Assert.AreEqual("T::M needs Lib.Base, but Lib.dll is neither next to the DLL nor part of .NET; that is outside the profile.", TestAssemblies.Refusal(image, [], texts: IrText.Number));
    }

    /* Protected regions (ADR-26) */

    [TestMethod]
    [DataRow("public static int M(int a) { int x = 0; try { x = checked(a + 1); } finally { x = x * 2; } return x; }", 1)]
    [DataRow("public static int M(int a) { int x = 0; try { x = checked(a + 1); } finally { x++; } try { x = checked(x + a); } finally { x--; } return x; }", 2, DisplayName = "two after each other")]
    [DataRow("static int S(int a) { int x = 0; try { x = checked(a + 1); } finally { x = -x; } return x; } public static int M(int a) => S(a);", 1, DisplayName = "in a method that is called")]
    [DataRow("static int S(int a) => a; public static int M(int a) { int x = 0; try { x = checked(a + 1); } finally { x = S(x); } return x; }", 1, DisplayName = "a call in the finally")]
    [DataRow("public static int M(int a) { int x = 0; try { x = checked(a + 1); } finally { x = 7 / a; } return x; }", 1, DisplayName = "an exception in the finally")]
    [DataRow("public static int M(int a) { int x = 0; try { x = checked(a + 1); } finally { if (x > 3) x = 2; } return x; }", 1, DisplayName = "a decision in the finally")]
    [DataRow("public static int M(int a) { int x = 0; try { if (a > 5) return 1; x = 3; } finally { x++; } return x; }", 1, DisplayName = "a return in the try")]
    [DataRow("public static int M(int a) { int x = 0; try { throw new ArgumentException(); } finally { x++; } }", 1, DisplayName = "always an exception")]
    [DataRow("public static int M(int a) { int x = 0; try { try { x = checked(a + 1); } finally { x++; } } finally { x--; } return x; }", 2, DisplayName = "one in another")]
    [DataRow("public static int M(int a) { try { return checked(a + 1); } catch { return 1; } }", 1, DisplayName = "a catch")]
    [DataRow("public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { return 1; } catch (ArithmeticException) { return 2; } }", 2, DisplayName = "two catches")]
    [DataRow("public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { throw; } finally { a = 0; } }", 2, DisplayName = "rethrown, with a finally")]
    public void ProtectedRegionsAreAPartOfTheProgram(string members, int regions)
    {
        var extraction = Extract(members);
        Expect.Accepted(extraction.Unsupported);
        var image = extraction.Image!;
        Assert.AreEqual(regions, image.Methods.Sum(m => m.Code.Regions.Count));
        Assert.Contains(i => i.Op is ProgramOp.Leave or ProgramOp.Endfinally, image.Methods.SelectMany(m => m.Code.Instructions));
        Assert.AreEqual(members.Contains("catch", StringComparison.Ordinal), image.HasCatch);
        Assert.IsTrue(image.Methods.All(m => ProgramRegions.IsTidy(m.Code)));
    }

    [TestMethod]
    [DataRow("OverflowException", new[] { "overflow" })]
    [DataRow("ArithmeticException", new[] { "arithmetic", "divideByZero", "overflow" })]
    [DataRow("DivideByZeroException", new[] { "divideByZero" })]
    [DataRow("ArgumentException", new[] { "argument", "argumentNull", "argumentOutOfRange" })]
    public void CatchNamesTheExceptionsOfItsType(string type, string[] caught)
    {
        var image = Extract($"public static int M(int a) {{ try {{ return checked(a + 1); }} catch ({type}) {{ return 1; }} }}").Image!;
        CollectionAssert.AreEquivalent(caught, image.Caught.Single().Value.ToArray());
    }

    [TestMethod]
    public void CatchOfAnotherTypeIsRefusedOrNamesNothingItCannotKnow()
    {
        StringAssert.Contains(ProgramText.Section(Extract("public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { return 1; } }"), "M"), "caught := [");
        Assert.IsFalse(Extract("public static int M(int a) => a;").Image!.HasCatch);
    }

    /* Exception classes of the assembly (issue 234) */

    private const string OwnFaults = Types + """
        public sealed class Fault(string message) : Exception(message);
        public sealed class Bare : Exception { public int Code; public Bare(int code) { Code = code; } }
        public class Wrong(string message, Exception inner) : InvalidOperationException(message, inner);
        public sealed class Deeper() : Wrong("deep", null);
        """;

    // issue 234
    [TestMethod]
    [DataRow("throw new Fault(\"x\")", 1, DisplayName = "derived from Exception")]
    [DataRow("throw new Bare(a)", 1, DisplayName = "with a field of its own")]
    [DataRow("throw new Wrong(\"x\", null)", 1, DisplayName = "derived from one the model tells apart")]
    [DataRow("throw new Deeper()", 1, DisplayName = "with another class of the assembly between")]
    [DataRow("throw a > 5 ? new Fault(\"x\") : new Wrong(\"x\", null)", 2, DisplayName = "two base classes")]
    [DataRow("{ if (a > 5) throw new InvalidOperationException(\"x\", null); throw new Wrong(\"y\", null); }", 1, DisplayName = "the same constructor also makes an object")]
    public void ExceptionClassOfTheAssemblyIsAPartOfTheProgram(string thrown, int described)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile($"public static int M(int a) {{ if (a > 3) {thrown}; return a; }}", OwnFaults, optimization);
            var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
            Expect.Accepted(extraction.Unsupported);
            var calls = extraction.Image!.Methods.Where(m => m.Token >> 24 == 0x0A).ToList();
            Assert.HasCount(described, calls);
            foreach (var call in calls)
            {
                // The object has to be of the class whose constructor is called.
                var cast = call.Code.Instructions.Single(i => i.Op == ProgramOp.Castclass);
                Assert.AreEqual(call.Owner, cast.Operand);
                Assert.Contains(c => c.Token != call.Owner && c.Bases.Contains(call.Owner), extraction.Image.Classes, "A class of the assembly derives from it.");
            }
        }
    }

    // issue 234
    [TestMethod]
    [DataRow("public sealed class Odd(string m) : ApplicationException(m);", "System.ApplicationException::.ctor", DisplayName = "a class of .NET nobody has read")]
    [DataRow("public sealed class Odd(string m) : LibraryFault { public string M = m; }", "LibraryFault::.ctor", DisplayName = "a class of another library")]
    [DataRow("public sealed class Odd : Exception { public Odd(string m) : base(m) { Source = m; } }", "System.Exception::set_Source", DisplayName = "a constructor that calls something else of .NET")]
    public void ExceptionClassWhoseConstructorIsNotKnownIsRefused(string own, string called)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile("public static int M(int a) { if (a > 3) throw new Odd(\"x\"); return a; }", Types + own, optimization, Library);
            StringAssert.StartsWith(TestAssemblies.Refusal(image, [Library]), $"The method Odd::.ctor uses {called}, which is not part of the assembly (IL offset ");
        }
    }

    // issue 234
    [TestMethod]
    public void DescribedCallsOfOneImageHaveDifferentTokens()
    {
        var image = Compile("public static int M(string s, int? n) { if (n.Value > 3) throw new Fault(\"x\"); return s[0]; }", OwnFaults);
        var program = ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number).Image!;
        var made = program.Externals.Where(e => e.Kind == ExternalKind.Exception && e.Token >> 24 == 0x7C).ToList();
        CollectionAssert.AreEquivalent(new[] { "invalidOperation", "indexOutOfRange", "nullReference" }, made.Select(e => e.Exception).ToArray());
        var tokens = program.Methods.Select(m => m.Token).Concat(program.Externals.Select(e => e.Token)).ToList();
        CollectionAssert.AllItemsAreUnique(tokens);
    }

    /* Exception filters (ADR-37) */

    private const string Failures = Types + """
        public interface IMine { }
        public class Mine : Exception, IMine { public int Code; }
        public static class Store { public static int Limit; public static readonly int Fixed = 5; }
        """;

    private static ProgramExtraction Filtered(string members, bool debug)
    {
        var image = Compile(members, Failures, debug ? OptimizationLevel.Debug : OptimizationLevel.Release);
        return ProgramExtractor.Extract(image, TestImage.Method(image), []);
    }

    [TestMethod]
    [DataRow("catch (OverflowException) when (a < 3) { return 1; }", 1, 0)]
    [DataRow("catch when (a < 3) { return 1; }", 1, 0, DisplayName = "without a type")]
    [DataRow("catch (Exception e) when (e is OverflowException or FormatException) { return 1; }", 1, 2, DisplayName = "one of two types")]
    [DataRow("catch (Exception e) when (e is not Mine && a != 7) { return 1; }", 1, 1, DisplayName = "not a type, and a value")]
    [DataRow("catch (ArithmeticException e) when (e is OverflowException) { return 1; } catch (Exception) when (a > 5) { return 2; } catch (FormatException) { return 3; }", 2, 1, DisplayName = "more than one clause")]
    [DataRow("catch (Exception) when (a switch { 1 => true, 2 => a > 9, _ => false }) { return 1; }", 1, 0, DisplayName = "a switch, whose value has a variable of its own")]
    [DataRow("catch (Exception) when (checked(a + 1) > 5) { return 1; }", 1, 0, DisplayName = "an exception in the filter")]
    [DataRow("catch (OverflowException) when (a < 3) { throw; } finally { a = 0; }", 1, 0, DisplayName = "with a finally of the same try")]
    public void FilterIsAPartOfTheProgram(string clauses, int filters, int tests)
    {
        foreach (var debug in new[] { false, true })
        {
            var extraction = Filtered("public static int M(int a) { try { return checked(a + 1); } " + clauses + " }", debug);
            Expect.Accepted(extraction.Unsupported);
            var code = extraction.Image!.Methods[0].Code;
            Assert.AreEqual(filters, code.Regions.Count(r => r.Filter is not null));
            Assert.AreEqual(filters, code.Instructions.Count(i => i.Op == ProgramOp.Endfilter));
            Assert.AreEqual(tests, code.Instructions.Count(i => i.Op == ProgramOp.CaughtIs));
            Assert.IsTrue(ProgramRegions.IsTidy(code));
        }
    }

    [TestMethod]
    public void FilterWithoutATypeAsksForEveryException()
    {
        var image = Filtered("public static int M(int a) { try { return checked(a + 1); } catch when (a > 3) { return 1; } }", false).Image!;
        var (type, exceptions) = image.Caught.Single();
        Assert.AreEqual(ProgramFilters.AnyType, type);
        CollectionAssert.IsSubsetOf(new[] { "overflow", "nullReference", "other" }, exceptions.ToArray());
    }

    private const string UsesMore = "An exception filter (when) uses the exception for something else than asking for its type, or a field, an element, a string or a call (IL offset ";
    private const string IsReadElsewhere = "An exception filter (when) stores to a variable that is read elsewhere. The runtime can run a filter more than once, and the handler cannot use the exception.";
    private const string IsChanged = "An exception filter (when) reads a variable that a finally inside of the try changes. The runtime runs the filter before that finally; a value it needs has to be in a local variable before the try.";

    [TestMethod]
    [DataRow("try { return checked(a + 1); } catch (Exception e) when (e.Message == null) { return 1; }", UsesMore, DisplayName = "the message of the exception")]
    [DataRow("try { return checked(a + 1); } catch (Exception e) when (e != null) { return 1; }", UsesMore, DisplayName = "the exception compared with null")]
    [DataRow("try { return checked(a + 1); } catch (Mine e) when (e.Code == 3) { return 1; }", UsesMore, DisplayName = "a field of the exception")]
    [DataRow("try { return checked(a + 1); } catch (Exception e) when (e is Mine { Code: 3 }) { return 1; }", UsesMore, DisplayName = "a field behind a type test")]
    [DataRow("try { return checked(a + 1); } catch (Exception) when (Store.Limit > a) { return 1; }", UsesMore, DisplayName = "a static field")]
    [DataRow("try { return checked(a + 1); } catch (Exception) when (Store.Fixed > a) { return 1; }", UsesMore, DisplayName = "a readonly static field")]
    [DataRow("var c = new Cell { A = a }; try { return checked(a + 1); } catch (Exception) when (c.A > 3) { return 1; }", UsesMore, DisplayName = "a field of an object")]
    [DataRow("try { return checked(a + 1); } catch (Exception) when (Small(a)) { return 1; }", UsesMore, DisplayName = "a call")]
    [DataRow("try { return checked(a + 1); } catch (Exception) when (t[0] == 0) { return 1; }", UsesMore, DisplayName = "an element of an array")]
    [DataRow("string s = a > 3 ? \"x\" : null; try { return checked(a + 1); } catch (Exception) when (s == \"x\") { return 1; }", UsesMore, DisplayName = "a string")]
    [DataRow("int? n = a > 3 ? a : null; try { return checked(a + 1); } catch (Exception) when (n.HasValue) { return 1; }", UsesMore, DisplayName = "a value that can be missing")]
    [DataRow("try { return checked(a + 1); } catch (Exception e) when (e is System.Runtime.Serialization.ISerializable) { return 1; }", UsesMore, DisplayName = "an interface every exception has")]
    [DataRow("int c = 0; try { return checked(a + 1); } catch (Exception) when (++c > 1) { return 1; }", IsReadElsewhere, DisplayName = "a filter that counts its runs")]
    [DataRow("int c = 0; try { return checked(a + 1); } catch (Exception) when ((c = a) > 1) { return c; }", IsReadElsewhere, DisplayName = "a variable of the handler")]
    [DataRow("int c = 0; try { return checked(a + 1); } catch (Exception) when ((c = a) > 9) { return 1; } catch (Exception) when (c > 1) { return 2; }", IsReadElsewhere, DisplayName = "a variable of the next filter")]
    [DataRow("try { return checked(a + 1); } catch (Exception) when ((a = 5) > a - 1) { return a; }", UsesMore, DisplayName = "a parameter that is set")]
    [DataRow("try { return checked(a + 1); } catch (Exception e) when (e is OverflowException) { return e.HResult; }", IsReadElsewhere, DisplayName = "a handler that uses the exception")]
    [DataRow("try { return checked(a + 1); } catch (Exception e) when (e is OverflowException) { return e == null ? 1 : 2; }", IsReadElsewhere, DisplayName = "a handler that compares the exception")]
    [DataRow("int c = 0; try { try { return checked(a + 1); } finally { c = 5; } } catch (Exception) when (c == 0) { return 1; }", IsChanged, DisplayName = "a finally that changes what the filter reads")]
    [DataRow("try { try { return checked(a + 1); } finally { a = 5; } } catch (Exception) when (a != 5) { return 1; }", IsChanged, DisplayName = "a finally that changes a parameter")]
    [DataRow("int c = 0; try { try { return checked(a + 1); } catch (OverflowException) { try { throw; } finally { c = 5; } } } catch (Exception) when (c == 0) { return 1; }", IsChanged, DisplayName = "a finally in a handler inside of the try")]
    public void FilterWhoseOrderOrValueTheModelDoesNotHaveIsRefused(string body, string reason)
    {
        foreach (var debug in new[] { false, true })
        {
            var actual = Filtered("static bool Small(int a) => a < 3; public static int M(int a, int[] t) { " + body + " }", debug).Unsupported;
            StringAssert.Contains(actual, reason);
        }
    }

    [TestMethod]
    [DataRow("IMine", "IMine", DisplayName = "an interface of the assembly")]
    [DataRow("System.ComponentModel.Win32Exception", "System.ComponentModel.Win32Exception", DisplayName = "a class of another assembly")]
    public void FilterMayOnlyAskForClassesItKnows(string type, string name)
    {
        var actual = Filtered($"public static int M(int a) {{ try {{ return checked(a + 1); }} catch (Exception e) when (e is {type}) {{ return 1; }} }}", false).Unsupported;
        StringAssert.Contains(actual, $"asks in an exception filter (when) for {name}. Known there are the exceptions of System.Runtime and the classes of the assembly, no interfaces and no types of other assemblies");
    }

    /// <summary>A class the model has no exception for answers no: no exception of the model derives from it, and an interface is not among them.</summary>
    [TestMethod]
    public void ExceptionsOfTheCoreLibraryAreClassesAndTheModelThrowsNone()
    {
        var known = Extract("public static int M(int a) { try { return checked(a + 1); } catch (Exception) { return 1; } }").Image!.Caught.Single().Value;
        Assert.HasCount(69, ProgramFilters.CoreExceptions);
        foreach (var name in ProgramFilters.CoreExceptions)
        {
            var type = Assembly.Load("System.Runtime").GetType(name, throwOnError: true)!;
            Assert.IsTrue(type.IsClass && type.IsSubclassOf(typeof(Exception)), name);
            Assert.DoesNotContain(char.ToLowerInvariant(type.Name[0]) + type.Name[1..].Replace("Exception", "", StringComparison.Ordinal), known, name);
        }
    }

    /// <summary>
    /// The number 0 stands for a <c>catch when</c> without a type. A clause of the assembly that names it is no such one, and neither is one with a type that is not there: the runtime does not
    /// run the method.
    /// </summary>
    [TestMethod]
    [DataRow(0, typeof(InvalidProgramException), "T::M: The table of exception handlers has a catch without a type", DisplayName = "no type")]
    [DataRow(0x02000000, typeof(TypeLoadException), "T::M has a catch for something that is no type of the assembly (token 0x02000000)", DisplayName = "row 0")]
    [DataRow(0x02000FFF, typeof(TypeLoadException), "T::M has a catch for something that is no type of the assembly (token 0x02000FFF)", DisplayName = "a class that is not there")]
    [DataRow(0x01000FFF, typeof(TypeLoadException), "T::M has a catch for something that is no type of the assembly (token 0x01000FFF)", DisplayName = "a type of another assembly that is not there")]
    [DataRow(0x7A000004, typeof(BadImageFormatException), "T::M has a catch for something that is no type of the assembly (token 0x7A000004)", DisplayName = "a number of the model")]
    [DataRow(0x72000001, typeof(BadImageFormatException), "T::M has a catch for something that is no type of the assembly (token 0x72000001)", DisplayName = "something that is no type")]
    public void ClauseThatNamesNoTypeIsRefused(int token, Type runtime, string reason)
    {
        var image = Compile("public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { return -1; } }");
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        using (var pe = new PEReader(new MemoryStream(image, writable: false)))
        {
            var method = pe.GetMetadataReader().GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(TestImage.Method(image)));
            var body = pe.GetMethodBody(method.RelativeVirtualAddress);
            Assert.IsTrue(pe.PEHeaders.TryGetDirectoryOffset(new DirectoryEntry(method.RelativeVirtualAddress, body.Size), out var at));
            // The type stands in the last four bytes of the only clause.
            Assert.AreEqual(MetadataTokens.GetToken(body.ExceptionRegions.Single().CatchType), BitConverter.ToInt32(image, at + body.Size - 4));
            BitConverter.TryWriteBytes(image.AsSpan(at + body.Size - 4), token);
        }

        Expect.Refused(reason, ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        var run = TestImage.Load(image).GetType("T")!.GetMethod("M")!.CreateDelegate<Func<int, int>>();
        Assert.IsInstanceOfType(Assert.Throws<Exception>(() => run(1)), runtime);
    }

    // The IL of `try { leave } filter { isinst T; dup; brtrue; pop; ldc.i4.0; br; pop; ldc.i4.1; endfilter } handler { pop; leave } ret`, and what no compiler makes of it.
    [TestMethod]
    [DataRow(new byte[] { 0xDE, 0x07, 0x26, 0x17, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 6, true, DisplayName = "as C# writes it")]
    [DataRow(new byte[] { 0xDE, 0x07, 0x00, 0x17, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 6, false, DisplayName = "a filter that starts in another way")]
    [DataRow(new byte[] { 0xDE, 0x07, 0x26, 0x17, 0x00, 0x00, 0x26, 0xDE, 0x00, 0x2A }, 2, 6, false, DisplayName = "a filter without its end")]
    [DataRow(new byte[] { 0xDE, 0x07, 0x26, 0xDE, 0x04, 0x00, 0x26, 0xDE, 0x00, 0x2A }, 2, 6, false, DisplayName = "leave in a filter")]
    [DataRow(new byte[] { 0xDE, 0x0A, 0x26, 0x17, 0x2D, 0xFD, 0x17, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 9, false, DisplayName = "a loop in a filter")]
    [DataRow(new byte[] { 0xDE, 0x13, 0x75, 1, 0, 0, 1, 0x25, 0x2D, 0x04, 0x26, 0x16, 0x2B, 0x02, 0x26, 0x17, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 18, true, DisplayName = "a type at the start")]
    [DataRow(new byte[] { 0xDE, 0x13, 0x75, 0, 0, 0, 0, 0x25, 0x2D, 0x04, 0x26, 0x16, 0x2B, 0x02, 0x26, 0x17, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 18, false, DisplayName = "no type at the start")]
    [DataRow(new byte[] { 0xDE, 0x19, 0x75, 1, 0, 0, 1, 0x25, 0x2D, 0x04, 0x26, 0x16, 0x2B, 0x08, 0x75, 1, 0, 0, 1, 0x14, 0xFE, 0x03, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 24, true, DisplayName = "a test for a type")]
    [DataRow(new byte[] { 0xDE, 0x19, 0x75, 1, 0, 0, 1, 0x25, 0x2D, 0x04, 0x26, 0x16, 0x2B, 0x08, 0x75, 0, 0, 0, 0, 0x14, 0xFE, 0x03, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 24, false, DisplayName = "a test for no type")]
    [DataRow(new byte[] { 0xDE, 0x1B, 0x75, 1, 0, 0, 1, 0x25, 0x2D, 0x04, 0x26, 0x16, 0x2B, 0x0A, 0x0A, 0x06, 0x75, 0, 0, 0, 0, 0x14, 0xFE, 0x03, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x2A }, 2, 26, false, DisplayName = "a test for no type by name")]
    public void FilterThatNoCompilerWritesIsRefused(byte[] il, int filter, int handler, bool read)
    {
        var size = il.Length;
        byte[] body = [0x1B, 0x30, 2, 0, (byte)size, 0, 0, 0, 0, 0, 0, 0, .. il, .. new byte[(4 - (size % 4)) % 4],
            0x01, 16, 0, 0, 1, 0, 0, 0, (byte)filter, (byte)handler, 0, 3, (byte)filter, 0, 0, 0];
        var (code, _) = ProgramDecoder.Decode(body, false);
        var marked = code is not null && ProgramFilters.Types(code.Instructions, code.Regions) is { } typed && ProgramRegions.IsTidy(code with { Regions = typed })
            && ProgramFilters.Mark(code with { Regions = typed }).Code is not null;
        Assert.AreEqual(read, marked);
    }

    /// <summary>The test of a type at the start of a filter is not in the program, so the room it needs is asked for by itself. A <c>catch when</c> has none.</summary>
    [TestMethod]
    public void TypeTestOfAFilterNeedsItsPlaceOnTheStack()
    {
        // try { leave } filter { pop; ldc.i4.1; endfilter } handler { pop; leave } ldc.i4.0; ret
        var body = Tiny(0xDE, 0x07, 0x26, 0x17, 0xFE, 0x11, 0x26, 0xDE, 0x00, 0x16, 0x2A);
        var code = ProgramDecoder.Decode(body, false).Code! with { MaxStack = 1 };
        ProgramAnalysis Paths(int filter, int start)
        {
            var region = new ProgramRegion(0, 2, 6, 9, ProgramFilters.AnyType, filter, start);
            var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [], ProgramKind.Int32, 0, [], body, code with { Regions = [region] }, "T::M");
            return ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], []));
        }

        Expect.Accepted(Paths(2, 2).Invalid);
        Expect.Refused("the test of the type at the start of a filter needs two places on the stack", Paths(1, 2).Invalid);
    }

    private const string Resources = Types + """
        public sealed class Single : IDisposable { public int N; public void Dispose() { N++; } }
        public class Plain : IDisposable { public int N; public virtual void Dispose() { N++; } }
        public sealed class Special : Plain { public override void Dispose() { N = 0; } }
        public sealed class Heir : Plain { }
        public sealed class Hidden : IDisposable { public int N; void IDisposable.Dispose() { N++; } }
        """;

    [TestMethod]
    [DataRow("public static int M(Single p) { using (p) { return p.N; } }")]
    [DataRow("public static int M(Heir p) { using (p) { return p.N; } }", DisplayName = "inherited")]
    [DataRow("public static int M(Special p) { using (p) { return p.N; } }", DisplayName = "overridden")]
    public void UsingCallsDisposeOfTheAssembly(string members)
    {
        var image = Compile(members, Resources);
        var extraction = ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Expect.Accepted(extraction.Unsupported);
        Assert.Contains(m => m.Name.EndsWith("::Dispose", StringComparison.Ordinal), extraction.Image!.Methods);
    }

    [TestMethod]
    public void UsingWithAnExplicitDisposeIsRefused()
    {
        var image = Compile("public static int M(Hidden p) { using (p) { return p.N; } }", Resources);
        Expect.Refused("Hidden implements IDisposable.Dispose explicitly", ProgramExtractor.Extract(image, TestImage.Method(image), []).Unsupported);
        var open = Compile("public static int M(Plain p) { using (p) { return p.N; } }", Resources);
        Expect.Refused("Dispose, which a derived class can override", ProgramExtractor.Extract(open, TestImage.Method(open), []).Unsupported);
    }

    /* Tokens that name something else, or nothing. No C# compiler writes them. */

    /// <summary>The offset of a literal in the heap of strings. In front of its characters stands one byte with the length.</summary>
    private static int Text(byte[] image, string text)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var at = MetadataTokens.UserStringHandle(1);
        while (md.GetUserString(at) != text)
        {
            at = md.GetNextHandle(at);
        }

        return MetadataTokens.GetHeapOffset(at);
    }

    private const string Literals = """
        static string Empty() => ""; static string Name() => "paid"; static string Last() => "y\uFFFF";
        public static bool M(int a, string b) { if (a < 0) throw new ArgumentException("mark"); return Name() == b || b == Empty() || b == Last(); }
        """;

    /// <summary>A literal is a method of the program under its token. Under the token of a method it took the place of that one, and a false rule about it was proven.</summary>
    [TestMethod]
    [DataRow("method", DisplayName = "a method of the program")]
    [DataRow("other", DisplayName = "a method of another assembly")]
    [DataRow("field", DisplayName = "a field")]
    [DataRow("zero", DisplayName = "the number of the model for no literal")]
    [DataRow("inside", DisplayName = "a byte 0 inside another string")]
    [DataRow("long", DisplayName = "a length behind the end")]
    [DataRow("none", DisplayName = "no length")]
    [DataRow("behind", DisplayName = "behind the end")]
    public void LiteralWithATokenThatNamesNoStringIsRefused(string what)
    {
        var image = Compile(Literals);
        var method = TestImage.Method(image);
        ProgramExtraction Extract(byte[] image, bool described) => ProgramExtractor.Extract(image, method, [], texts: described ? IrText.Number : null);
        Expect.Accepted(Extract(image, true).Unsupported);
        Expect.Accepted(Extract(TestAssemblies.WithToken(image, method, ProgramOp.Ldstr, _ => 0x70000000 | Text(image, "")), true).Unsupported, "The empty string is one.");

        var token = what switch
        {
            "method" => TestImage.Method(image, "Name"),
            "other" => 0x0A000001,
            "field" => TestImage.Field(image, "Next", "Cell"),
            "zero" => 0x70000000,
            "inside" => 0x70000000 | (Text(image, "paid") + 2),
            "long" => 0x70000000 | (Text(image, "y\uFFFF") + 1),
            "none" => 0x70000000 | (Text(image, "y\uFFFF") + 3),
            _ => 0x70FFFFFF,
        };
        var changed = TestAssemblies.WithToken(image, method, ProgramOp.Ldstr, _ => token);
        foreach (var described in new[] { true, false })
        {
            Assert.AreEqual($"T::M loads a string with the token {ProgramText.Token(token)}, which names no string; that is not valid code.", Extract(changed, described).Unsupported);
        }
    }

    /// <summary>The runtime throws at such a literal, and then no field of the type has its value.</summary>
    [TestMethod]
    [DataRow("static readonly string G = \"other\";", "T", ".cctor", "use ldstr (IL offset 6)", DisplayName = "for another field")]
    [DataRow("static readonly Node G = new Leaf(1);", "Leaf", ".ctor", "create an object with Leaf::.ctor, and Leaf::.ctor does more than fill the new object", DisplayName = "in the constructor of an object")]
    public void ConstantIsRefusedNextToALiteralThatIsNone(string other, string type, string method, string reason)
    {
        var image = Compile($"public static readonly int F = 7; {other} public static int M(int a) => F;", Kept);
        ProgramExtraction Extract(byte[] image) => ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
        Expect.Accepted(Extract(image).Unsupported);
        Expect.Refused("the initializers of its type " + reason + ", so they may throw or run other code.", Extract(TestAssemblies.WithToken(image, TestImage.Method(image, method, type), ProgramOp.Ldstr, t => t + 2)).Unsupported);
    }

    /// <summary>A constant field is in the table of methods, and a call of <c>Array.Empty</c> in that of static fields, each under its own token.</summary>
    [TestMethod]
    [DataRow("Name", DisplayName = "a method the program calls")]
    [DataRow("Empty", DisplayName = "a call of Array.Empty in the program")]
    public void LoadOfAStaticFieldWithTheTokenOfSomethingElseIsRefused(string what)
    {
        var image = Compile("static readonly Loner F = new Loner(); static object Name() => new Loner(); static object Empty() => Array.Empty<int>(); static object Read() => F; public static bool M(int a) => Name() != null && Empty() != null && Read() != null;");
        ProgramExtraction Extract(byte[] image) => ProgramExtractor.Extract(image, TestImage.Method(image), []);
        Expect.Accepted(Extract(image).Unsupported);
        var token = what == "Name" ? TestImage.Method(image, what) : 0x2B000001;
        var changed = TestAssemblies.WithToken(image, TestImage.Method(image, "Read"), ProgramOp.Ldsfld, _ => token);
        Assert.AreEqual("T::Read uses a static field of a generic type or of another assembly; that is outside the profile.", Extract(changed).Unsupported);
    }

    private const string EveryToken = """
        static int Two(int a) => a + a;
        public static int M(Cell c, object o, int a)
        {
            var one = new Loner(); var many = new int[2]; many[0] = c.A; int? none = 1; none = null; Func<int, int> f = x => x;
            return Two(a) + one.V + many[0] + f(1) + (o is Loner ? 1 : 0) + none.GetValueOrDefault();
        }
        """;

    [TestMethod]
    [DataRow(ProgramOp.Ldfld, 0x7A000004, "names nothing in the assembly", DisplayName = "ldfld, a table of the model")]
    [DataRow(ProgramOp.Ldfld, 0x7D000001, "names nothing in the assembly", DisplayName = "ldfld, the value of a Nullable in the model")]
    [DataRow(ProgramOp.Ldfld, 0x70000001, "names nothing in the assembly", DisplayName = "ldfld, a string")]
    [DataRow(ProgramOp.Ldfld, 0x04000000, "names nothing in the assembly", DisplayName = "ldfld, row 0")]
    [DataRow(ProgramOp.Ldfld, 0x0400FFFF, "names nothing in the assembly", DisplayName = "ldfld, a field that is not there")]
    [DataRow(ProgramOp.Call, 0x7A000004, "names nothing in the assembly", DisplayName = "call")]
    [DataRow(ProgramOp.Call, 0x0600FFFF, "names nothing in the assembly", DisplayName = "call, a method that is not there")]
    [DataRow(ProgramOp.Newobj, 0x7A000004, "names nothing in the assembly", DisplayName = "newobj")]
    [DataRow(ProgramOp.Newarr, 0x7A000004, "names nothing in the assembly", DisplayName = "newarr")]
    [DataRow(ProgramOp.Newarr, 0x06000001, "names no type", DisplayName = "newarr, a method")]
    [DataRow(ProgramOp.Initobj, 0x7A000004, "names nothing in the assembly", DisplayName = "initobj")]
    [DataRow(ProgramOp.Initobj, 0x1B00FFFF, "names nothing in the assembly", DisplayName = "initobj, a type that is not there")]
    [DataRow(ProgramOp.Initobj, 0x06000001, "names no type", DisplayName = "initobj, a method")]
    [DataRow(ProgramOp.Initobj, 0x0A000001, "names no type", DisplayName = "initobj, a member of another assembly")]
    public void InstructionWithATokenThatNamesNothingIsRefused(ProgramOp op, int token, string reason)
    {
        var image = Compile(EveryToken);
        var method = TestImage.Method(image);
        Expect.Accepted(ProgramExtractor.Extract(image, method, []).Unsupported);
        var unsupported = ProgramExtractor.Extract(TestAssemblies.WithToken(image, method, op, _ => token), method, []).Unsupported;
        StringAssert.StartsWith(unsupported, $"T::M uses the token {ProgramText.Token(token)} (IL offset ");
        StringAssert.EndsWith(unsupported, $"), which {reason}; that is not valid code.");
    }

    [TestMethod]
    [DataRow(0x7A000004, DisplayName = "a table that metadata does not have")]
    [DataRow(0x06000001, DisplayName = "a method")]
    public void OtherPlacesWithATokenThatNamesSomethingElseAreRefused(int token)
    {
        var image = Compile(EveryToken);
        var method = TestImage.Method(image);
        Expect.Refused("T::M asks for a type that is no ordinary class of the assembly", TestAssemblies.Refusal(TestAssemblies.WithToken(image, method, ProgramOp.Isinst, _ => token), []));
        Assert.AreEqual($"The header of T::M names its local variables with the token {ProgramText.Token(token)}, which names no signature; that is not valid code.", TestAssemblies.Refusal(TestAssemblies.WithLocals(image, method, token), []));

        // The delegate of a lambda: what makes it, the method behind it, and the object it is called on.
        var lambda = Compile("public static int M(int a) { Func<int, int> f = x => x; return f(a); }");
        method = TestImage.Method(lambda);
        Expect.Accepted(ProgramExtractor.Extract(lambda, method, []).Unsupported);
        Expect.Refused("makes a delegate of another type than Action, Func or one of the assembly", TestAssemblies.Refusal(TestAssemblies.WithToken(lambda, method, ProgramOp.Newobj, _ => token), []));
        Expect.Refused("uses the static field T/<>c::<>9__0_0", TestAssemblies.Refusal(TestAssemblies.WithToken(lambda, TestImage.Method(lambda, ".cctor", "<>c"), ProgramOp.Newobj, _ => token), []));
        Expect.Refused("uses the static field T/<>c::<>9__0_0", TestAssemblies.Refusal(TestAssemblies.WithToken(lambda, TestImage.Method(lambda, ".ctor", "<>c"), ProgramOp.Call, _ => token), []));
        Expect.Refused("makes a delegate of another type than Action, Func or one of the assembly", TestAssemblies.Refusal(TestAssemblies.WithToken(lambda, method, ProgramOp.Ldftn, _ => 0x7A000004), []));
    }

    /// <summary>The tables behind the tokens can hold as much nonsense as a body.</summary>
    [TestMethod]
    public void RowsThatNoCompilerWritesAreRefused()
    {
        // The native method gives the assembly a row for a module, which a reference to a member can name.
        var image = Compile("[System.Runtime.InteropServices.DllImport(\"x\")] public static extern void Native(); public static int M(System.Collections.Generic.List<int> all, Loner one) => 1; public static int N(int a, int b) => Math.Max(a, b); public static int O(Square s) => s.Area();");
        string? Reason(byte[] changed, string method, string type = "T") => ProgramExtractor.Extract(changed, TestImage.Method(image, method, type), []).Unsupported;
        Expect.Accepted(Reason(image, "M"));
        Expect.Accepted(Reason(image, "N")); // issue 353: the valid Math.Max reference is now described.
        Expect.Accepted(Reason(image, "O"));

        // In the signature of M (ECMA-335 II.23.2) stands List<int>, then Loner. The other one has List without a type argument, then Loner[][][].
        var at = image.AsSpan().IndexOf<byte>([0x00, 0x02, 0x08, 0x15, 0x12]) + 3;
        var alone = (byte[])image.Clone();
        new byte[] { 0x12, image[at + 2], 0x1D, 0x1D, 0x1D }.CopyTo(alone, at);
        Assert.AreEqual("T::M needs System.Collections.Generic.List`1, which has another number of type parameters in .NET; that is outside the profile.", Reason(alone, "M"));

        Assert.AreEqual("T::N uses a type of the assembly::Max, which belongs to no type (IL offset 2); the runtime throws there.",
            Reason(TestAssemblies.WithParent(image, "Max", MetadataTokens.EntityHandle(0x1A000001)), "N"));
        Assert.AreEqual("Shape::Area has no body.", Reason(image, "Area", "Shape"));
    }

    /* The type of a Nullable and of a struct. No C# compiler writes such code either. */

    private const string Lengths = StructTypes + """
        public struct Small { public int X; public Small(int x) { X = x; } public int Get() => X; }
        public struct Big { public int A; public int B; public int C; public Big(int a) { A = a; B = a; C = a; } public int Get() => C; }
        public class Places { public int? I; public uint? U; public byte? Y; public Small S; }
        public delegate int OfInt(int? x, int y); public delegate int OfUInt(uint? x, int y); public delegate int OfSmall(Small x, int y); public delegate int OfObject(object x, int y); public delegate int OfBig(Big x, int y);
        public class Handlers { public Func<int?, int> I; public Func<uint?, int> U; public object O; }
        """;

    /// <summary>The image in which the first instruction of its kind in <c>M</c> names what the first one in <c>D</c> names.</summary>
    private static byte[] AsIn(byte[] image, ProgramOp op)
    {
        var operand = 0;
        TestAssemblies.WithToken(image, TestImage.Method(image, "D"), op, token => operand = token);
        return TestAssemblies.WithToken(image, TestImage.Method(image), op, _ => operand);
    }

    /// <summary>It writes as many zeros as its type is long. Of an <c>int?</c> that a <c>byte?</c> clears the value stays, and a rule that says 0 was proven.</summary>
    [TestMethod]
    [DataRow("public static int M(int a) { int? n = a; n = null; return n.GetValueOrDefault(); }", "byte?", 10, DisplayName = "a local variable")]
    [DataRow("public static int M(int? n) { n = null; return n.GetValueOrDefault(); }", "byte?", 2, DisplayName = "a parameter")]
    [DataRow("public static void M(Places p) { p.I = null; }", "byte?", 6, DisplayName = "a field")]
    [DataRow("public static int M(int? n) { n = null; return n.GetValueOrDefault(); }", "long?", 2, DisplayName = "a longer Nullable")]
    [DataRow("public static int M(int? n) { n = null; return n.GetValueOrDefault(); }", "double?", 2, DisplayName = "a Nullable outside the profile")]
    [DataRow("public static int M(int? n) { n = null; return n.GetValueOrDefault(); }", "TimeSpan", 2, DisplayName = "a struct of .NET")]
    [DataRow("public static int M(int? n) { n = null; return n.GetValueOrDefault(); }", "Small", 2, DisplayName = "a struct of the assembly on a Nullable")]
    [DataRow("public static int M(int? n) { n = null; return n.GetValueOrDefault(); }", "System.Numerics.BigInteger", 2, DisplayName = "a BigInteger on a Nullable")]
    [DataRow("public static bool M(System.Numerics.BigInteger n) { n = default; return n.IsZero; }", "int?", 2, DisplayName = "a Nullable on a BigInteger")]
    [DataRow("public static int M(Big b) { b = default; return b.C; }", "Small", 2, DisplayName = "a shorter struct")]
    [DataRow("public static int M(Big b) { b = default; return b.C; }", "int?", 2, DisplayName = "a Nullable on a struct")]
    public void InitobjOfAnotherTypeThanTheVariableIsRefused(string method, string other, int offset)
    {
        var image = Compile($"{method} public static void D({other} x) {{ x = default; }}", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        Assert.AreEqual($"T::M clears a variable with an initobj for another type (IL offset {offset}); that is outside the profile.", TestAssemblies.Refusal(AsIn(image, ProgramOp.Initobj), []));
    }

    /// <summary>An enum is the integer behind it, and <c>initobj</c> writes as many zeros for one as for the other.</summary>
    [TestMethod]
    [DataRow("public static bool M(Tone? t) { t = null; return t.HasValue; }", "int?", DisplayName = "an enum")]
    [DataRow("public static bool M(Wide? t) { t = null; return t.HasValue; }", "long?", DisplayName = "an enum over long")]
    [DataRow("public static bool M(int? t) { t = null; return t.HasValue; }", "Tone?", DisplayName = "an integer")]
    public void InitobjOfATypeWithTheSameValuesIsAccepted(string method, string other)
    {
        var image = Compile($"{method} public static void D({other} x) {{ x = default; }}", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        Expect.Accepted(TestAssemblies.Refusal(AsIn(image, ProgramOp.Initobj), []));
    }

    [TestMethod]
    public void InitobjOfAStructInAFieldKeepsItsReason()
        => StringAssert.StartsWith(TestAssemblies.Refusal(Compile("public static void M(Places p) { p.S = default; }", Lengths), []), "The method T::M has an invalid path: the instruction finds other values than it needs");

    /// <summary>
    /// Lean knows that a value is a <c>Nullable</c> or a struct, and not which one. The runtime reads and copies as many bytes as the type has: false rules about an empty <c>int?</c>
    /// read as a <c>long?</c>, and about a longer struct stored to the variable of a shorter one, were proven.
    /// </summary>
    [TestMethod]
    [DataRow(ProgramOp.Call, 2, "public static long M(int? a) => a.GetValueOrDefault(); public static long D(long? a) => a.GetValueOrDefault();", DisplayName = "a method of a Nullable")]
    [DataRow(ProgramOp.Call, 5, "public static int M(int a) { int? n = a; return n.GetValueOrDefault() + n.GetValueOrDefault(1); } public static uint D(uint a) { uint? n = a; return n.GetValueOrDefault() + n.GetValueOrDefault(1); }", DisplayName = "the constructor of a Nullable, in place")]
    [DataRow(ProgramOp.Newobj, 6, "public static int? M(int a) => a; public static uint? D(uint a) => a;", DisplayName = "a Nullable as the result")]
    [DataRow(ProgramOp.Call, 1, "static int I(int? a) => 1; static int U(uint? a) => 1; public static int M(int? a) => I(a); public static int D(uint? a) => U(a);", DisplayName = "a Nullable as an argument")]
    [DataRow(ProgramOp.Call, 5, "static int? I() => 1; static uint? U() => 1; public static int M() { var n = I(); return n.GetValueOrDefault(); } public static uint D() { var n = U(); return n.GetValueOrDefault(); }", DisplayName = "a Nullable in a local variable")]
    [DataRow(ProgramOp.Stfld, 2, "public static void M(Places p, int? a) { p.I = a; } public static void D(Places p, uint? a) { p.U = a; }", DisplayName = "a Nullable in a field")]
    [DataRow(ProgramOp.Call, 5, "public static int M(int a) { var s = new Small(a); return s.Get() + s.X; } public static int D(int a) { var s = new Big(a); return s.Get() + s.C; }", DisplayName = "the constructor of a struct, in place")]
    [DataRow(ProgramOp.Call, 2, "public static int M(Small s) => s.Get(); public static int D(Big s) => s.Get();", DisplayName = "a method of a struct")]
    [DataRow(ProgramOp.Ldfld, 1, "public static int M(Small s) => s.X; public static int D(Big s) => s.C;", DisplayName = "a field of a struct")]
    [DataRow(ProgramOp.Ldfld, 9, "public static int M(int a) { var s = new Small(a); return s.X + s.Get(); } public static int D(Big s) => s.C;", DisplayName = "a field of a struct in a local variable")]
    [DataRow(ProgramOp.Call, 5, "static Small S() => new Small(1); static Big B() => new Big(1); public static int M() { var s = S(); return s.X; } public static int D() { var s = B(); return s.C; }", DisplayName = "a struct in a local variable")]
    public void NullableOrStructInThePlaceOfAnotherIsRefused(ProgramOp op, int offset, string members)
    {
        var image = Compile(members, Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var extraction = ProgramExtractor.Extract(AsIn(image, op), TestImage.Method(image), []);
        Assert.AreEqual($"The method T::M uses a Nullable, an ImmutableArray or a struct as one of another type (IL offset {offset}); that is outside the profile.", extraction.Unsupported);
        Assert.IsNull(extraction.Image);
    }

    /// <summary>The model does not know the type of a delegate, and the runtime does not ask for it: the method takes its arguments from where it expects them.</summary>
    [TestMethod]
    [DataRow(ProgramOp.Ldftn, "OfInt f = T.I; return f(null, a);", "OfUInt f = T.U; return f(null, a);", DisplayName = "made for a method with another Nullable")]
    [DataRow(ProgramOp.Call, "return RunI(T.I, a);", "return RunU(T.U, a);", DisplayName = "called as another delegate")]
    [DataRow(ProgramOp.Ldftn, "OfInt f = T.I; return f(null, a);", "OfObject f = T.O; return f(null, a);", DisplayName = "an object in the place of a Nullable")]
    [DataRow(ProgramOp.Ldftn, "OfSmall f = T.S; return f(new Small(a), a);", "OfObject f = T.O; return f(null, a);", DisplayName = "an object in the place of a struct")]
    public void DelegateForAnotherNullableOrStructIsRefused(ProgramOp op, string body, string other)
    {
        var image = Compile($"static int I(int? x, int y) => y; static int U(uint? x, int y) => y; static int S(Small x, int y) => y; static int O(object x, int y) => y; static int RunI(OfInt f, int y) => f(null, y); static int RunU(OfUInt f, int y) => f(null, y); "
            + $"public static int M(int a) {{ {body} }} public static int D(int a) {{ {other} }}", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var reason = TestAssemblies.Refusal(AsIn(image, op), []);
        Expect.Refused(op == ProgramOp.Call ? "The method T::RunU calls a delegate, and the program makes one of T::I, which takes another Nullable or struct (IL offset " : "The method T::M calls a delegate, and the program makes one of T::", reason);
        StringAssert.EndsWith(reason, "); the model does not tell the two apart.");
    }

    [TestMethod]
    [DataRow("Func<int?, int, int> f = (x, y) => y; Func<int, int, int> g = (x, y) => y; return f(null, a) + g(a, a);", false, DisplayName = "a number, which the model tells apart")]
    [DataRow("Func<int?, int, int> f = (x, y) => y; Func<uint?, int> g = x => 1; return f(null, a) + g(null);", false, DisplayName = "another count")]
    [DataRow("Func<int?, int, int> f = (x, y) => y; Func<uint?, int, bool> g = (x, y) => true; return f(null, a) + (g(null, a) ? 1 : 0);", false, DisplayName = "another result")]
    [DataRow("Func<Cell, int, int> f = (x, y) => y; Func<object, int, int> g = (x, y) => y; return f(null, a) + g(null, a);", false, DisplayName = "two classes")]
    [DataRow("Func<int?, int, int> f = (x, y) => y; Func<uint?, int, int> g = (x, y) => y; return f(null, a) + g(null, a);", false, DisplayName = "another Nullable")]
    [DataRow("Func<Small, int> f = x => x.X; Func<Cell, int> g = x => x.A; return f(new Small(a)) + g(new Cell());", false, DisplayName = "a struct and a class")]
    [DataRow("Func<int?, int> f = x => a; Func<uint?, int> g = x => a; Func<int?, int> h = a > 0 ? f : null; return h == null ? g(null) : h(null);", false, DisplayName = "null as a delegate, and lambdas with a variable")]
    [DataRow("Func<int?, int> f = x => 1; if (a > 0) f = x => 2; Func<uint?, int> g = x => 1; return f(null) + g(null);", false, DisplayName = "one of two delegates of a type")]
    [DataRow("return RunI(T.I, a) + RunU(T.U, a) + RunI(MadeI(), a);", false, DisplayName = "delegates of the assembly, as arguments and as a result")]
    [DataRow("var h = new Handlers(); h.I = x => 1; h.U = x => 2; return h.I(null) + h.U(null);", false, DisplayName = "delegates in fields")]
    [DataRow("Func<object, int> f = x => 1; Func<Cell, int> g = f; Func<uint?, int> h = x => 1; return g(new Cell()) + h(null);", false, DisplayName = "a delegate as one of a type C# converts it to")]
    [DataRow("Func<int?, Func<uint?, int>> f = x => y => 1; Action<Cell> g = x => { }; Action<Small> h = x => { }; g(null); h(new Small(a)); return f(null)(null);", false, DisplayName = "a delegate that returns one, and actions")]
    [DataRow("Again f = x => 1; Func<uint?, int> g = x => 1; Func<Again, int> h = x => 1; return f(null) + g(null) + h(f);", false, DisplayName = "a delegate that takes one of its own type")]
    [DataRow("Action f = () => { }; Func<int?, int> g = x => 1; Func<uint?, int> h = x => 1; f(); return g(null) + h(null);", false, DisplayName = "an action without parameters")]
    [DataRow("Func<int?, int> g = x => 1; Func<uint?, int> h = x => 1; return Many(null) + g(null) + h(null);", true, DisplayName = "a delegate out of an array, whose type is not followed")]
    public void ProgramWithTwoKindsOfDelegates(string body, bool refused)
    {
        var reason = TestAssemblies.Refusal(Compile($"delegate int Again(Again again); static int I(int? x, int y) => y; static int U(uint? x, int y) => y; static OfInt MadeI() => T.I; static int RunI(OfInt f, int y) => f(null, y); static int RunU(OfUInt f, int y) => f(null, y); "
            + $"static int Many(Func<int?, int>[] many) => many[0](null); public static int M(int a) {{ {body} }}", Lengths), []);
        if (refused)
        {
            StringAssert.EndsWith(reason, "the model does not tell the two apart.");
        }
        else
        {
            Expect.Accepted(reason);
        }
    }

    /// <summary>The program has delegates of two types, and one token brings one to a call of the other. That is what the third pass has to find.</summary>
    [TestMethod]
    [DataRow(ProgramOp.Call, "return RunI(I1) + RunU(U1);", "return RunU(U1);", DisplayName = "the method it is given to")]
    [DataRow(ProgramOp.Newobj, "var f = new Func<int?, int>(I1); var g = new Func<uint?, int>(U1); return f(null) + g(null);", "var g = new Func<uint?, int>(U1); return g(null);", DisplayName = "the constructor")]
    [DataRow(ProgramOp.Ldftn, "OfInt f = new OfInt(I); OfUInt g = new OfUInt(U); return f(null, a) + g(null, a);", "OfUInt g = new OfUInt(U); return g(null, a);", DisplayName = "the method")]
    [DataRow(ProgramOp.Stfld, "var h = new Handlers(); h.I = I1; h.U = U1; return h.I(null) + h.U(null);", "var h = new Handlers(); h.U = U1; return h.U(null);", DisplayName = "the field it is stored to")]
    [DataRow(ProgramOp.Ldfld, "var h = new Handlers(); h.I = I1; h.U = U1; return h.I(null) + h.U(null);", "var h = new Handlers(); h.U = U1; return h.U(null);", DisplayName = "the field it is read from")]
    [DataRow(ProgramOp.Ldfld, "var h = new Handlers(); h.I = I1; h.U = U1; h.O = h; return h.I(null) + h.U(null);", "var h = new Handlers(); return h.O == null ? 1 : 2;", DisplayName = "a field of an unknown type")]
    [DataRow(ProgramOp.Call, "return RunI(MadeI()) + RunU(MadeU());", "return RunU(MadeU());", DisplayName = "the method that returns it")]
    [DataRow(ProgramOp.Ldsfld, "Func<int?, int> f = x => 1; Func<uint?, int> g = x => 2; return f(null) + g(null);", "Func<uint?, int> g = x => 3; return g(null);", DisplayName = "the static field that keeps it")]
    public void DelegateThatComesToACallOfAnotherTypeIsRefused(ProgramOp op, string body, string other)
    {
        var image = Compile("static int I(int? x, int y) => y; static int U(uint? x, int y) => y; [System.Runtime.CompilerServices.MethodImpl(256)] static int I1(int? x) => 1; static int U1(uint? x) => 2; "
            + "static Func<int?, int> MadeI() => I1; static Func<uint?, int> MadeU() => U1; static int RunI(Func<int?, int> f) => f(null); static int RunU(Func<uint?, int> f) => f(null); "
            + $"public static int M(int a) {{ {body} }} public static int D(int a) {{ {other} }}", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        StringAssert.EndsWith(TestAssemblies.Refusal(AsIn(image, op), []), "); the model does not tell the two apart.");
    }

    /// <summary>
    /// The reference to <c>Invoke</c> has a signature of its own. One that asks for another result than the type gives says nothing about the type, and .NET has no such method.
    /// </summary>
    [TestMethod]
    public void CallOfADelegateWithAnotherSignatureThanItsTypeIsRefused()
    {
        var image = Compile("public static int M(int a) { Func<int?, bool, int> f = (x, y) => 1; Func<uint?, bool, bool> g = (x, y) => y; return f(null, true) + (g(null, true) ? 1 : 0); }", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        // An instance method with two parameters: the result !2, then !0 and !1 (ECMA-335 II.23.2.2). Both calls use it.
        byte[] signature = [0x20, 2, 0x13, 2, 0x13, 0, 0x13, 1];
        image[image.AsSpan().IndexOf(signature) + 3] = 1;
        Assert.AreEqual(-1, image.AsSpan().IndexOf(signature));
        StringAssert.StartsWith(TestAssemblies.Refusal(image, []), "T::M uses System.Func`3::Invoke with parameters or a result that .NET does not have there (IL offset ");
    }

    /// <summary>
    /// The runtime looks for a member of .NET with the whole signature of the reference and throws a <c>MissingMethodException</c> where there is none. The kinds of the model say less: <c>!0</c> and <c>!1</c> of a
    /// <c>Func&lt;int, int&gt;</c> are the same there, and so are a <c>Row</c> and the type parameter it stands for. A false rule was proven.
    /// </summary>
    /// <param name="signature">The signature behind its length (ECMA-335 II.23.2.1).</param>
    [TestMethod]
    [DataRow("public static int M(int a) => Run(null, a); static int Run(Func<int, int> f, int a) => f(a);", "06200113011300", "06200113001300", "Run", "System.Func`2::Invoke", DisplayName = "the result of Func")]
    [DataRow("public static int M(int a) => Run(null, a); static int Run(Func<int, int> f, int a) => f(a);", "06200113011300", "0620011301081F", "Run", "System.Func`2::Invoke", DisplayName = "the argument instead of the type parameter, and bytes behind it")]
    [DataRow("public static void M(int a) => Run(null, a); static void Run(Action<int, int> f, int a) => f(a, a);", "0720020113001301", "0720020113011300", "Run", "System.Action`2::Invoke", DisplayName = "the parameters of Action")]
    [DataRow("public static bool M(int a) => Run(a); static bool Run(int a) { var f = new Func<int, int>(Id); return f == null; } static int Id(int a) => a;", "052002011C18", "052002011C19", "Run", "System.Func`2::.ctor", DisplayName = "the constructor of a delegate")]
    [DataRow("public static bool M(int a) => Run(a); static bool Run(int a) => new Loner() == null;", "03200001", "03200002", "Loner::.ctor", "System.Object::.ctor", DisplayName = "the constructor of object")]
    [DataRow("sealed class Ends : IDisposable { public void Dispose() { } } static void Run(Ends a) { using (a) { } } public static void M(int a) => Run(null);", "03200001", "03200002", "Run", "System.IDisposable::Dispose", DisplayName = "Dispose")]
    [DataRow("public static bool M(int? a) => Run(a); static bool Run(int? a) => a.HasValue;", "03200002", "03200008", "Run", "System.Nullable`1::get_HasValue", DisplayName = "a member of Nullable")]
    [DataRow("public static bool M(string a) => Run(a); static bool Run(string a) => a == \"x\";", "050002020E0E", "050002080E0E", "Run", "System.String::op_Equality", DisplayName = "a comparison of strings")]
    [DataRow("public static string M(string a) => Run(a); static string Run(string a) => a + a;", "0500020E0E0E", "0500021C0E0E", "Run", "System.String::Concat", DisplayName = "a join of strings")]
    [DataRow("public static string M(string a) => Run(a); static string Run(string a) => a + a + a + a + a;", "0500010E1D0E", "0500011C1D0E", "Run", "System.String::Concat", DisplayName = "the result of a join of an array")]
    [DataRow("public static bool M(string a) => Run(a); static bool Run(string a) => a[0] == 'x';", "0420010308", "0420010508", "Run", "System.String::get_Chars", DisplayName = "a character of a string")]
    [DataRow("public static void M(string a) => Run(a); static void Run(string a) => throw new ArgumentException(\"x\");", "042001010E", "042001011C", "Run", "System.ArgumentException::.ctor", DisplayName = "an exception")]
    public void AMemberOfNetWithASignatureItDoesNotHaveIsRefused(string members, string signature, string changed, string from, string member)
    {
        var image = Compile(members);
        ProgramExtraction Extracted() => ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number);
        Expect.Accepted(Extracted().Unsupported);
        Convert.FromHexString(changed).CopyTo(image, image.AsSpan().IndexOf(Convert.FromHexString(signature)));
        var reason = Extracted().Unsupported;
        StringAssert.StartsWith(reason, $"{(from.Contains(':', StringComparison.Ordinal) ? from : "T::" + from)} uses {member} with parameters or a result that .NET does not have there (IL offset ");
        StringAssert.EndsWith(reason, "); the runtime throws there.");
    }

    /// <summary>A class of .NET in the signature is compared by its name. Both constructors take a text and an object.</summary>
    [TestMethod]
    public void AnExceptionOutOfAnotherClassThanItsConstructorTakesIsRefused()
    {
        var image = Compile("public static void M(string a, Exception e) => throw new ArgumentException(a, e); static object Other(Version v) => v;");
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        byte Named(string name) => checked((byte)CodedIndex.TypeDefOrRef(md.TypeReferences.Single(t => md.StringComparer.Equals(md.GetTypeReference(t).Name, name))));
        byte[] signature = [0x20, 2, 0x01, 0x0E, 0x12, Named("Exception")];
        var changed = (byte[])image.Clone();
        changed[image.AsSpan().IndexOf(signature) + 5] = Named("Version");
        Assert.AreEqual("T::M uses System.ArgumentException::.ctor with parameters or a result that .NET does not have there (IL offset 2); the runtime throws there.", TestAssemblies.Refusal(changed, []));
    }

    /// <summary>The runtime gives the constructor of a delegate an object and the address of a method, whatever the DLL says it takes.</summary>
    [TestMethod]
    public void AConstructorOfADelegateOfTheAssemblyWithAnotherSignatureIsRefused()
    {
        var image = Compile("static int Id(int a) => a; public static bool M(int a) { var f = new Own(Id); return f == null; }");
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        Convert.FromHexString("052002011C08").CopyTo(image, image.AsSpan().IndexOf(Convert.FromHexString("052002011C18")));
        Assert.AreEqual("T::M uses Own::.ctor, a constructor of a delegate that does not take an object and the address of a method; that is outside the profile.", TestAssemblies.Refusal(image, []));
    }

    /// <summary>
    /// C# makes the delegate of a lambda on the one object of the class the lambda is written in. Nothing at runtime compares the two classes, and the method of another one would run on that object.
    /// </summary>
    [TestMethod]
    public void ACachedDelegateToAMethodOfAnotherClassThanItsObjectIsRefused()
    {
        var image = Compile("public static int M(int a) { Func<int, int> f = x => x; return f(a); } public static int D(Loner a) { Func<int, int> f = a.Add; return f(1); }", Types.Replace("public sealed class Loner {", "public sealed class Loner { public int Add(int x) => x;", StringComparison.Ordinal));
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image, "D"), []).Unsupported);
        Assert.AreEqual("T::M makes a delegate of another type than Action, Func or one of the assembly, or one to a method of another assembly or of another class than its object; that is outside the profile.", TestAssemblies.Refusal(AsIn(image, ProgramOp.Ldftn), []));
    }

    /// <summary>Nothing but the signature of the delegate names the type. It was missing in the table of classes, counted as a reference, and a false rule was proven.</summary>
    [TestMethod]
    [DataRow("OfBig", "default", DisplayName = "a struct")]
    [DataRow("OfUInt", "null", DisplayName = "a Nullable")]
    public void DelegateThatTakesATypeNothingElseUsesIsRefused(string other, string value)
    {
        var image = Compile($"static int First(object x, int y) => y; public static int M(int a) {{ OfObject f = First; return f(null, a); }} public static int D({other} f, int a) => f({value}, a);", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var extraction = ProgramExtractor.Extract(AsIn(image, ProgramOp.Callvirt), TestImage.Method(image), []);
        StringAssert.StartsWith(extraction.Unsupported, "The method T::M has an invalid path: the instruction finds other values than it needs");
        var taken = extraction.Rejected!.Externals.Single(e => e.Kind == ExternalKind.DelegateInvoke).Parameters[0].Class;
        Assert.Contains(c => c.Token == taken, extraction.Rejected.Classes, "Lean needs the class in the table to refuse the path.");
    }

    /// <summary><c>SequenceEqual</c> calls the delegate a comparer was made of, with two entries.</summary>
    [TestMethod]
    [DataRow("long?", DisplayName = "a Nullable")]
    [DataRow("Small", DisplayName = "a struct")]
    public void ComparerThatTakesANullableOrAStructIsRefused(string type)
    {
        const string equal = "System.Linq.Enumerable.SequenceEqual(a, a, System.Collections.Generic.EqualityComparer<";
        var image = Compile($"static bool Same(Loner x, Loner y) => true; static bool Other({type} x, {type} y) => true; public static bool M(Loner[] a) => {equal}Loner>.Create(Same)); public static bool D({type}[] a) => {equal}{type}>.Create(Other));", Lengths);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        // EqualityComparer.Create is the first call.
        Expect.Refused("The method T::M uses System.Collections.Generic.EqualityComparer`1::Create, which is not part of the assembly", TestAssemblies.Refusal(AsIn(image, ProgramOp.Call), []));
        // No array the model describes has such entries, so neither is there a comparer for them.
        StringAssert.StartsWith(ProgramExtractor.Extract(image, TestImage.Method(image, "D"), []).Unsupported, "T::D uses a generic method outside the profile");
        StringAssert.EndsWith(TestAssemblies.Refusal(AsIn(image, ProgramOp.Ldftn), []), "calls a delegate, and the program makes one of T::Other, which takes another Nullable or struct (IL offset 35); the model does not tell the two apart.");
        // A comparison and another lambda, each for its own type.
        Expect.Accepted(TestAssemblies.Refusal(Compile($"public static bool M(Loner[] a) {{ Func<{type}, {type}, bool> f = (x, y) => true; return f(default, default) && {equal}Loner>.Create((x, y) => true)); }}", Lengths), []));
    }

    /* The exact types where the program calls SequenceEqual (ADR-14) */

    private const string Entries = """
        using System; using System.Collections; using System.Collections.Generic; using System.Linq;
        public interface IKey { }
        public sealed class Row : IKey { public int A; }
        public sealed class Cell { public int A; }
        public class Open { public int A; }
        public class Half : Open { }
        public class Rest : Open { }
        public enum Tone { Low, High }
        public class Rows : IEnumerable<Row> { public IEnumerator<Row> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; }
        public class Shorter : Rows { }
        public interface IRows : IReadOnlyList<Row> { }
        public class ByContent : IEqualityComparer<Row> { public bool Equals(Row x, Row y) => x == y; public int GetHashCode(Row x) => 0; }
        public class OfCells : IEqualityComparer<Cell> { public bool Equals(Cell x, Cell y) => x == y; public int GetHashCode(Cell x) => 0; }
        public class Circle : IEqualityComparer<IEqualityComparer<Circle>> { public bool Equals(IEqualityComparer<Circle> x, IEqualityComparer<Circle> y) => true; public int GetHashCode(IEqualityComparer<Circle> x) => 0; }
        public class Pair<TItem> : IEnumerable<TItem> { public IEnumerator<TItem> GetEnumerator() => null; IEnumerator IEnumerable.GetEnumerator() => null; }
        public class Holder { public Row[] R; public Cell[] C; public object O; public IEnumerable<Row> S; }
        public static class Shared { public static readonly List<int> I = new List<int>(); public static readonly List<long> L = new List<long>(); }
        public delegate bool OnRows(Row[] rows); public delegate bool OnCells(Cell[] cells);
        """;

    private const string EntryMembers = """
        static bool SameRow(Row x, Row y) => x == y; static bool SameCell(Cell x, Cell y) => x == y; static bool SameOpen(Open x, Open y) => x == y; static bool SameObject(object x, object y) => x == y;
        static bool SameKey(IKey x, IKey y) => x == y; static bool SameNumber(int x, int y) => x == y; static bool SameTone(Tone x, Tone y) => x == y;
        static Row[] MadeRows() => new Row[1]; static Cell[] MadeCells() => new Cell[1];
        static bool OfRows(Row[] a, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(a, a, c); static bool OfCells(Cell[] a, IEqualityComparer<Cell> c) => Enumerable.SequenceEqual(a, a, c);
        static bool TakesRows(Row[] a) => OfRows(a, null); static bool TakesCells(Cell[] a) => OfCells(a, null);
        static bool RunRows(OnRows f, Row[] a) => f(a); static bool RunCells(OnCells f, Cell[] a) => f(a);

        """;

    private static string OtherType(int offset)
        => $"uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset {offset}); that is outside the profile.";

    /// <summary>
    /// The call names the type of the entries. For a list or a comparer of another class the runtime does not find the interface and throws <c>EntryPointNotFoundException</c>; an array of another class
    /// .NET 11.0.1 takes, and the comparer then gets objects of that class. The model has one kind of value for all of them, and a rule that is false was proven.
    /// </summary>
    [TestMethod]
    [DataRow(ProgramOp.Call, "M", 3, "M(Row[] a, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(a, a, c);", "D(Cell[] a, IEqualityComparer<Cell> c) => Enumerable.SequenceEqual(a, a, c);", DisplayName = "the entries of the call")]
    [DataRow(ProgramOp.Call, "M", 3, "M(List<Row> a, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(a, a, c);", "D(List<Cell> a, IEqualityComparer<Cell> c) => Enumerable.SequenceEqual(a, a, c);", DisplayName = "the entries of the call on lists")]
    [DataRow(ProgramOp.Call, "M", 3, "M(Open[] a, IEqualityComparer<Open> c) => Enumerable.SequenceEqual(a, a, c);", "D(Half[] a, IEqualityComparer<Half> c) => Enumerable.SequenceEqual(a, a, c);", DisplayName = "a derived class")]
    [DataRow(ProgramOp.Call, "M", 3, "M(int[] a, IEqualityComparer<int> c) => Enumerable.SequenceEqual(a, a, c);", "D(object[] a, IEqualityComparer<object> c) => Enumerable.SequenceEqual(a, a, c);", DisplayName = "an object for a number")]
    [DataRow(ProgramOp.Call, "M", 3, "M(Tone[] a, IEqualityComparer<Tone> c) => Enumerable.SequenceEqual(a, a, c);", "D(int[] a, IEqualityComparer<int> c) => Enumerable.SequenceEqual(a, a, c);", DisplayName = "a number for an enum")]
    [DataRow(ProgramOp.Call, "M", 3, "M(Row[][] a, IEqualityComparer<Row[]> c) => Enumerable.SequenceEqual(a, a, c);", "D(Row[] a, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(a, a, c);", DisplayName = "arrays of arrays")]
    [DataRow(ProgramOp.Call, "M", 3, "M(Row[] a, IEqualityComparer<Row> c) => Enumerable.SequenceEqual<Row>(a, a, c);", "D(Row[] a, IEqualityComparer<IKey> c) => Enumerable.SequenceEqual<IKey>(a, a, c);", DisplayName = "a comparer that cannot take each entry")]
    [DataRow(ProgramOp.Call, "M", 3, "M(Circle[] a) => Enumerable.SequenceEqual(a, a, null);", "D(IEqualityComparer<Circle>[] a) => Enumerable.SequenceEqual(a, a, null);", DisplayName = "a question without an end")]
    [DataRow(ProgramOp.Call, "M", 30, "M(Row[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Row>.Create(SameRow));", "D(Cell[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Cell>.Create(SameCell));", DisplayName = "the class of the comparer")]
    [DataRow(ProgramOp.Newobj, "M", 9, "M(Row[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Row>.Create(new Func<Row, Row, bool>(SameRow)));", "D(Cell[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Cell>.Create(new Func<Cell, Cell, bool>(SameCell)));", DisplayName = "the delegate of the comparer")]
    [DataRow(ProgramOp.Ldftn, "M", 9, "M(Row[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Row>.Create(new Func<Row, Row, bool>(SameRow)));", "D(Cell[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Cell>.Create(new Func<Cell, Cell, bool>(SameCell)));", DisplayName = "the method of the delegate")]
    [DataRow(ProgramOp.Newobj, "M", 7, "M(Row[] a) => Enumerable.SequenceEqual(a, a, new ByContent());", "D(Cell[] a) => Enumerable.SequenceEqual(a, a, new OfCells());", DisplayName = "a comparer of the assembly")]
    [DataRow(ProgramOp.Call, "M", 2, "M(Row[] a, IEqualityComparer<Row> c) => OfRows(a, c);", "D(Cell[] a, IEqualityComparer<Cell> c) => OfCells(a, c);", DisplayName = "an argument")]
    [DataRow(ProgramOp.Call, "M", 5, "M(IEqualityComparer<Row> c) { var a = MadeRows(); return Enumerable.SequenceEqual(a, a, c); }", "D(IEqualityComparer<Cell> c) { var a = MadeCells(); return Enumerable.SequenceEqual(a, a, c); }", DisplayName = "a result in a local variable")]
    [DataRow(ProgramOp.Newarr, "M", 6, "M(IEqualityComparer<Row> c) { var a = new Row[1]; return Enumerable.SequenceEqual(a, a, c); }", "D(IEqualityComparer<Cell> c) { var a = new Cell[1]; return Enumerable.SequenceEqual(a, a, c); }", DisplayName = "a new array")]
    [DataRow(ProgramOp.Newarr, "MadeRows", 6, "M(IEqualityComparer<Row> c) => OfRows(MadeRows(), c);", "D() => new Cell[1] == null;", DisplayName = "a new array as a result")]
    [DataRow(ProgramOp.Call, "M", 5, "M(IEqualityComparer<Row> c) { var a = Array.Empty<Row>(); return Enumerable.SequenceEqual(a, a, c); }", "D(IEqualityComparer<Cell> c) { var a = Array.Empty<Cell>(); return Enumerable.SequenceEqual(a, a, c); }", DisplayName = "Array.Empty")]
    [DataRow(ProgramOp.Stfld, "M", 2, "M(Holder h, Row[] a, IEqualityComparer<Row> c) { h.R = a; return Enumerable.SequenceEqual(h.R, h.R, c); }", "D(Holder h, Cell[] a) { h.C = a; return true; }", DisplayName = "the field it is stored to")]
    [DataRow(ProgramOp.Ldfld, "M", 13, "M(Holder h, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(h.R, h.R, c);", "D(Holder h) => h.C == null;", DisplayName = "the field it is read from")]
    [DataRow(ProgramOp.Ldfld, "M", 13, "M(Holder h, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(h.S, h.S, c);", "D(Holder h) => h.O == null;", DisplayName = "a field of an unknown type")]
    [DataRow(ProgramOp.Callvirt, "M", 13, "M(Row[] a) { var f = new Func<Row[], bool>(TakesRows); return f(a); }", "D(Cell[] a) { var f = new Func<Cell[], bool>(TakesCells); return f(a); }", DisplayName = "the call of a delegate")]
    [DataRow(ProgramOp.Ldftn, "M", 7, "M(Row[] a) { var f = new Func<Row[], bool>(TakesRows); return f(a); }", "D(Cell[] a) { var f = new Func<Cell[], bool>(TakesCells); return f(a); }", DisplayName = "the method of a delegate that hands an array on")]
    [DataRow(ProgramOp.Call, "M", 13, "M(Row[] a) => RunRows(new OnRows(TakesRows), a);", "D(Cell[] a) => RunCells(new OnCells(TakesCells), a);", DisplayName = "a delegate of the assembly")]
    [DataRow(ProgramOp.Ldsfld, "M", 7, "M(int[] a) => Enumerable.SequenceEqual(a, Shared.I, null);", "D(long[] a) => Enumerable.SequenceEqual(a, Shared.L, null);", DisplayName = "a list in a static field")]
    [DataRow(ProgramOp.Ldsfld, "M", 2, "M(Row[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Row>.Create((x, y) => true));", "D(Cell[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Cell>.Create((x, y) => false));", DisplayName = "the delegate of a lambda")]
    public void SequenceEqualOnEntriesOfAnotherTypeIsRefused(ProgramOp op, string changed, int offset, string method, string other)
    {
        var image = Compile($"{EntryMembers} public static bool {method} public static bool {other}", Entries);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var operand = 0;
        TestAssemblies.WithToken(image, TestImage.Method(image, "D"), op, token => operand = token);
        var extraction = ProgramExtractor.Extract(TestAssemblies.WithToken(image, TestImage.Method(image, changed), op, _ => operand), TestImage.Method(image), []);
        Assert.AreEqual($"The method T::{changed} {OtherType(offset)}", extraction.Unsupported);
        Assert.IsNull(extraction.Image);
    }

    /// <summary>One of two paths brings an array of another class. Whichever comes first, the value where they meet is not one of the class the call names.</summary>
    [TestMethod]
    [DataRow("R", DisplayName = "the path that jumps")]
    [DataRow("Q", DisplayName = "the path that does not")]
    public void SequenceEqualOnEntriesOfAnotherTypeOnOnePathIsRefused(string field)
    {
        var image = Compile("public static bool M(Holder h, int n, IEqualityComparer<Row> c) => Enumerable.SequenceEqual(n > 0 ? h.R : h.Q, h.R, c); public static object R(Holder h) => h.R; public static object Q(Holder h) => h.Q; public static object C(Holder h) => h.C;", Entries.Replace("public Row[] R;", "public Row[] R, Q;", StringComparison.Ordinal));
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        string Load(string name)
        {
            var operand = 0;
            TestAssemblies.WithToken(image, TestImage.Method(image, name), ProgramOp.Ldfld, token => operand = token);
            return "7B" + Convert.ToHexString(BitConverter.GetBytes(operand));
        }

        // Q stands there once, R a second time as the other argument.
        var changed = TestAssemblies.WithCode(image, TestImage.Method(image), Load(field) + (field == "R" ? "02" : "2B"), Load("C") + (field == "R" ? "02" : "2B"));
        Assert.AreEqual($"The method T::M {OtherType(25)}", TestAssemblies.Refusal(changed, []));
    }

    /// <summary>What these derive from the DLL of the program does not say.</summary>
    private static readonly byte[] Library = TestAssemblies.Compile("Library", "public class LibraryFault : System.Exception { } public sealed class LibraryHandle : System.IDisposable { public void Dispose() { } }");

    /// <summary>
    /// A type that is not known goes into a place for an interface. That alone changes nothing, and C# does it with every collection that is not in the core library of .NET. The type the place names just says nothing any more: what is read
    /// there does not go to <c>SequenceEqual</c>, wherever the place is and whichever of the methods comes first.
    /// </summary>
    [TestMethod]
    [DataRow("M(SortedSet<Row> s, Row[] r) { IEnumerable<Row> x = s; return x.Asked() && Of(r); }", "M", DisplayName = "a local variable")]
    [DataRow("M(SortedSet<Row> s, Row[] r) => Take(s, r, null) && Of(r); static bool Take(SortedSet<Row> s, Row[] r, IEnumerable<Row> x) { if (r == null) x = s; return x.Asked(); }", "Take", DisplayName = "a parameter that is set")]
    [DataRow("M(SortedSet<Row> s, Row[] r) => Take(s) && Of(r); static bool Take(IEnumerable<Row> x) => x.Asked();", "Take", DisplayName = "an argument")]
    [DataRow("M(SortedSet<Row> s, Row[] r) => Give(s).Asked() && Of(r); static IEnumerable<Row> Give(SortedSet<Row> s) => s;", "M", DisplayName = "a result")]
    [DataRow("M(SortedSet<Row> s, Row[] r, Holder h) => Read(h) && Put(h, s) && Of(r); static bool Read(Holder h) => h.S.Asked(); static bool Put(Holder h, SortedSet<Row> s) { h.S = s; return true; }", "Read", DisplayName = "a field")]
    [DataRow("M(SortedSet<Row> s, Row[] r) => new Kept(s).S.Asked() && Of(r);", "M", DisplayName = "an argument of a constructor")]
    [DataRow("M(SortedSet<Row> s, Row[] r) => new Small(s).S.Asked() && Of(r);", "M", DisplayName = "an argument of the constructor of a struct")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { var x = new Small(null); return x.Take(s) && Of(r); }", "Small::Take", DisplayName = "an argument of a method of a struct")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { Func<IEnumerable<Row>, bool> f = Take; return f(s) && Of(r); } static bool Take(IEnumerable<Row> x) => x.Asked();", "Take", DisplayName = "an argument of a delegate")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { Func<SortedSet<Row>, bool> f = Take; return f(s) && Of(r); } static bool Take(IEnumerable<Row> x) => x.Asked();", "Take", DisplayName = "a parameter of the method of a delegate")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { Func<SortedSet<Row>, IEnumerable<Row>> f = Give; return f(s).Asked() && Of(r); } static IEnumerable<Row> Give(SortedSet<Row> s) => s;", "M", DisplayName = "a result behind a delegate")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { Func<SortedSet<Row>, IEnumerable<Row>> f = Give; return f(s).Asked() && Of(r); } static SortedSet<Row> Give(SortedSet<Row> s) => s;", "M", DisplayName = "the result of the method of a delegate")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { Upper u = new Lower(); return u.Take(s) && Of(r); }", "Lower::Take", DisplayName = "an argument of an override")]
    [DataRow("M(SortedSet<Row> s, Row[] r) { Upper u = new Lower(); return u.Give(s).Asked() && Of(r); }", "M", DisplayName = "a result of an override")]
    [DataRow("M(LibraryFault[] s, Row[] r) { IReadOnlyList<Exception> x = s; return x.Asked() && Of(r); }", "M", DisplayName = "an array of a class of another assembly as one of its base class")]
    [DataRow("M(SortedSet<Row>[] s, Row[] r) { IEnumerable<ISet<Row>> x = s; return x.Asked() && Of(r); }", "M", DisplayName = "an array of collections of .NET")]
    [DataRow("M(LinkedList<Row> s, Row[] r, int n) { IEnumerable<Row> x = n > 0 ? s : r; return x.Asked() && Of(r); }", "M", DisplayName = "a collection on one path")]
    public void AnUnknownTypeInAPlaceIsRefusedOnlyWhereSequenceEqualGetsIt(string method, string asks)
    {
        const string types = Entries + """

            public class Kept { public readonly IEnumerable<Row> S; public Kept(IEnumerable<Row> s) { S = s; } }
            public readonly struct Small { public readonly IEnumerable<Row> S; public Small(IEnumerable<Row> s) { S = s; } public bool Take(IEnumerable<Row> x) => x.Asked(); }
            public abstract class Upper { public abstract bool Take(IEnumerable<Row> x); public abstract IEnumerable<Row> Give(SortedSet<Row> s); }
            public sealed class Lower : Upper { public override bool Take(IEnumerable<Row> x) => x.Asked(); public override IEnumerable<Row> Give(SortedSet<Row> s) => s; }
            """;
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            string? Asking(string how)
            {
                var image = Compile($"static bool Of(Row[] a) => Enumerable.SequenceEqual(a, a, null); public static bool {method}".Replace(".Asked()", how, StringComparison.Ordinal), types.Replace(".Asked()", how, StringComparison.Ordinal), optimization, Library);
                return TestAssemblies.Refusal(image, [Library], texts: IrText.Number);
            }

            Expect.Accepted(Asking(" == null"), optimization.ToString());
            var refused = Asking(".SequenceEqual(null, null)");
            StringAssert.StartsWith(refused, $"The method {(asks.Contains(':', StringComparison.Ordinal) ? asks : "T::" + asks)} uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset ", optimization.ToString());
        }
    }

    /// <summary>A delegate runs its method without a check, so here an unknown type is not enough, although C# compiles both and .NET runs them. The neighbours are the same delegates of known types.</summary>
    [TestMethod]
    [DataRow("M(Row[] a) { Func<LibraryFault> f = Late; Func<Exception> g = f; return g() == null && OfRows(a, null); }", true, DisplayName = "one of another type through a class of another assembly")]
    [DataRow("M(Row[] a) { Func<ArgumentException> f = Fail; Func<Exception> g = f; return g() == null && OfRows(a, null); }", false, DisplayName = "one of another type through a class of the core library")]
    [DataRow("M(Row[] a) { Func<Exception> g = Fail; return g() == null && OfRows(a, null); }", false, DisplayName = "one that has the type from the start")]
    [DataRow("M(Row[] a, Wide<int> w) { Func<Wide<int>, bool> f = TakesOpen; return f(w) && OfRows(a, null); }", false, DisplayName = "one for a generic class where the method takes a class")]
    [DataRow("M(Row[] a, Half w) { Func<Half, bool> f = TakesOpen; return f(w) && OfRows(a, null); }", false, DisplayName = "one for a derived class")]
    public void ADelegateOfAnUnknownTypeIsNotCalled(string method, bool refused)
    {
        var reason = TestAssemblies.Refusal(Compile($"{EntryMembers} static ArgumentException Fail() => null; static LibraryFault Late() => null; static bool TakesOpen(Open x) => x == null; public static bool {method}", Entries + " public class Wide<TItem> : Open { }", references: Library), [Library]);
        Assert.AreEqual(refused, reason?.StartsWith("The method T::M uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset ", StringComparison.Ordinal) ?? false, reason);
    }

    private const string Bound = Entries + """

        public class ByRows : ByContent { public bool Go(Row[] a) => Enumerable.SequenceEqual(a, a, this); public bool No(Row[] a) => a == null; public ByRows Me() => this; }
        public class ByMore : ByRows { }
        public class Listed : Rows { public bool With(Row[] a) => Enumerable.SequenceEqual(this, a, null); }
        public class Kept { public ByRows B; public object O; }
        """;

    /// <summary>
    /// The object a delegate is made on becomes the first argument of its method without any comparison. As the comparer of a <c>SequenceEqual</c> it was believed to be of the class of the method, and a false rule was
    /// proven while .NET threw <c>EntryPointNotFoundException</c>.
    /// </summary>
    [TestMethod]
    [DataRow(ProgramOp.Newobj, "M(Row[] a) { Func<Row[], bool> f = new ByRows().Go; return f(a); }", "D() => new OfCells() == null;", "T::M", 11, DisplayName = "a comparer of another class")]
    [DataRow(ProgramOp.Newobj, "M(Row[] a) { Func<Row[], bool> f = new Listed().With; return f(a); }", "D() => new Shorter() == null;", "T::M", 11, DisplayName = "a sequence of another class")]
    [DataRow(ProgramOp.Ldfld, "M(Row[] a, Kept k) { Func<Row[], bool> f = k.B.Go; return f(a); }", "D(Kept k) => k.O == null;", "T::M", 12, DisplayName = "an object of an unknown class")]
    public void ADelegateOnAnObjectOfAnotherClassIsRefused(ProgramOp op, string method, string other, string where, int offset)
    {
        var image = Compile($"public static bool {method} public static bool {other}", Bound);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        Assert.AreEqual($"The method {where} {OtherType(offset)}", TestAssemblies.Refusal(AsIn(image, op), []));
    }

    [TestMethod]
    [DataRow("M(Row[] a) { Func<Row[], bool> f = new ByMore().Go; return f(a); }", DisplayName = "a derived class")]
    [DataRow("M(Row[] a, ByRows b) { Func<Row[], bool> f = b.Me().Go; return f(a) && b.Go(a); }", DisplayName = "a result")]
    [DataRow("M(Row[] a, Pair<Row> p) { Func<Row[], bool> f = p.Asks; return f(a) && Enumerable.SequenceEqual(a, a, null); }", DisplayName = "a generic class that the method does not use")]
    public void ADelegateOnAnObjectOfItsClassIsAccepted(string method)
    {
        var reason = TestAssemblies.Refusal(Compile($"public static bool {method}", Bound.Replace("public class Pair<TItem> : IEnumerable<TItem> {", "public class Asker { public bool Asks(Row[] a) => a == null; } public class Pair<TItem> : Asker, IEnumerable<TItem> {", StringComparison.Ordinal)), []);
        Expect.Accepted(reason);
    }

    private const string Initialized = Entries + """

        public class Held { public readonly List<int> L; public Held(List<int> l) { L = l; } }
        public class Longer : Held { public Longer(int n, List<int> l) : base(l) { } }
        public class Compared { public readonly Func<int, int, bool> F; public Compared(Func<int, int, bool> f) { F = f; } }
        public static class Numbers { public static readonly List<int> I = new List<int>(); }
        public static class Any { public static readonly IEnumerable<int> I = new List<int>(); }
        public static class Inside { public static readonly Held H = new Held(new List<int>()); }
        public static class Base { public static readonly Longer H = new Longer(1, new List<int>()); }
        public static class Again { public static readonly List<int> I = new List<int>(); public static readonly Held H = new Held(I); }
        public static class Empty { public static readonly Held H = new Held(null); }
        public delegate bool OnHeld(Held h); public class Taken { public readonly OnHeld F; public Taken(OnHeld f) { F = f; } } public class Told { public readonly Action<int> F; public Told(Action<int> f) { F = f; } }
        public static class Other { public static readonly IEnumerable<int> I = new HashSet<int>(); public static readonly Compared C = new Compared((x, y) => x == y); public static readonly Taken O = new Taken(h => h == null); public static readonly Told A = new Told(x => { }); }
        """;

    /// <summary>
    /// What an initializer stores is not in the code of the program. A list of an enum is one of numbers in the model, and any object can be an <c>IEnumerable</c>, so the types of the fields were believed. .NET
    /// throws <c>EntryPointNotFoundException</c> in each of these.
    /// </summary>
    [TestMethod]
    [DataRow("Numbers", "Numbers.I", 11, DisplayName = "a list")]
    [DataRow("Any", "Any.I", 11, DisplayName = "a list as an interface")]
    [DataRow("Inside", "Inside.H.L", 21, DisplayName = "a field of an object")]
    [DataRow("Base", "Base.H.L", 21, DisplayName = "a field of the base class")]
    [DataRow("Again", "Again.H.L", 21, DisplayName = "a field that gets what another one holds")]
    public void AListOfAnotherTypeInAStaticObjectIsRefused(string type, string list, int offset)
    {
        var image = Compile($"public static bool M() => Enumerable.SequenceEqual({list}, {list}, null); public static bool D() => new List<Tone>() == null;", Initialized);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var operand = 0;
        TestAssemblies.WithToken(image, TestImage.Method(image, "D"), ProgramOp.Newobj, token => operand = token);
        Assert.AreEqual($"The method T::M {OtherType(offset)}", TestAssemblies.Refusal(TestAssemblies.WithToken(image, TestImage.Method(image, ".cctor", type), ProgramOp.Newobj, _ => operand), []));
    }

    /// <summary>What such an object holds has the type of what the initializer stores.</summary>
    [TestMethod]
    [DataRow("Other.I.SequenceEqual(Other.I, null)", DisplayName = "a collection that is compared")]
    [DataRow("Other.I == null", DisplayName = "a collection that is not")]
    [DataRow("Other.C.F(1, 2)", DisplayName = "a delegate that is called")]
    [DataRow("Other.C.F == null", DisplayName = "a delegate that is not")]
    [DataRow("Other.O.F(null)", DisplayName = "a delegate of the assembly")]
    [DataRow("Other.A.F(1)", DisplayName = "a delegate without a result")]
    [DataRow("Empty.H.L.SequenceEqual(Empty.H.L, null)", DisplayName = "null")]
    public void AStaticObjectHoldsWhatItsInitializerStores(string asks)
        => Expect.Accepted(TestAssemblies.Refusal(Compile($"public static bool M(Row[] a) {{ {(asks.StartsWith("Other.A", StringComparison.Ordinal) ? asks + "; return" : "return " + asks + " &&")} Enumerable.SequenceEqual(a, a, null); }}", Initialized), []));

    /// <summary>The delegate of a lambda is one of its type only if the method takes and returns what that says. That matters only where the delegate is called.</summary>
    [TestMethod]
    [DataRow(1, "(1, 2)", DisplayName = "another result")]
    [DataRow(2, "(1, 2)", DisplayName = "another number of parameters")]
    [DataRow(3, "(1, 2)", DisplayName = "another parameter")]
    [DataRow(1, " == null", DisplayName = "a delegate that is not called")]
    public void TheDelegateOfAnotherLambdaInAStaticObjectIsNotCalled(int lambda, string asks)
    {
        var image = Compile($"public static bool M() => Several.C.F{asks};", Initialized + """

            public static class Several
            {
                public static readonly Compared C = new Compared((x, y) => x == y);
                public static readonly Func<int, int, int> R = (x, y) => x; public static readonly Func<int, bool> N = x => true; public static readonly Func<long, int, bool> P = (x, y) => true;
            }
            """);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var initializer = TestImage.Method(image, ".cctor", "Several");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var code = pe.GetMethodBody(pe.GetMetadataReader().GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(initializer)).RelativeVirtualAddress).GetILBytes()!;
        var made = Enumerable.Range(0, code.Length - 5).Where(at => code[at] == 0xFE && code[at + 1] == 0x06).Select(at => Convert.ToHexString(code, at, 6)).ToList();
        Assert.HasCount(4, made);
        Assert.AreEqual(asks[0] == ' ' ? null : $"The method T::M {OtherType(12)}", TestAssemblies.Refusal(TestAssemblies.WithCode(image, initializer, made[0], made[lambda]), []));
    }

    /// <summary>What C# writes in the text of an exception goes to a method of .NET, and nothing in the model depends on it.</summary>
    [TestMethod]
    public void AnUnknownTypeForAMethodOfAnotherAssemblyIsAccepted()
    {
        var image = Compile("""
            static readonly HashSet<string> Names = new HashSet<string>();
            public static bool M(Row[] a, int n) { if (n < 0) throw new ArgumentException("Known are " + string.Join(", ", Names)); return Enumerable.SequenceEqual(a, a, null); }
            """, Entries);
        Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number).Unsupported);
    }

    /// <summary>What C# converts without a cast stays accepted: an array of a derived class is one of the base class, and a comparer of the base class takes the derived one.</summary>
    [TestMethod]
    [DataRow("M(Half[] a, Open[] b) => Enumerable.SequenceEqual(a, b, EqualityComparer<Open>.Create(SameOpen));", DisplayName = "a derived class")]
    [DataRow("M(Row[] a, List<Row> b) => Enumerable.SequenceEqual<IKey>(a, b, EqualityComparer<IKey>.Create(SameKey));", DisplayName = "an interface of the class")]
    [DataRow("M(Row[] a) => Enumerable.SequenceEqual<object>(a, a, EqualityComparer<object>.Create(SameObject));", DisplayName = "object")]
    [DataRow("M(Row[] a) => Enumerable.SequenceEqual<Row>(a, a, EqualityComparer<object>.Create(SameObject));", DisplayName = "a comparer of objects")]
    [DataRow("M(Row[] a) { Func<object, object, bool> f = SameObject; return Enumerable.SequenceEqual(a, a, EqualityComparer<Row>.Create(f)); }", DisplayName = "a delegate on objects")]
    [DataRow("M(Row[] a) => Enumerable.SequenceEqual(a, a, EqualityComparer<Row>.Create(SameObject, x => x.A));", DisplayName = "a method on objects, and one for the hash")]
    [DataRow("M(Row[] a, Row[] b) { IEnumerable<Row> x = a; IReadOnlyList<Row> y = b; ICollection<Row> z = a; IReadOnlyCollection<Row> u = y; IList<Row> v = b; return x.SequenceEqual(y, null) && z.SequenceEqual(u, null) && v.SequenceEqual(x, null); }", DisplayName = "interfaces of an array")]
    [DataRow("M(IList<Row> a, IReadOnlyList<Half> b) { ICollection<Row> x = a; IReadOnlyCollection<Open> y = b; IEnumerable<Open> z = y; return x.SequenceEqual(a, null) && y.SequenceEqual(z, null); }", DisplayName = "interfaces of an interface")]
    [DataRow("M(Row[] a, List<Row> b, int n) { IEnumerable<Row> x = n > 0 ? a : b; return x.SequenceEqual(n > 1 ? a : null, null); }", DisplayName = "one of two types")]
    [DataRow("M(Half[] a, Rest[] b, int n) { Open[] x = n > 0 ? a : b; return Enumerable.SequenceEqual<Open>(x, n > 0 ? a : n > 1 ? b : a, EqualityComparer<Open>.Create(SameOpen)); }", DisplayName = "one of two derived classes")]
    [DataRow("M(Row[] a) { Row[] x = null; return Enumerable.SequenceEqual(a, x, null) && Enumerable.SequenceEqual(a, null, null); }", DisplayName = "null")]
    [DataRow("M(Row[] a) => Enumerable.SequenceEqual(a, a, new ByContent());", DisplayName = "a comparer of the assembly")]
    [DataRow("M(Row[] a, ByContent c) { object o = c; return Enumerable.SequenceEqual(a, new Shorter(), (ByContent)o); }", DisplayName = "a comparer behind a cast, and a class with rows")]
    [DataRow("M(IRows a) { IReadOnlyList<Row> x = a; return Enumerable.SequenceEqual(a, x, null); }", DisplayName = "an interface of the assembly")]
    [DataRow("M(Row[][] a, IEqualityComparer<Row[]> c) { Row[] x = a[0]; return Enumerable.SequenceEqual(x, a[1], null) && Enumerable.SequenceEqual(a, a, c); }", DisplayName = "arrays of arrays")]
    [DataRow("M(List<Row[]> a, int[,] b, IEqualityComparer<int[,]> c, IEnumerable<int[,]> d) => Enumerable.SequenceEqual(a, a, null) && Enumerable.SequenceEqual(d, d, c);", DisplayName = "lists of arrays and arrays with two dimensions")]
    [DataRow("M(Row[] a) => Enumerable.SequenceEqual(a, Array.Empty<Row>(), null) && Enumerable.SequenceEqual(new long[2], Shared.L, null);", DisplayName = "new arrays, and a list in a static field")]
    [DataRow("M(uint[] a, long[] b, Tone[] c) => Enumerable.SequenceEqual(a, new uint[1], null) && Enumerable.SequenceEqual(b, b, null) && Enumerable.SequenceEqual(c, c, EqualityComparer<Tone>.Create(SameTone));", DisplayName = "numbers and enums")]
    [DataRow("M(string[] a, object[] b, int n) => Enumerable.SequenceEqual(a, n > 0 ? new[] { \"x\" } : null, EqualityComparer<object>.Create(SameObject)) && Enumerable.SequenceEqual(a, b, EqualityComparer<object>.Create(SameObject));", DisplayName = "strings")]
    [DataRow("M(Row[] a) { Func<Row[], bool> f = TakesRows; OnRows g = TakesRows; Func<Row[], IEnumerable<Row>> h = x => x; return f(a) && RunRows(g, a) && h(a).SequenceEqual(a, null); }", DisplayName = "delegates that hand arrays on")]
    [DataRow("M(Circle[] a, Circle c) => Enumerable.SequenceEqual(a, a, null) && c == null;", DisplayName = "a comparer of comparers of itself")]
    [DataRow("M(Row[] a, List<Exception> e) { if (a == null) throw new AggregateException(e); return Enumerable.SequenceEqual(a, a, null); }", DisplayName = "a list given to an exception")]
    [DataRow("M(Row[] a, Pair<Row> p, int n) { object o = n > 0 ? a : p; return Enumerable.SequenceEqual(a, a, null) && o == null; }", DisplayName = "a generic type of the assembly as an object")]
    [DataRow("M(HashSet<Row> a) => Enumerable.SequenceEqual(a, a, null);", DisplayName = "a collection of the core library that is not described")]
    [DataRow("M(HashSet<Row>[] a, Row[] b) { IEnumerable<ISet<Row>> x = a; return x.SequenceEqual(null, null) && Enumerable.SequenceEqual(b, b, null); }", DisplayName = "an array of collections of the core library")]
    [DataRow("M(string a, string b) => Enumerable.SequenceEqual(a, b, null);", DisplayName = "the characters of a string")]
    [DataRow("M(Pair<Row> a, Row[] b, int n) => Enumerable.SequenceEqual(n > 0 ? a : b, a, null);", DisplayName = "a generic class of the assembly")]
    [DataRow("M(ArgumentException[] a, Exception[] b) => Enumerable.SequenceEqual(a, b, null);", DisplayName = "classes of the core library")]
    public void SequenceEqualOnWhatCSharpConvertsIsAccepted(string method)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile($"{EntryMembers} public static bool {method}", Entries, optimization);
            Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: IrText.Number).Unsupported, optimization.ToString());
        }
    }

    /// <summary>What a class of another assembly derives from is not in the DLL. The model could not run these calls either.</summary>
    [TestMethod]
    [DataRow("M(SortedSet<Row> a) => Enumerable.SequenceEqual(a, a, null);", 3, DisplayName = "a collection that is not in the core library")]
    [DataRow("M(LinkedList<Row> a, Pair<Row> b) => Enumerable.SequenceEqual(b, a, null);", 3, DisplayName = "one of the two")]
    [DataRow("M(LibraryFault[] a, Exception[] b) => Enumerable.SequenceEqual(a, b, null);", 3, DisplayName = "classes of another assembly")]
    public void SequenceEqualOnATypeThatIsNotKnownIsRefused(string method, int offset)
        => Assert.AreEqual($"The method T::M {OtherType(offset)}", TestAssemblies.Refusal(Compile($"public static bool {method}", Entries, references: Library), [Library]));

    /* The class of an object (issue 280) */

    private const string Shapes = """
        using System; using System.Collections.Generic; using System.Linq;
        public interface IKey { } public interface IOther { }
        public abstract class Shape { public int Id; public abstract int Get(); }
        public sealed class One : Shape, IKey { public int A; public override int Get() => 1; public int First() => 1; public static int Of(int x) => x; }
        public sealed class Two : Shape, IOther { public int B; public override int Get() => 2; public int Second() => 2; public One Next; }
        public class Wide<T> : Shape, IKey { public T V; public override int Get() => 3; }
        public sealed class Box { public One O; public Two T; public Shape S; public IKey K; public IOther I; public object Any; public One[] Ones; public Two[] Twos; public Box() { } public Box(One o) { O = o; } public Box(Two t) { T = t; } }
        public readonly struct Small { public readonly One O; public readonly Two T; public Small(One o, Two t) { O = o; T = t; } }
        public sealed class Fault : Exception { public int Code; public Fault(int n) { throw null; } } public sealed class Late : Exception { public int Code; public Late(int n) { throw null; } }
        public sealed class Pen : IDisposable { public int Ink; public void Dispose() { Ink = 0; } }
        public delegate int OnOne(One o); public delegate int OnTwo(Two t);
        public sealed class Dot { public int N; }
        public interface IGive<out T> { } public interface ITake<in T> { } public sealed class Swap : IGive<One>, ITake<Shape> { }
        public static class Kept { public static readonly IEnumerable<int> Many = new List<int>(); public static readonly object Any = new Dot(); }
        """;

    private const string ShapeMembers = """
        static int OfOne(One o) => o.Get(); static int OfTwo(Two t) => t.Get(); static int OfShape(Shape s) => s is One o ? o.A : s.Id; static int OfKey(IKey k) => k == null ? 0 : 1; static int OfOther(IOther k) => k == null ? 0 : 1;
        static int OfAny(object o) => o is One a ? a.A : 0; static int OfText(string s) => s == null ? 0 : 1; static int OfDisposable(IDisposable d) { using (d) { return 1; } } static int OfError(Exception e) => e is Fault f ? f.Code : 0;
        static One MakeOne() => new One(); static Two MakeTwo() => new Two(); static int OnEach(Func<Two, int> f, Two t) => f(t); static int OfFault(Fault f) => f == null ? 0 : 1; static int OfLate(Late f) => f == null ? 0 : 1; static string Name() => null;
        static int OfOnes(One[] o) => o[0].A; static int OfTwos(Two[] t) => t[0].B; static int OfList(List<One> o) => o.Count; static int OfListTwo(List<Two> o) => o.Count;

        """;

    /// <summary>
    /// Nothing at runtime compares the class of an object with the one the DLL says where it goes, and the model knows only a reference there. The compiler of the runtime believes the DLL: for a sealed class it calls
    /// the method of that class, whatever object comes, and answers <c>is</c> without a look at the object. So a false rule was proven. One token makes each of these programs from one that C# writes.
    /// </summary>
    [TestMethod]
    [DataRow(ProgramOp.Call, "M", 1, "M(Two t) => OfTwo(t);", "D(One o) => OfOne(o);", DisplayName = "an argument")]
    [DataRow(ProgramOp.Call, "M", 1, "M(Two t) => OfShape(t);", "D(One o) => OfOne(o);", DisplayName = "an argument, where the class of the object is a base class")]
    [DataRow(ProgramOp.Call, "M", 1, "M(Shape t) => OfShape(t);", "D(One o) => OfOne(o);", DisplayName = "an object of the base class")]
    [DataRow(ProgramOp.Call, "M", 1, "M(object t) => OfAny(t);", "D(One o) => OfOne(o);", DisplayName = "an object nothing is known about")]
    [DataRow(ProgramOp.Call, "M", 1, "M(Two t) => OfOther(t);", "D(One o) => OfKey(o);", DisplayName = "an interface the class does not have")]
    [DataRow(ProgramOp.Call, "M", 1, "M(IOther t) => OfOther(t);", "D(IKey o) => OfKey(o);", DisplayName = "another interface")]
    [DataRow(ProgramOp.Call, "M", 1, "M(Two t) => OfAny(t);", "D(string o) => OfText(o);", DisplayName = "a class of .NET")]
    [DataRow(ProgramOp.Call, "M", 1, "M(string t) => OfText(t);", "D(One o) => OfOne(o);", DisplayName = "a string")]
    [DataRow(ProgramOp.Call, "M", 1, "M(Two[] t) => OfTwos(t);", "D(One[] o) => OfOnes(o);", DisplayName = "an array")]
    [DataRow(ProgramOp.Call, "M", 1, "M(List<Two> t) => OfListTwo(t);", "D(List<One> o) => OfList(o);", DisplayName = "a list")]
    [DataRow(ProgramOp.Callvirt, "M", 1, "M(Two t) => t.Second();", "D(One o) => o.First();", DisplayName = "the object a method is called on")]
    [DataRow(ProgramOp.Newobj, "MakeTwo", 5, "M() => MakeTwo().Get();", "D() => new One().A;", DisplayName = "a result")]
    [DataRow(ProgramOp.Newobj, "M", 1, "M(Two t) => new Box(t).T.B;", "D(One o) => new Box(o).O.A;", DisplayName = "an argument of a constructor")]
    [DataRow(ProgramOp.Newobj, "M", 6, "M(Box b) { b.T = new Two(); return 0; }", "D() => new One().A;", DisplayName = "a new object in a field")]
    [DataRow(ProgramOp.Stfld, "M", 2, "M(Box b, Two t) { b.T = t; return b.T.B; }", "D(Box b, One o) { b.O = o; return 0; }", DisplayName = "a field")]
    [DataRow(ProgramOp.Stfld, "M", 2, "M(Box b, Two t) { b.I = t; return 0; }", "D(Box b, One o) { b.K = o; return 0; }", DisplayName = "a field with an interface")]
    [DataRow(ProgramOp.Ldfld, "M", 1, "M(Two t) => t.B;", "D(One o) => o.A;", DisplayName = "the object a field is read of")]
    [DataRow(ProgramOp.Stfld, "M", 2, "M(Two t) { t.B = 1; return 0; }", "D(One o) { o.A = 1; return 0; }", DisplayName = "the object a field is stored to")]
    [DataRow(ProgramOp.Ldfld, "M", 6, "M(Box b) => OfTwo(b.T);", "D(Box b) => b.O.A;", DisplayName = "what a field gives")]
    [DataRow(ProgramOp.Call, "M", 5, "M() { var t = MakeTwo(); return t.B + t.B; }", "D() => MakeOne().A;", DisplayName = "a local variable")]
    [DataRow(ProgramOp.Call, "M", 9, "M(Two t, int n) { if (n > 0) t = MakeTwo(); return t.B; }", "D() => MakeOne().A;", DisplayName = "a parameter that is set")]
    [DataRow(ProgramOp.Newarr, "M", 12, "M(Two t) { var a = new Two[2]; a[0] = t; return OfTwo(a[1]); }", "D() => new One[2].Length;", DisplayName = "the entries of a new array")]
    [DataRow(ProgramOp.Call, "M", 12, "M(Two t, int n) => OfTwo(n > 0 ? MakeTwo() : t);", "D() => MakeOne().A;", DisplayName = "one of two paths")]
    [DataRow(ProgramOp.Callvirt, "M", 2, "M(List<Two> t) => OfTwo(t[0]);", "D(List<One> o) => o[0].A;", DisplayName = "the list an entry is read of")]
    [DataRow(ProgramOp.Ldftn, "M", 7, "M(Two t) { Func<Two, int> f = new Func<Two, int>(OfTwo); return f(t); }", "D(One t) { Func<One, int> f = new Func<One, int>(OfOne); return f(t); }", DisplayName = "what a delegate gives")]
    [DataRow(ProgramOp.Ldftn, "M", 7, "M(Two t) { OnTwo f = new OnTwo(OfTwo); return f(t); }", "D(One t) { OnOne f = new OnOne(OfOne); return f(t); }", DisplayName = "what a delegate of the assembly gives")]
    [DataRow(ProgramOp.Ldftn, "M", 7, "M() { Func<Two> f = new Func<Two>(MakeTwo); return f().B; }", "D() { Func<One> f = new Func<One>(MakeOne); return f().A; }", DisplayName = "what a delegate gets back")]
    [DataRow(ProgramOp.Newobj, "M", 7, "M(Two t) { Func<Two, int> f = new Func<Two, int>(OfTwo); return f(t); }", "D(One t) { Func<One, int> f = new Func<One, int>(OfOne); return f(t); }", DisplayName = "the type of a delegate")]
    [DataRow(ProgramOp.Callvirt, "M", 13, "M(Two t) { Func<Two, int> f = new Func<Two, int>(OfTwo); return f(t); }", "D(One t) { Func<One, int> f = new Func<One, int>(OfOne); return f(t); }", DisplayName = "the type a delegate is called as")]
    [DataRow(ProgramOp.Ldftn, "M", 7, "M(Two t) { Func<int> f = new Func<int>(t.Second); return f(); }", "D(One t) { Func<int> f = new Func<int>(t.First); return f(); }", DisplayName = "the object of a delegate")]
    [DataRow(ProgramOp.Isinst, "M", 6, "M(Shape s) => s is Two t ? OfTwo(t) : 0;", "D(Shape s) => s is One o ? o.A : 0;", DisplayName = "an object that was asked for another class")]
    [DataRow(ProgramOp.Castclass, "M", 6, "M(Shape s) => OfTwo((Two)s);", "D(Shape s) => ((One)s).A;", DisplayName = "an object cast to another class")]
    [DataRow(ProgramOp.Call, "M", 6, "M(int a) { try { return checked(a + 1); } catch (Fault e) { return OfFault(e); } }", "D(Late e) => OfLate(e);", DisplayName = "a caught exception")]
    public void AnObjectOfAnotherClassIsRefused(ProgramOp op, string changed, int offset, string method, string other)
    {
        var image = Compile($"{ShapeMembers} public static int {method} public static int {other}", Shapes);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var operand = 0;
        TestAssemblies.WithToken(image, TestImage.Method(image, "D"), op, token => operand = token);
        Assert.AreEqual($"The method T::{changed} {OtherType(offset)}", TestAssemblies.Refusal(TestAssemblies.WithToken(image, TestImage.Method(image, changed), op, _ => operand), []));
    }

    /// <summary>What C# writes for objects of several classes. The neighbours of the refused ones are among them.</summary>
    [TestMethod]
    [DataRow("M(One o, Two t, int n) => OfShape(n > 0 ? o : t) + OfShape(n > 1 ? o : null) + ((Shape)o ?? t).Id;", DisplayName = "one of two classes")]
    [DataRow("M(One o, Two t, int n) { Shape s = n switch { 0 => o, 1 => t, 2 => new One(), _ => null }; return s is null ? 0 : s.Id; }", DisplayName = "a switch")]
    [DataRow("M(One o, Two t, int n) { Shape s = o; if (n > 0) s = t; o = null; return OfShape(s) + OfAny(o) + (o == null ? 1 : 0); }", DisplayName = "variables")]
    [DataRow("M(Shape s) => s switch { One { A: > 3 } o => OfOne(o), Two t => t.B, _ => 0 };", DisplayName = "patterns")]
    [DataRow("M(object s) => OfOne(s as One) + OfTwo((Two)s);", DisplayName = "as and a cast")]
    [DataRow("M(IKey s) => s is One o ? OfOne(o) : OfAny(s);", DisplayName = "an interface asked for a class")]
    [DataRow("M(One o) => OfKey(o) + OfAny(o) + OfKey(null) + OfText(null);", DisplayName = "an interface, an object and null")]
    [DataRow("M(Wide<int> o) => OfShape(o) + OfKey(o) + OfAny(o);", DisplayName = "a generic class of the assembly")]
    [DataRow("M(Box b, One o, Two t) { b.S = o; b.S = t; b.K = o; b.Any = t; b.O = null; b.Ones = new One[1]; b.Any = b.Ones; return OfShape(b.S) + OfKey(b.K) + OfAny(b.Any) + OfOnes(b.Ones); }", DisplayName = "fields")]
    [DataRow("M(One o, Two t) => new Small(o, t).T.B + OfOne(new Small(o, null).O);", DisplayName = "a struct")]
    [DataRow("M(One[] a, Two[] b, int n) { Shape[] s = a; IReadOnlyList<Shape> r = b; return s[0].Id + OfShape((n > 0 ? s : b)[0]) + (r == null ? 1 : 0) + a[0].A; }", DisplayName = "arrays of derived classes")]
    [DataRow("M(One o) { var a = new Shape[2]; a[0] = o; a[1] = null; return OfShape(a[0]); }", DisplayName = "a new array of the base class")]
    [DataRow("M(List<Two> t) => OfTwo(t[0]) + OfShape(t[1]) + t.Count;", DisplayName = "a list")]
    [DataRow("M(One o) { Func<Shape, int> f = OfShape; Func<One, int> g = f; Func<One, Shape> h = x => x; Func<int> k = o.First; return g(o) + h(o).Id + k(); }", DisplayName = "delegates of other classes")]
    [DataRow("M(One o, int n) { Func<Two, int> f = x => x.B + o.A + n; return f(new Two()); }", DisplayName = "a lambda with captured variables")]
    [DataRow("M(ArgumentException a) { Func<Exception, int> f = OfError; Func<ArgumentException, int> g = f; return g(a) + OfError(a); }", DisplayName = "exceptions of the core library")]
    [DataRow("M(int a) { try { return checked(a + 1); } catch (Fault e) { return e.Code + OfFault(e) + OfError(e); } catch (OverflowException e) { return OfError(e); } catch (Exception e) { return OfError(e) + OfAny(e); } }", DisplayName = "caught exceptions")]
    [DataRow("M(int a) { try { return checked(a + 1); } catch (Fault) when (a > 1) { return 1; } catch (Exception e) when (e is Late or Fault) { return 2; } catch when (a > 0) { return 3; } catch { return 4; } }", DisplayName = "filters")]
    [DataRow("M(HashSet<One> a, SortedSet<One> b) { IEnumerable<One> x = a, y = b; return x == y ? 1 : ((object)x) is One o ? o.A : 0; }", DisplayName = "collections of .NET")]
    [DataRow("M(Swap s) { IGive<One> a = s; IGive<Shape> b = a; ITake<Shape> c = s; ITake<One> d = c; return ((object)b) is One || ((object)d) is Two ? 1 : 0; }", DisplayName = "generic interfaces of the assembly")]
    [DataRow("M(Pen p) { using (p) { return p.Ink + OfDisposable(p); } }", DisplayName = "using")]
    [DataRow("M() => (((object)Kept.Many) is Dot d ? d.N : 0) + (Kept.Any is Dot e ? e.N : 1);", DisplayName = "objects of static fields")]
    public void ObjectsWhereCSharpPutsThemAreAccepted(string method)
    {
        foreach (var optimization in new[] { OptimizationLevel.Release, OptimizationLevel.Debug })
        {
            var image = Compile($"{ShapeMembers} public static int {method}", Shapes, optimization);
            foreach (var texts in new Func<string, BigInteger>?[] { null, IrText.Number })
            {
                Expect.Accepted(ProgramExtractor.Extract(image, TestImage.Method(image), [], texts: texts).Unsupported, optimization.ToString());
            }
        }
    }

    /// <summary>
    /// What a class of another assembly derives from is not in the DLL. C# puts its objects into places of other types, and then nothing is known of what is read there: asked for a class, or disposed of, the runtime
    /// could answer for the type of the place.
    /// </summary>
    [TestMethod]
    [DataRow("M(LibraryFault e, Fault f) => OfError(e) + OfError(f);", "OfError", 1, DisplayName = "asked for a class")]
    [DataRow("M(LibraryFault e) => Cast(e); static int Cast(Exception e) => (Fault)e == null ? 0 : 1;", "Cast", 1, DisplayName = "a cast")]
    [DataRow("M(LibraryHandle s, Pen p) => OfDisposable(p) + OfDisposable(s);", "OfDisposable", 10, DisplayName = "using")]
    public void AnObjectOfAnUnknownTypeIsNotAskedForItsClass(string method, string asks, int offset)
    {
        var image = Compile($"{ShapeMembers} public static int {method}", Shapes, references: Library);
        Assert.AreEqual($"The method T::{asks} {OtherType(offset)}", TestAssemblies.Refusal(image, [Library]));
        Expect.Accepted(TestAssemblies.Refusal(Compile($"{ShapeMembers} public static int {method.Replace("LibraryFault", "TimeoutException", StringComparison.Ordinal).Replace("LibraryHandle s", "Pen s", StringComparison.Ordinal)}", Shapes), []));
    }

    /// <summary>The initializer stores an object of a class that has not the interface of the field. .NET answers <c>is</c> by the type of the field, or by the object, once it has compiled the method again.</summary>
    [TestMethod]
    public void AnObjectOfAnotherClassInAStaticFieldIsNotAskedForItsClass()
    {
        var image = Compile("public static int M() => ((object)Kept.Many) is Dot d ? d.N : 0; public static int D() => new Dot().N;", Shapes);
        Expect.Accepted(TestAssemblies.Refusal(image, []));
        var operand = 0;
        TestAssemblies.WithToken(image, TestImage.Method(image, "D"), ProgramOp.Newobj, token => operand = token);
        Assert.AreEqual($"The method T::M {OtherType(5)}", TestAssemblies.Refusal(TestAssemblies.WithToken(image, TestImage.Method(image, ".cctor", "Kept"), ProgramOp.Newobj, _ => operand), []));
    }

    /// <summary>A path that brings an object meets one that brings a string. Where strings are described, only null may do that.</summary>
    [TestMethod]
    public void AnObjectWhereThePathsBringAStringIsRefused()
    {
        var image = Compile($"{ShapeMembers} public static bool M(string s, int n) => (n > 0 ? Name() : s) == s; public static int D() => MakeOne().A;", Shapes);
        string? Texts(byte[] of) => ProgramExtractor.Extract(of, TestImage.Method(of), [], texts: IrText.Number).Unsupported;
        Expect.Accepted(Texts(image));
        Assert.AreEqual($"The method T::M {OtherType(13)}", Texts(AsIn(image, ProgramOp.Call)));
    }

    /// <summary>A delegate type with an argument that has no number: nothing says whether the delegate is one of it.</summary>
    [TestMethod]
    public void ADelegateOfATypeWithoutANumberIsNotCalled()
    {
        const string types = "using System; public sealed class One { public int A; }";
        Assert.AreEqual($"The method T::M {OtherType(3)}", TestAssemblies.Refusal(TestAssemblies.Compile("Extract", types + " public static unsafe class T { public static int M(Func<int*[], One, int> f, One o) => f(null, o); }"), []));
    }

    /* Types of .NET (A13) */

    private const string Core = "System.Private.CoreLib";
    private const string CatchesOverflow = "public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { return 1; } }";

    /// <summary>The same code with a reference to another assembly of the same name: with another version or key it need not be the one of .NET.</summary>
    [TestMethod]
    [DataRow(CatchesOverflow, "T::M has a catch for System.OverflowException, which is not that of the core library", DisplayName = "catch")]
    [DataRow("public static int M(int a) { try { return checked(a + 1); } catch (Exception) { return 1; } }", "T::M has a catch for System.Exception, which is not that of the core library", DisplayName = "catch of every exception")]
    [DataRow("public static int M(int a) => unchecked(new Loner().V + a);", "uses System.Object::.ctor, which is not part of the assembly", DisplayName = "new")]
    [DataRow("public static int M(int a) { Func<int, int> f = x => x; return f(a); }", "uses the static field T/<>c::<>9__0_0", DisplayName = "lambda")]
    [DataRow("static int Same(int a) => a; public static int M(int a) { Func<int, int> f = new Func<int, int>(Same); return f(a); }", "The method T::M has an invalid path", DisplayName = "delegate of a method")]
    [DataRow("public static int M(int a, Func<int, int> f) => f(a);", "uses System.Func`2::Invoke, which is not part of the assembly", DisplayName = "call of a delegate")]
    [DataRow("public static int M(Single p) { using (p) { return p.N; } }", "uses System.IDisposable::Dispose, which is not part of the assembly", DisplayName = "using")]
    [DataRow("public static int M(Point p) => p.X;", "Point derives from System.ValueType, which is not that of the core library; that is outside the profile.", DisplayName = "struct")]
    [DataRow("public static bool M(Tone t) => t == Tone.High;", "Tone derives from System.Enum, which is not that of the core library; that is outside the profile.", DisplayName = "enum")]
    [DataRow("static int Same(int a) => a; public static int M(int a) { Own f = new Own(Same); return f(a); }", "Own derives from System.MulticastDelegate, which is not that of the core library; that is outside the profile.", DisplayName = "delegate of the assembly")]
    public void TypeOfDotNetIsRecognisedByNameVersionAndKeyOfItsAssembly(string members, string reason)
    {
        var image = Compile(members, Resources);
        var token = TestImage.Method(image);
        var compiled = ProgramExtractor.Extract(image, token, []);
        Expect.Accepted(compiled.Unsupported);
        Assert.IsNotNull(compiled.Image);
        foreach (var changed in new[] { TestAssemblies.WithReference(image, Core, version: "9.0.0.0"), TestAssemblies.WithReference(image, Core, key: "7CEC85D7BEA7798F") })
        {
            var extraction = ProgramExtractor.Extract(changed, token, []);
            Assert.IsNull(extraction.Image);
            Expect.Refused(reason, extraction.Unsupported);
        }

        // There is no such version, so the runtime finds neither the type nor its member.
        var later = ProgramExtractor.Extract(TestAssemblies.WithReference(image, Core, version: "99.0.0.0"), token, []);
        Assert.IsNull(later.Image);
        Assert.IsTrue(later.Unsupported!.Contains(reason, StringComparison.Ordinal) || later.Unsupported.Contains(", but System.Private.CoreLib has the version 11.0.0.0 in .NET and not 99.0.0.0", StringComparison.Ordinal), later.Unsupported);
    }

    /// <summary>Such an exception may be thrown, but it is none a rule can name: the model follows it as <c>other</c>.</summary>
    [TestMethod]
    public void ExceptionOfAnotherAssemblyIsNotTheOneOfDotNet()
    {
        var image = Compile("public static int M(int a) => a > 0 ? a : throw new OverflowException();");
        var token = TestImage.Method(image);
        ProgramExternal Thrown(byte[] dll) => ProgramExtractor.Extract(dll, token, []).Image!.Externals.Single();

        Assert.AreEqual((ExternalKind.Exception, "overflow"), (Thrown(image).Kind, Thrown(image).Exception));
        foreach (var changed in new[] { TestAssemblies.WithReference(image, Core, version: "9.0.0.0"), TestAssemblies.WithReference(image, Core, key: "7CEC85D7BEA7798F") })
        {
            Assert.AreEqual((ExternalKind.Opaque, null), (Thrown(changed).Kind, Thrown(changed).Exception));
        }
    }

    /// <summary>An assembly for .NET 10 or 11 refers to System.Runtime. The other names are refused even with a version and a key of .NET.</summary>
    [TestMethod]
    [DataRow("System.Runtime", true)]
    [DataRow("mscorlib", false)]
    [DataRow("netstandard", false)]
    public void CoreLibraryHasTwoNames(string name, bool accepted)
    {
        var image = Compile(CatchesOverflow, Types + $"public class {name.Replace('.', '_')} {{ }}");
        var token = TestImage.Method(image);
        if (accepted)
        {
            image.AsSpan()[image.AsSpan().IndexOf("System_Runtime"u8)..][6] = (byte)'.';
        }

        var extraction = ProgramExtractor.Extract(TestAssemblies.WithReference(image, Core, key: "B03F5F7F11D50A3A", renamed: name), token, []);
        Assert.AreEqual(accepted, extraction.Image is not null, extraction.Unsupported);
        if (!accepted)
        {
            Expect.Refused("T::M has a catch for System.OverflowException, which is not that of the core library", extraction.Unsupported);
        }
    }

    [TestMethod]
    [DataRow(new byte[] { 0xDE, 0x02, 0x1F, 0x00, 0x2A }, 0, 2, 1, DisplayName = "the end of the finally is not the end of its last instruction")]
    [DataRow(new byte[] { 0x2B, 0x01, 0x00, 0x00, 0xDE, 0x01, 0xDC, 0x2A }, 2, 4, 1, DisplayName = "a jump into the try")]
    [DataRow(new byte[] { 0x2A, 0xDE, 0x01, 0xDC, 0x2A }, 0, 3, 1, DisplayName = "a ret in the try")]
    [DataRow(new byte[] { 0xDE, 0x02, 0x00, 0xDC, 0x2A }, 0, 3, 1, DisplayName = "a try that runs into its finally")]
    [DataRow(new byte[] { 0xDE, 0x02, 0x00, 0x00, 0x2A }, 0, 2, 2, DisplayName = "a finally without its end")]
    [DataRow(new byte[] { 0xDE, 0x01, 0xDC, 0x2A }, 0, 0, 3, DisplayName = "an empty try")]
    [DataRow(new byte[] { 0xDE, 0x02, 0xDE, 0x00, 0x2A }, 0, 2, 2, DisplayName = "leave in a finally")]
    [DataRow(new byte[] { 0xDE, 0x03, 0x00, 0x2B, 0xFD, 0x2A }, 0, 2, 3, DisplayName = "a finally that never ends")]
    public void RegionThatNoCompilerWritesIsNotTidy(byte[] il, int start, int size, int length)
    {
        var code = ProgramDecoder.Decode(Tiny(il), false).Code! with { Regions = [new ProgramRegion(start, start + size, start + size, start + size + length)] };
        Assert.AreEqual(il is [0xDE, 0x03, ..], ProgramRegions.IsTidy(code));
    }

    [TestMethod]
    public void RegionsThatCrossOrStandInTheWrongOrderAreNotTidy()
    {
        // try { try { leave } finally { endfinally } leave } finally { endfinally } ret
        var code = ProgramDecoder.Decode(Tiny(0xDE, 0x01, 0xDC, 0xDE, 0x01, 0xDC, 0x2A), false).Code!;
        ProgramRegion inner = new(0, 2, 2, 3), outer = new(0, 5, 5, 6);
        Assert.IsTrue(ProgramRegions.IsTidy(code with { Regions = [inner, outer] }));
        Assert.IsFalse(ProgramRegions.IsTidy(code with { Regions = [outer, inner] }));
        Assert.IsFalse(ProgramRegions.IsTidy(code with { Regions = [new(0, 2, 2, 3), new(2, 5, 5, 6)] }));
    }

    [TestMethod]
    public void TryThatStartsWithAValueOnTheStackIsRefused()
    {
        var body = Tiny(0x02, 0xDE, 0x01, 0xDC, 0x2A);
        var code = ProgramDecoder.Decode(body, false).Code! with { Regions = [new ProgramRegion(1, 3, 3, 4)] };
        var method = new ProgramMethod(0x06000001, 0x02000002, true, false, [ProgramKind.Int32], ProgramKind.Int32, 0, [], body, code, "T::M");
        Expect.Refused("starts with values on the stack", ProgramPaths.Analyze(new ProgramImage(method.Token, [method], [], [], [], [], [])).Invalid);
    }

    /* lock (ADR-27) */

    [TestMethod]
    [DataRow("public static int M(Cell c) { lock (c) { return c.A; } }")]
    [DataRow("public static int M(Cell c, Cell d) { lock (c) { lock (d) { c.A = checked(d.A + 1); } } return c.A; }", DisplayName = "one in another")]
    [DataRow("public static int M(Cell c) { int x = 0; lock (c) { x = 1; } lock (c) { x++; } return x; }", DisplayName = "two after each other")]
    public void LockIsDescribed(string members)
    {
        var extraction = Extract(members);
        Expect.Accepted(extraction.Unsupported);
        Assert.Contains(e => e.Kind == ExternalKind.MonitorEnter, extraction.Image!.Externals);
        Assert.Contains(e => e.Kind == ExternalKind.MonitorExit, extraction.Image.Externals);
    }

    [TestMethod]
    [DataRow("public static int M(Cell c) { bool t = false; System.Threading.Monitor.Enter(c, ref t); return c.A; }", DisplayName = "without an end")]
    [DataRow("public static int M(Cell c) { System.Threading.Monitor.Exit(c); return c.A; }", DisplayName = "only the end")]
    [DataRow("public static int M(Cell c, Cell d) { bool t = false; try { System.Threading.Monitor.Enter(c, ref t); c.A = 1; } finally { if (t) System.Threading.Monitor.Exit(d); } return c.A; }", DisplayName = "the end of another one")]
    [DataRow("public static int M(Cell c) { bool t = true; try { System.Threading.Monitor.Enter(c, ref t); c.A = 1; } finally { if (t) System.Threading.Monitor.Exit(c); } return c.A; }", DisplayName = "the flag is set before")]
    public void MonitorOtherwiseThanLockIsRefused(string members) => Expect.Refused("otherwise than lock does", Extract(members).Unsupported);

    // issue 353
    [TestMethod]
    public void RuntimeCallsRequireTheCoreLibraryAndExactSignatures()
    {
        var image = Extract("public static int M(int a) => Math.Clamp(Math.Max(a, 0), 0, Math.Min(a, 10));");
        Assert.IsNotNull(image.Image, image.Unsupported);
        var guard = Texts("public static int M(Cell a) { ArgumentNullException.ThrowIfNull(a); return 1; }");
        Assert.IsNotNull(guard.Image, guard.Unsupported);
        var library = TestAssemblies.Compile("Foreign", "public static class Other { public static int Max(int a, int b) => 0; }");
        var other = Compile("public static int M(int a) => Other.Max(a, 1);", references: library);
        Assert.Contains("Other::Max", ProgramExtractor.Extract(other, TestImage.Method(other), []).Unsupported!);
        Assert.Contains("System.Math::Abs", Extract("public static int M(int a) => Math.Abs(a);").Unsupported!);
        Assert.Contains("ThrowIfNullOrEmpty", Texts("public static int M(string a) { ArgumentException.ThrowIfNullOrEmpty(a); return 1; }").Unsupported!);
    }

    // issue 182
    [TestMethod]
    public void BaseLibraryIsHashedOnceForAllProofFiles()
    {
        System.Reflection.Assembly[] libraries = [typeof(List<>).Assembly, typeof(Enumerable).Assembly];
        var expected = string.Concat(libraries.Select(l => $"-- {l.FullName} SHA-256 {Hashing.Sha256File(l.Location)}\n"));
        foreach (var members in new[] { "public static int M(System.Collections.Generic.List<int> a) => a.Count;", "public static int M(System.Collections.Generic.List<int> a) => a[0];" })
        {
            StringAssert.Contains(ProgramText.Section(Extract(members), "M"), "\n" + expected);
        }

        foreach (var library in libraries)
        {
            Assert.AreSame(ProgramText.BaseLibrary(library), ProgramText.BaseLibrary(library), "The line is made once.");
        }

        Assert.DoesNotContain("SHA-256", ProgramText.Section(Extract("public static int M(int a) => a;"), "M"));
    }
}
