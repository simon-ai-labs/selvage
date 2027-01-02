namespace Selvage.Frontend.Tests;

/// <summary><c>Spec.Always</c>: what is said once at a class and holds for every object of it (ADR-66).</summary>
[TestClass]
public class ClassRuleTests // issue 354
{
    private const string Holds = "private void Holds() { Spec.Always(_a >= 0); }";

    private static string Class(string members, string head = "public sealed class T") => "using System;\nusing System.Collections.Generic;\nusing Selvage;\n" + head + "\n{\n    private int _a;\n    " + members + "\n}\n";

    private static BindingResult Bind(string source, bool valid = true)
    {
        var compilation = TestSources.Compile(source, valid: valid);
        var result = ContractBinder.Bind(compilation);
        TestSources.AssertEditorAgrees(compilation, result); // issue 471
        return result;
    }

    private static BindingResult Accepted(string members)
    {
        var result = Bind(Class(members));
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result;
    }

    private static IrRule Of(BindingResult result, string method) => result.Rules.Single(r => r.TargetSymbol.Name == method && !r.TargetSymbol.IsStatic).Rule;

    /// <summary>The rule about an object whose field <c>_a</c> has these values before and after the call.</summary>
    private static (bool Requires, bool Ensures) At(IrRule rule, int before, int after)
    {
        IrObject With(int value) => new(0, "T") { Fields = { [new IrField("T", "_a")] = IrValue.Of(IrType.Int32, value) } };
        var values = IrCall.Returned([With(before)], [With(after)], null).Read(rule);
        return (rule.Requires is null || IrEvaluator.Evaluate(rule.Requires, values, null).IsTrue, IrEvaluator.Evaluate(rule.Ensures, values, null).IsTrue);
    }

    [TestMethod]
    public void EveryWriterAndEveryConstructorKeepsItAlsoWithoutVerify()
    {
        var result = Accepted(Holds + " public void Set() => _a = 1; public int B { get => _a; init => _a = 2; } public int C { get => _a++; } public void Read(int x) { _ = _a + x; }");
        CollectionAssert.AreEquivalent(new[] { ".ctor", "Set", "set_B", "get_C" }, result.Rules.Select(r => r.TargetSymbol.Name).ToArray());
        CollectionAssert.AreEquivalent(result.Rules.Select(r => r.Rule.Id).ToArray(), result.Declared.Select(d => d.Id).ToArray());
        Assert.IsTrue(result.Declared.All(d => d.Class is { Fields: [{ Name: "_a" }], Keepers.Count: 4 }));
        foreach (var name in new[] { "Set", "set_B", "get_C" })
        {
            Assert.AreEqual((true, true), At(Of(result, name), 0, 0), name);
            Assert.AreEqual((false, false), At(Of(result, name), -1, -1), name);
        }

        // A constructor starts from an object as new makes it.
        Assert.AreEqual((true, true), At(Of(result, ".ctor"), 0, 7));
        Assert.AreEqual((false, false), At(Of(result, ".ctor"), 7, -7));
    }

    [TestMethod]
    public void TheClauseIsTheViolatedOneAndTheWriterStandsAtItsName()
    {
        var result = Accepted(Holds + " public void Set() => _a = 1;");
        var set = result.Rules.Single(r => r.TargetSymbol.Name == "Set");
        TestSources.AssertAt(set.Location, "Set");
        TestSources.AssertAt(set.Postconditions.Single().Location, "_a >= 0");
        TestSources.AssertAt(result.Rules.Single(r => r.TargetSymbol.Name == ".ctor").Location, "T", 0);
    }

    [TestMethod]
    public void OthersRelyOnItUnlessTheyArePrivateOrStatic()
    {
        const string Rule = "(int x) { Spec.Ensures((int r) => r == x); return x; }";
        var result = Accepted(Holds + " [Verify] public int Open" + Rule + " [Verify] internal int Inner" + Rule + " [Verify] private int Hidden" + Rule + " [Verify] public static int Plain" + Rule);
        Assert.IsNotNull(Of(result, "Open").Requires);
        Assert.IsNotNull(Of(result, "Inner").Requires);
        Assert.IsNull(Of(result, "Hidden").Requires);
        Assert.IsNull(result.Rules.Single(r => r.TargetSymbol.Name == "Plain").Rule.Requires);
        foreach (var declared in result.Declared)
        {
            Assert.AreEqual(declared.Method.Name is "Open" or "Inner" or ".ctor", declared.Class is not null, declared.Method.Name);
        }

        // What the method says about its result does not repeat the rule of the class.
        Assert.HasCount(1, result.Rules.Single(r => r.TargetSymbol.Name == "Open").Postconditions);
    }

