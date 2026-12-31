namespace Selvage.Tests;

/// <summary>
/// Whether the DLL writes the fields of a rule of a class only where the rule is proven (ADR-63). The binder refuses some of these sources at their
/// place already; here only the DLL is read, as it would be if another tool had changed it.
/// </summary>
[TestClass]
public sealed class ClassWritesTests // issue 354
{
    private const string Usual = "public C(int a) { if (a < 0) throw new Exception(); _a = a; } ";

    /// <param name="keepers">The methods whose rule keeps it; one with an exclamation mark names an exception.</param>
    private static string? Problem(string members, string keepers = ".ctor!", OptimizationLevel optimization = OptimizationLevel.Release)
    {
        var image = TestAssemblies.Compile("Kept", "using System; public sealed class C { private int _a; private int? _o; private int _free; private string _s; private static object Seen; public C Next; " + members + " }", optimization: optimization);
        var methods = AssemblyInspector.Methods(new MemoryStream(image));
        var tokens = keepers.Split(' ').SelectMany(k => methods.Where(m => m.Signature.Contains(" C::" + k.TrimEnd('!') + "(", StringComparison.Ordinal)).Select(m => (m.Token, Throws: k.EndsWith('!'))))
            .ToDictionary(k => Convert.ToInt32(k.Token, 16), k => k.Throws);
        return ClassWrites.Problem(new AssemblyImage(image), ["_a", "_o", "_s"], tokens);
    }

    [TestMethod]
    [DataRow(Usual, ".ctor!", DisplayName = "a constructor")]
    [DataRow(Usual + "public C() : this(3) { _free = 1; }", ".ctor!", DisplayName = "one that calls another")]
    [DataRow(Usual + "public void Set(int v) { if (v < 0) throw new Exception(); _a = v; _free++; _s = null; _o = null; _o = v; _o = null; }", ".ctor! Set!", DisplayName = "the writes are the last thing")]
    [DataRow(Usual + "public void Set(int v) { _a = v; Seen = this; Other(); } void Other() { }", ".ctor! Set", DisplayName = "after a write a call, and the rule names no exception")]
    [DataRow(Usual + "public void Set(int v) { if (v < 0) throw new Exception(); if (v > 3) { _a = v; } else { _a = _free < 2 ? 1 : v; } }", ".ctor! Set!", DisplayName = "writes on several paths")]
    [DataRow(Usual + "public string Text() => _a.ToString() + _o.HasValue + _o.GetValueOrDefault() + _s;", ".ctor!", DisplayName = "calls that only read the number")]
    [DataRow(Usual + "public Func<int> Later() => () => _a; public int Of(C other) => other._a;", ".ctor!", DisplayName = "reads anywhere")]
    [DataRow("public C() { _a = 1; Seen = this; }", ".ctor", DisplayName = "no constructor throws, so none leaves an unfinished object")]
    [DataRow(Usual + "public void Set(int v) { try { if (v < 0) throw new Exception(); } finally { _free = 1; } _a = v; }", ".ctor! Set!", DisplayName = "a finally before the write")]
    [DataRow(Usual + "public int Loop(int n) { var s = 0; for (var i = 0; i < n; i++) { switch (i) { case 0: s++; break; case 1: s--; break; case 2: s += 2; break; default: s *= 3; break; } } _a = s; return s; }", ".ctor! Loop!", DisplayName = "loops and a switch before it")]
    public void AcceptedWrites(string members, string keepers)
    {
        Assert.IsNull(Problem(members, keepers));
        Assert.IsNull(Problem(members, keepers, OptimizationLevel.Debug));
    }

