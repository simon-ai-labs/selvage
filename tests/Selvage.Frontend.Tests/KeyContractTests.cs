using Selvage.Frontend.Emit;

namespace Selvage.Frontend.Tests;

/// <summary>Clauses that ask a set, a list or a dictionary for a key (ADR-59).</summary>
[TestClass]
public class KeyContractTests // issue 117
{
    private const string Types = """
        using System.Collections.Generic;
        public enum Role { Guest, User, Admin }
        public sealed class Office
        {
            public Dictionary<string, int> Known = new Dictionary<string, int>();
            public HashSet<Role> Roles { get; } = new HashSet<Role>();
            public string Name; public byte Small;
        }
        """;

    private static string Source(string clause, string head, string more = "") => $$"""
        using Selvage;
        {{Types}}
        {{more}}
        public static class T
        {
            [Verify]
            public static {{head}}
            {
                Spec.Ensures({{clause}});
                return default;
            }
        }
        """;

    private static IrRule Bind(string clause, string head)
    {
        var result = ContractBinder.Bind(TestSources.Compile(Source(clause, head)));
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    private static string Show(IrPlace place) => (place.Root == IrPlace.ResultRoot ? "result" : "arg" + place.Root) + string.Concat(place.Fields.Select(f => "." + f.Name)) + (place.Old && place.Fields.Count > 0 ? "@old" : "");

    private static string Show(IrObservation o) => $"{o.Kind} {Show(o.Place)}" + (o.Key is { } key ? $"[{(key.Place is { } place ? Show(place) : key.Constant!.Text ?? key.Constant.Value)}] {o.Type}{(key.IsText ? " text" : "")}" : "");

    [TestMethod]
    [DataRow("bool M(HashSet<int> a, int k)", "(bool r) => r == a.Contains(k)", "Asked arg0[arg1] Bool")]
    [DataRow("bool M(IReadOnlySet<long> a, int k)", "(bool r) => r == a.Contains(k + 0) || a.Contains((k))", "", DisplayName = "an expression is no key")]
    [DataRow("bool M(IReadOnlySet<long> a, int k)", "(bool r) => r == a.Contains(k)", "Asked arg0[arg1] Bool")]
    [DataRow("bool M(HashSet<char> a)", "(bool r) => r == a.Contains('x')", "Asked arg0[120] Bool")]
    [DataRow("bool M(HashSet<bool> a, bool k)", "(bool r) => a.Contains(true) == a.Contains(k)", "Asked arg0[1] Bool|Asked arg0[arg1] Bool")]
    [DataRow("bool M(List<string> a, string k)", "(bool r) => a.Contains(\"x\") || a.Contains(k)", "Asked arg0[x] Bool text|Asked arg0[arg1] Bool text")]
    [DataRow("int M(Dictionary<int, int> a, int k)", "(int r) => a.ContainsKey(k) && a[k] == r && a.ContainsKey(r)", "Asked arg0[arg1] Bool|Asked arg0[arg1] Int32|Asked arg0[result] Bool")]
    [DataRow("long M(IReadOnlyDictionary<Role, long> a)", "(long r) => r == a[Role.Admin]", "Asked arg0[2] Int64")]
    [DataRow("bool M(Office a)", "(bool r) => a.Known != null && a.Known.ContainsKey(a.Name) && a.Roles.Contains(Role.User)", "IsNull arg0.Known|Asked arg0.Known[arg0.Name] Bool text|Asked arg0.<Roles>k__BackingField[1] Bool")]
    [DataRow("bool M(Office a)", "(bool r) => Spec.Old(a.Known[a.Name]) == 1 && Spec.Old(a.Known).ContainsKey(\"y\")", "Asked arg0.Known@old[arg0.Name@old] Int32 text|Asked arg0.Known@old[y] Bool text")]
    public void AQuestionIsOneObservation(string head, string clause, string observed)
    {
        if (observed.Length == 0)
        {
            TestSources.AssertAt(TestSources.Single(ContractBinder.Bind(TestSources.Compile(Source(clause, head))).Diagnostics, "SEL1001"), "k + 0");
            return;
        }

        Assert.AreEqual(observed, string.Join("|", Bind(clause, head).Observed.Select(Show)));
    }

    [TestMethod]
    [DataRow("bool M(HashSet<uint> a, uint key)", "a.Contains(key)", "key", "SEL1001", "a key that is no constant, parameter or field")]
    [DataRow("bool M(HashSet<string> a)", "a.Contains(null)", "null", "SEL1001", "a key that is no constant, parameter or field")]
    [DataRow("bool M(HashSet<int> a)", "a.Count == 1", "a.Count", "SEL1002", "call to 'a.Count'")]
    [DataRow("bool M(HashSet<int> a)", "a.Add(1)", "a.Add(1)", "SEL1002", "call to")]
    [DataRow("bool M(Dictionary<int, int> a)", "a.ContainsValue(1)", "a.ContainsValue(1)", "SEL1002", "call to")]
    [DataRow("bool M(Dictionary<int, string> a)", "a[1] == \"x\"", "a[1]", "SEL1002", "call to")]
    [DataRow("bool M(Dictionary<int, bool> a)", "a[1]", "a[1]", "SEL1001", "")]
    [DataRow("bool M(HashSet<double> a)", "r", "M", "SEL1009", "parameter type System.Collections.Generic.HashSet<double> is outside the profile")]
    [DataRow("bool M(ISet<int> a)", "r", "M", "SEL1009", "parameter type System.Collections.Generic.ISet<int> is outside the profile")]
    [DataRow("HashSet<int> M(HashSet<int> a)", "true", "M", "SEL1009", "return type")]
    public void OtherQuestionsAreRefusedWhereTheyStand(string head, string clause, string at, string code, string reason)
    {
        var diagnostic = TestSources.Single(ContractBinder.Bind(TestSources.Compile(Source($"({head[..head.IndexOf(" M(", StringComparison.Ordinal)]} r) => {clause}", head))).Diagnostics, code);
        TestSources.AssertAt(diagnostic, at, at == "key" ? 1 : 0);
        StringAssert.Contains(diagnostic.GetMessage(), reason);
    }

    private const string Own = """
        public abstract class Mine : IReadOnlyDictionary<int, int>
        {
            public abstract int this[int key] { get; } public abstract IEnumerable<int> Keys { get; } public abstract IEnumerable<int> Values { get; } public abstract int Count { get; }
            public abstract bool ContainsKey(int key); public abstract bool TryGetValue(int key, out int value); public abstract IEnumerator<KeyValuePair<int, int>> GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
        """;

    [TestMethod]
    public void AnInterfaceThatTheAssemblyImplementsIsNotAsked()
    {
        IReadOnlyList<Diagnostic> Problems(string type) => ContractBinder.Bind(TestSources.Compile(Source("(bool r) => r == a.ContainsKey(1)", $"bool M({type}<int, int> a)", Own))).Diagnostics;
        var diagnostic = TestSources.Single(Problems("IReadOnlyDictionary"), "SEL1001");
        TestSources.AssertAt(diagnostic, "a.ContainsKey(1)");
        StringAssert.Contains(diagnostic.GetMessage(), "which a class of this assembly implements");
        Assert.IsEmpty(Problems("Dictionary"), "Neighbouring case: no class of the assembly stands behind the class of .NET.");
    }

    [TestMethod]
    [DataRow("HashSet<int>", "HashSet`1<System.Int32>")]
    [DataRow("IReadOnlySet<Role>", "IReadOnlySet`1<Role>")]
    [DataRow("Dictionary<char, Office>", "Dictionary`2<System.Char,Office>")]
    [DataRow("IReadOnlyDictionary<string, string>", "IReadOnlyDictionary`2<System.String,System.String>")]
    public void TheTypeKeepsItsNameInTheSignature(string type, string name)
    {
        var slot = Bind("(bool r) => r", $"bool M({type} a)").Target.Declared[0];
        Assert.IsTrue(slot.IsKeyed);
        Assert.AreEqual("System.Collections.Generic." + name, slot.Name);
        Assert.IsFalse(IrSlot.Class("Office").IsKeyed);
    }

    [TestMethod]
    public void LeanKnowsTheObjectOnlyAsOne()
    {
        var text = LeanEmitter.ProgramContract(Bind("(bool r) => r == a.Contains(k) && a.Contains(-2)", "bool M(HashSet<int> a, int k)"), _ => throw new InvalidOperationException("no class"), f => f.Name);
        StringAssert.Contains(text, "params := [.ref none, .int32]");
        StringAssert.Contains(text, ".asked ⟨.arg 0, [], true⟩ (.place ⟨.arg 1, [], true⟩) Selvage.Ty.bool");
        StringAssert.Contains(text, ".asked ⟨.arg 0, [], true⟩ (.literal 18446744073709551614) Selvage.Ty.bool");
    }

    [TestMethod]
    public void AMissingKeyHasNoValueAndNullIsNotAsked()
    {
        var rule = Bind("(int r) => a.ContainsKey(k) ? r == a[k] : r == -1", "int M(Dictionary<string, int> a, string k)");
        var name = new IrObject(1, "System.String") { Text = "x" };
        bool Holds(IrObject? map, IrObject? key, int result) => IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned([map, key], [map, key], IrValue.Of(result)).Read(rule), IrValue.Of(result)).IsTrue;
        IrObject Map(params string[] keys) => new(0, "") { Keys = keys.ToDictionary(IrText.Number, _ => 7L) };
        Assert.IsTrue(Holds(Map("x", "y"), name, 7));
        Assert.IsFalse(Holds(Map("x"), name, 8));
        Assert.IsTrue(Holds(Map("y"), name, -1));
        Assert.IsFalse(Holds(Map("y"), name, 7));
        Assert.IsFalse(Holds(null, name, -1));
        Assert.IsFalse(Holds(Map(), null, -1));
        Assert.IsFalse(Holds(new IrObject(0, ""), name, -1), "Nothing is known of this object.");
        var list = Bind("(bool r) => r == a.Contains(3)", "bool M(List<int> a)");
        IrObject List(params int[] entries) => new(0, "") { Items = entries.Select(e => (object?)IrValue.Of(IrType.Int32, e)).ToList() };
        Assert.IsTrue(IrCall.Entered([List(1, 3)]).Read(list)[0].IsTrue);
        Assert.IsFalse(IrCall.Entered([List(1)]).Read(list)[0].IsTrue);
    }

    [TestMethod]
    public void OnlyWhatHasKeysIsAskedAndOnlyForAKey()
    {
        IReadOnlyList<string> Problems(IrSlot asked, IrSlot key, IrType type = IrType.Bool, bool text = false) => IrTypeChecker.Check(new IrRule("R", new IrTarget("Code", "T", "M", false, [asked, key], IrSlot.Of(IrType.Bool)), null, IrExpr.Bool(true),
            [IrObservation.Asked(new IrPlace(0, [], true), IrKey.At(new IrPlace(1, [], true), text), type)]));
        var (set, number) = (IrSlot.Class("System.Collections.Generic.HashSet`1<System.Int32>"), IrSlot.Of(IrType.Int32));
        Assert.IsEmpty(Problems(set, number));
        Assert.IsEmpty(Problems(IrSlot.List(number), number));
        Assert.IsEmpty(Problems(set, IrSlot.Class("System.String"), text: true));
        Assert.IsNotEmpty(Problems(IrSlot.Class("Office"), number));
        Assert.IsNotEmpty(Problems(IrSlot.Array(number), number));
        Assert.IsNotEmpty(Problems(set, IrSlot.Class("Office"), text: true));
        Assert.IsNotEmpty(Problems(set, IrSlot.Class("System.String")));
        Assert.IsNotEmpty(Problems(set, number, IrType.BigInteger));
    }
}