    [TestMethod]
    [DataRow("private readonly string _s = \"\"; private int[] _n = []; private int? _o; private double _d; private void Holds() { Spec.Always(_s != null && _s.Length > 0); Spec.Always(_n is not null && _n.Length < 9); Spec.Always(!_o.HasValue || _o.Value > _a); Spec.Always(!ReferenceEquals(_n, null)); }", DisplayName = "what a clause can say")]
    [DataRow("private const int Max = 4; private void Holds() => Spec.Always(_a <= Max && _a <= int.MaxValue);", DisplayName = "a constant and an arrow")]
    [DataRow(Holds + " public T(int a) { if (a > 0) _a = a; } public T() : this(1) { }", DisplayName = "constructors")]
    [DataRow(Holds + " private int _b; public void Set(T other) { (this._a, other._b) = (1, 2); ((_a)) = 3; }", DisplayName = "tuples and parentheses")]
    [DataRow(Holds + " private struct Inner { public int _a; } public int M() { var i = new Inner { _a = -1 }; i._a = 3; return i._a; }", DisplayName = "a field of the same name in another type")]
    [DataRow(Holds + " public Func<int> Later() => () => _a;", DisplayName = "a lambda that reads")]
    public void AcceptedForms(string members)
    {
        var result = ContractBinder.Bind(TestSources.Compile(Class(members)), floatingPoint: true);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.IsTrue(result.Declared.Any(d => d.Method.MethodKind == MethodKind.Constructor));
    }