    [TestMethod]
    [DataRow(Usual + "public void Set(int v) { _a = v; }", ".ctor!", "'Set' of C writes a field of the rule, and no rule is proven for it", DisplayName = "a writer without a rule")]
    [DataRow(Usual + "public void Set(C other) { other._a = 1; }", ".ctor! Set", "'Set' of C writes a field of the rule for an object that need not be 'this'", DisplayName = "another object")]
    [DataRow(Usual + "public static void Set(C other) { other._a = 1; }", ".ctor! Set", "need not be 'this'", DisplayName = "a static method")]
    [DataRow(Usual + "public static class In { public static void Set(C other) { other._a = 1; } }", ".ctor!", "'Set' of In writes", DisplayName = "a nested type")]
    [DataRow(Usual + "public Action Later() => () => _a = 1;", ".ctor!", "no rule is proven for it", DisplayName = "a lambda")]
    [DataRow(Usual + "public Action Later(int v) => () => _a = v;", ".ctor!", "need not be 'this'", DisplayName = "a lambda with a captured value")]
    [DataRow(Usual + "public System.Collections.Generic.IEnumerable<int> Later() { _a = 1; yield return 1; }", ".ctor!", "need not be 'this'", DisplayName = "an iterator")]
    [DataRow(Usual + "public void Set() => _o = null;", ".ctor!", "no rule is proven for it", DisplayName = "null for a Nullable")]
    [DataRow(Usual + "public void Set(C o) => o._o = null;", ".ctor! Set", "need not be 'this'", DisplayName = "null for a Nullable of another object")]
    [DataRow(Usual + "public ref int Ref() => ref _a;", ".ctor!", "gives the address of a field", DisplayName = "a reference to the field")]
    [DataRow(Usual + "public void Set() => One(out _a); static void One(out int v) => v = 1;", ".ctor! Set", "gives the address of a field", DisplayName = "an out argument")]
    [DataRow(Usual + "public void Set() { ref var r = ref _a; r = 3; }", ".ctor! Set", "gives the address of a field", DisplayName = "a write through a reference")]
    [DataRow(Usual + "public void Set(bool b, C o) { (b ? this : o)._a = 3; }", ".ctor! Set", "need not be 'this'", DisplayName = "sometimes another object")]
    [DataRow(Usual + "public void Set(int v) { _a = v; if (v < 0) throw new Exception(); }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "a throw after the write")]
    [DataRow(Usual + "public void Set(int v) { _a = v; Other(); } void Other() { }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "a call after the write")]
    [DataRow(Usual + "public void Set(int v) { _a = 1; _free = checked(v + 1); }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "checked arithmetic after it")]
    [DataRow(Usual + "public void Set(int v) { _a = 1; _free = 7 / v; }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "a division after it")]
    [DataRow(Usual + "public void Set(C o) { _a = 1; o._free = 7; }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "a field of an object that can be null after it")]
    [DataRow(Usual + "public void Set(int v) { try { _a = 1; } finally { Other(); } } void Other() { }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "a finally after it")]
    [DataRow(Usual + "public void Set(int v) { while (v > 0) { v = 7 / v; _a = v; } }", ".ctor! Set!", "can throw after it has written a field", DisplayName = "the next round of a loop")]
    [DataRow("public C(int a) { Seen = this; if (a < 0) throw new Exception(); _a = a; }", ".ctor!", "a constructor of C gives 'this' to other code", DisplayName = "stored in a static field")]
    [DataRow("public C(C o) { o.Next = this; _a = 7 / o._free; }", ".ctor!", "gives 'this' to other code", DisplayName = "stored in another object")]
    [DataRow("public C(int a) { Check(a); _a = a; } void Check(int a) { if (a < 0) throw new Exception(); }", ".ctor!", "gives 'this' to other code", DisplayName = "a method of its own")]
    [DataRow("public C(int a) { Tell(this); if (a < 0) throw new Exception(); } static void Tell(C c) { Seen = c; }", ".ctor!", "gives 'this' to other code", DisplayName = "an argument")]
    [DataRow("public C(int a) { Func<int> f = () => _a; if (a < f()) throw new Exception(); }", ".ctor!", "gives 'this' to other code", DisplayName = "a delegate")]
    [DataRow("public C(int a) { var me = this; if (a > 5) me = Next; if (a < 0) throw new Exception(); if (me != null) me._free = 1; }", ".ctor!", "gives 'this' to other code", DisplayName = "a variable, which is not followed")]
    public void RefusedWrites(string members, string keepers, string reason)
        => StringAssert.Contains(Problem(members, keepers) ?? "accepted", reason);

    [TestMethod]
    public void AFieldThatIsMissingIsNoticed()
    {
        var image = TestAssemblies.Compile("Kept", "public sealed class C { int _a; public C() { _a = 1; } }");
        var token = Convert.ToInt32(AssemblyInspector.Methods(new MemoryStream(image)).Single(m => m.Signature.Contains("::.ctor", StringComparison.Ordinal)).Token, 16);
        Assert.IsNull(ClassWrites.Problem(new AssemblyImage(image), ["_a"], new Dictionary<int, bool> { [token] = false }));
        StringAssert.Contains(ClassWrites.Problem(new AssemblyImage(image), ["_a", "_b"], new Dictionary<int, bool> { [token] = false }), "has not all fields");
    }
}