    [TestMethod]
    [DataRow("public void Holds() { Spec.Always(_a >= 0); }", DisplayName = "not private")]
    [DataRow("private void Holds(int b) { Spec.Always(_a >= 0); }", DisplayName = "a parameter")]
    [DataRow("private int Holds() { Spec.Always(_a >= 0); return 1; }", DisplayName = "a result")]
    [DataRow("private void Holds() { Spec.Always(_a >= 0); _a = 1; }", DisplayName = "another statement")]
    [DataRow("private void Holds() { if (_a > 1) { Spec.Always(_a >= 0); } }", DisplayName = "under a condition")]
    [DataRow("private void Holds() { void Local() { Spec.Always(_a >= 0); } }", DisplayName = "in a local function")]
    [DataRow("public int P { get { Spec.Always(_a >= 0); return 1; } }", DisplayName = "in an accessor")]
    [DataRow("private void Holds<U>() { Spec.Always(_a >= 0); }", DisplayName = "generic")]
    public void ItStandsAloneInAPrivateMethod(string members)
    {
        var result = Bind(Class(members));
        var diagnostic = TestSources.Single(result.Diagnostics, "SEL1018");
        TestSources.AssertAt(diagnostic, "Spec.Always(_a >= 0)");
        StringAssert.Contains(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), "stands in a private method");
        Assert.IsEmpty(result.Rules);
    }

    [TestMethod]
    [DataRow("public class T", "the class is not sealed")]
    [DataRow("public sealed record T", "it is a record")]
    [DataRow("public struct T", "only a class has one")]
    [DataRow("public sealed class T<U>", "the class is generic")]
    [DataRow("public class B { } public sealed class T : B", "it has a base class")]
    public void ClassesOutside(string head, string reason)
    {
        var diagnostic = TestSources.Single(Bind(Class(Holds, head)).Diagnostics, "SEL1018");
        TestSources.AssertAt(diagnostic, "Spec.Always(_a >= 0)");
        StringAssert.Contains(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), reason);
    }

    [TestMethod]
    [DataRow(Holds + " ~T() { }", "Spec.Always(_a >= 0)", "it has a finalizer")]
    [DataRow("private void Holds() => Spec.Always(1 > 0);", "Spec.Always(1 > 0)", "names no field")]
    [DataRow("public int B; private void Holds() => Spec.Always(B > 0);", "B > 0|B", "is no private field of the object")]
    [DataRow("private int B { get; set; } private void Holds() => Spec.Always(B > 0);", "B > 0|B", "is no private field of the object")]
    [DataRow("private T? _next; private void Holds() => Spec.Always(_next == null || _next._a > 0);", "_next._a", "is no private field of the object")]
    [DataRow("private List<int> _l = []; private void Holds() => Spec.Always(_l.Count > 0);", "_l.Count|_l", "only whether it is null")]
    [DataRow("private int[] _l = []; private void Holds() => Spec.Always(_l[0] > 0);", "_l[0]|_l", "only whether it is null")]
    [DataRow(Holds + " public void Take(T other) { other._a = 1; }", "other._a|_a", "need not be 'this'")]
    [DataRow(Holds + " public static T New() => new T { _a = 1 };", "_a = 1|_a", "need not be 'this'")]
    [DataRow(Holds + " private static void Set(out int a) => a = 1; public void M() => Set(out _a);", "out _a|_a", "by reference")]
    [DataRow(Holds + " public void M() { ref var a = ref _a; a = 1; }", "ref _a|_a", "by reference")]
    [DataRow(Holds + " public Action M() => () => _a = 1;", "_a = 1|_a", "outside of a constructor")]
    [DataRow(Holds + " public event Action E { add { _a = 1; } remove { } }", "_a = 1|_a", "outside of a constructor")]
    [DataRow(Holds + " [Verify] public void M(int b) { Spec.Requires(b > 0); Spec.Ensures(() => _a == b); _a = b; }", "Spec.Requires(b > 0)", "nothing checks a Spec.Requires at the caller")]
    public void WhatWouldBreakItIsReportedAtItsPlace(string members, string place, string reason)
    {
        var diagnostic = TestSources.Single(Bind(Class(members)).Diagnostics, "SEL1018");
        var source = diagnostic.Location.SourceTree!.ToString();
        var parts = place.Split('|');
        // The part after the bar is what is marked, inside of the text before it.
        Assert.AreEqual(source.IndexOf(parts[0], StringComparison.Ordinal) + parts[0].IndexOf(parts[^1], StringComparison.Ordinal), diagnostic.Location.SourceSpan.Start, diagnostic.ToString());
        Assert.AreEqual(parts[^1], source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        StringAssert.Contains(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), reason);
    }

    [TestMethod]
    public void AClauseThatDoesNotCompileIsTheErrorOfTheCompiler()
    {
        var result = Bind(Class("private void Holds() { Spec.Always(_a >= missing); }"), valid: false);
        Assert.AreEqual("CS0103", result.Diagnostics.Single().Id);
        Assert.AreEqual("SEL1011", Bind(Class("private dynamic _x = 1; private void Holds() { Spec.Always(_x); }")).Diagnostics.Single().Id);
    }

    /// <summary>The attribute at a primary constructor took the check of the class away.</summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("[method: Verify] ")]
    public void APrimaryConstructorKeepsItWithAndWithoutVerify(string attribute) // issue 470
    {
        var result = Bind("using Selvage; " + attribute + "public sealed class T(int a) { private int _a = a > 0 ? a : 0; public int A => _a; private void Holds() { Spec.Always(_a >= 0); } }");
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.AreEqual("T (constructor)", result.Declared.Single().Title);
        Assert.AreEqual("System.Void T::.ctor(System.Int32)", result.Rules.Single().Rule.Target.Signature);
        TestSources.AssertAt(result.Rules.Single().Location, "T");
    }

    /// <summary>A partial method is one method, whichever of its two parts has the attribute.</summary>
    [TestMethod]
    public void AWriterInTwoPartsIsReadOnce() // issue 470
    {
        var result = Bind(Class(Holds + " [Verify] public partial void Set(); public partial void Set() { Spec.Ensures(() => _a == 1); _a = 1; }", "public sealed partial class T"));
        Assert.IsNotEmpty(result.Diagnostics);
        Assert.DoesNotContain(d => d.Id == "SEL1008", result.Diagnostics, TestSources.Show(result.Diagnostics));
    }

    [TestMethod]
    public void AConstructorCanCarryARuleOfItsOwn()
    {
        var result = Bind("using System; using Selvage; public class P { private readonly int _a; private string? _s; private bool _b; private int? _o; [Verify] public P(int a) { Spec.Throws<ArgumentOutOfRangeException>(a < 0); Spec.Ensures(() => _a == a); if (a < 0) throw new ArgumentOutOfRangeException(); _a = a; _s = null; _b = _o == null; } }");
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.AreEqual("System.Void P::.ctor(System.Int32)", rule.Target.Signature);
        Assert.AreEqual("P (constructor)", result.Declared.Single().Title);
        Assert.IsNull(result.Declared.Single().Class);
        // The four fields are as new gives them.
        Assert.IsGreaterThanOrEqualTo(4, rule.Observed.Count(o => o.Places.All(p => p.Old && p.Fields.Count == 1)));
    }

    [TestMethod]
    [DataRow("public struct S { public int A; [Verify] public S(int a) { Spec.Ensures(() => true); A = a; } }")]
    [DataRow("public class S { [Verify] static S() { Spec.Ensures(() => true); } }")]
    public void OtherConstructorsCannot(string source)
    {
        TestSources.Single(Bind("using Selvage; " + source).Diagnostics, "SEL1009");
    }
}
