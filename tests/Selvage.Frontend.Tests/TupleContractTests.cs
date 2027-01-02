namespace Selvage.Frontend.Tests;

/// <summary>Tuples in a signature and in a clause (ADR-78).</summary>
[TestClass]
public sealed class TupleContractTests // issue 579
{
    private static string Source(string clauses, string head) => $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Selvage;
        namespace Bank;
        public enum Tone { Low, High }
        public struct Money { public long Cents; public bool Paid; }
        public sealed class Box { public int N; public (int, int) Pair; }
        public sealed class Same { public int N; public static bool operator ==(Same? a, Same? b) => true; public static bool operator !=(Same? a, Same? b) => false; public override bool Equals(object? o) => true; public override int GetHashCode() => 0; }
        public sealed class T
        {
            [Verify]
            public static {{head}}
            {
                {{clauses}}
                return default!;
            }
        }
        """;

    private static BindingResult Bind(string clauses, string head) => ContractBinder.Bind(TestSources.Compile(Source(clauses, head)));

    private static IrRule Bound(string clauses, string head)
    {
        var result = Bind(clauses, head);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    private static string Show(IrObservation o)
    {
        string Place(IrPlace p) => (p.Root < 0 ? "result" : "arg" + p.Root) + string.Concat(p.Fields.Select(f => "." + f.Name)) + (p.Old ? "@old" : "");
        return o.Kind + " " + string.Join(" ", o.Places.Select(Place)) + (o.Kind == IrObservationKind.Value ? " " + o.Type : "");
    }

    private static void Refused(string clauses, string head, string id, string at, string part)
    {
        var result = Bind(clauses, head);
        Assert.IsEmpty(result.Rules);
        var only = TestSources.Single(result.Diagnostics, id);
        Assert.AreEqual(at, only.Location.SourceTree!.GetText().ToString(only.Location.SourceSpan));
        StringAssert.Contains(only.GetMessage(System.Globalization.CultureInfo.InvariantCulture), part);
    }

    [TestMethod]
    [DataRow("(int Count, string? Problem)", "System.ValueTuple`2<System.Int32,System.String>")]
    [DataRow("(int, (bool, long), Tone)", "System.ValueTuple`3<System.Int32,System.ValueTuple`2<System.Boolean,System.Int64>,Bank.Tone>")]
    [DataRow("(int?, decimal)", "System.ValueTuple`2<System.Nullable`1<System.Int32>,System.Decimal>")]
    [DataRow("(Money, Box?)", "System.ValueTuple`2<Bank.Money,Bank.Box>")]
    [DataRow("(int, int, int, int, int, int, byte)", "System.ValueTuple`7<System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Byte>")]
    [DataRow("ValueTuple<int, bool>", "System.ValueTuple`2<System.Int32,System.Boolean>", DisplayName = "the type without the syntax of a tuple")]
    public void ATupleIsNamedByTheTypesOfItsParts(string type, string name)
    {
        var target = Bound("Spec.Ensures((" + type + " r) => true);", type + " M(" + type + " t)").Target;
        Assert.AreEqual(name, target.Arguments.Single().Name);
        Assert.AreEqual(name, target.Result.Name);
    }

    [TestMethod]
    [DataRow("(int A, int B)", "t.A == 1", "Value arg0.Item1 Int32")]
    [DataRow("(int A, int B)", "t.B == 1", "Value arg0.Item2 Int32")]
    [DataRow("(int A, int B)", "t.Item2 == 1", "Value arg0.Item2 Int32", DisplayName = "a named part by its number")]
    [DataRow("(int, int)", "t.Item1 == 1", "Value arg0.Item1 Int32")]
    [DataRow("(int B, int A)", "t.A == 1", "Value arg0.Item2 Int32", DisplayName = "the name says nothing but the place")]
    [DataRow("(int A, Money M)", "t.M.Cents == 1", "Value arg0.Item2.Cents Int64")]
    [DataRow("(int A, (bool B, long C) D)", "t.D.C == 1", "Value arg0.Item2.Item2 Int64")]
    public void APartIsThePlaceInTheTuple(string type, string condition, params string[] expected)
        => CollectionAssert.IsSubsetOf(expected, Bound("Spec.Ensures((int r) => " + condition + ");", "int M(" + type + " t)").Observed.Select(Show).ToArray());

    [TestMethod]
    public void ThePartsOfTheResultAreNamedAsTheMethodNamesThem()
    {
        var rule = Bound("Spec.Ensures(((int P, int Q) r) => r.P == t.B && r.Item2 == t.A);", "(int P, int Q) M((int A, int B) t)");
        CollectionAssert.AreEqual(new[] { "IsNull arg0@old", "Value result.Item1 Int32", "Value arg0.Item2 Int32", "Value result.Item2 Int32", "Value arg0.Item1 Int32" }, rule.Observed.Select(Show).ToArray());
    }

    /// <summary>Other names in the lambda could mean another part than the method says, and so they are refused.</summary>
    [TestMethod]
    [DataRow("(int Q, int P)")]
    [DataRow("(int, int)")]
    public void OtherNamesForTheResultAreRefused(string written)
        => Refused("Spec.Ensures((" + written + " r) => r.Item1 == 1);", "(int P, int Q) M(int a)", "SEL1006", written + " r", "return value conversion from (int P, int Q) to " + written);

    /// <summary>A tuple cannot be null, and the model does not know it: the rule assumes it for the argument and for every struct in it, and for nothing else.</summary>
    [TestMethod]
    [DataRow("(int, int)", "IsNull arg0@old")]
    [DataRow("(int, (bool, Money), Box?, string?, int?)", "IsNull arg0@old", "IsNull arg0.Item2@old", "IsNull arg0.Item2.Item2@old")]
    public void OnlyWhatCannotBeNullIsAssumedNotToBe(string type, params string[] expected)
    {
        var rule = Bound("Spec.Ensures((int r) => r == 0);", "int M(" + type + " t)");
        CollectionAssert.AreEqual(expected, rule.Observed.Select(Show).ToArray());
        IrValue Requires(bool isNull) => IrEvaluator.Evaluate(rule.Requires!, expected.Select((_, i) => IrValue.Of(i == expected.Length - 1 && isNull)).ToList(), null);
        Assert.IsTrue(Requires(false).IsTrue);
        Assert.IsFalse(Requires(true).IsTrue);
    }

    [TestMethod]
    [DataRow("(int, int, int, int, int, int, int, int)", "a tuple has two to seven parts")]
    [DataRow("(int, Guid Id)", "because of its part Id: System.Guid is outside the profile")]
    [DataRow("(int, double)", "because of its part Item2: double is outside the profile")]
    [DataRow("(int, (bool, object) P)", "because of its part P: (bool, object) is outside the profile because of its part Item2")]
    [DataRow("(int, DayOfWeek)", "is an enum of .NET itself")]
    [DataRow("(int, int)?", "is outside the profile")]
    [DataRow("(int, int)[]", "is outside the profile")]
    [DataRow("List<(int, double)>", "is outside the profile")]
    public void WhatTheModelHasNoTypeForIsRefused(string type, string part)
    {
        Refused("Spec.Ensures((int r) => true);", "int M(" + type + " t)", "SEL1009", "M", part);
        Refused("Spec.Ensures((" + type + " r) => true);", type + " M(int a)", "SEL1009", "M", part);
    }

    /* == (C# 7.3, tuple equality): part by part with the operator of the type of the part */

    private static IrObject Tuple(int id, params object?[] parts)
    {
        var made = new IrObject(id, "");
        for (var i = 0; i < parts.Length; i++)
        {
            made.Fields[new IrField(Two, "Item" + (i + 1))] = parts[i];
        }

        return made;
    }

    private const string Two = "System.ValueTuple`2<System.Int32,System.Int32>";

    private static IrValue Int(int value) => IrValue.Of(IrType.Int32, value);

    [TestMethod]
    [DataRow("t == u", 1, 2, 1, 2, true)]
    [DataRow("t == u", 1, 2, 1, 3, false)]
    [DataRow("t == u", 1, 2, 2, 1, false)]
    [DataRow("t != u", 1, 2, 1, 2, false)]
    [DataRow("t != u", 1, 2, 3, 2, true)]
    [DataRow("t == (1, 2)", 1, 2, 0, 0, true)]
    [DataRow("(2, t.A) == (t.B, 1)", 1, 2, 0, 0, true)]
    [DataRow("(t.A, u.A) == (1L, 5)", 1, 2, 5, 0, true, DisplayName = "int and long")]
    [DataRow("(t, 1) == (u, 1)", 1, 2, 1, 2, true, DisplayName = "a tuple in a written one")]
    [DataRow("(t, 1) == ((1, 3), 1)", 1, 2, 1, 2, false)]
    [DataRow("(t.A / u.A, 1) == (1, 2)", 1, 2, 1, 0, false)]
    public void EqualityComparesPartByPart(string condition, int a, int b, int c, int d, bool holds)
    {
        var rule = Bound("Spec.Ensures((bool r) => " + condition + ");", "bool M((int A, int B) t, (int A, int B) u)");
        object?[] inputs = [Tuple(0, Int(a), Int(b)), Tuple(1, Int(c), Int(d))];
        Assert.AreEqual(holds, IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(inputs, inputs, IrValue.Of(true)).Read(rule), IrValue.Of(true)).IsTrue);
    }

    /// <summary>C# evaluates both sides before it compares: a part that fails, fails for the whole, whatever the parts before it are.</summary>
    [TestMethod]
    [DataRow("(t.A, t.B / u.A) != (9, 1)")]
    [DataRow("!((t.A, t.B / u.A) == (9, 1))")]
    public void APartThatFailsIsNotSkipped(string condition)
    {
        var rule = Bound("Spec.Ensures((bool r) => " + condition + ");", "bool M((int A, int B) t, (int A, int B) u)");
        bool Holds(int divisor)
        {
            object?[] inputs = [Tuple(0, Int(1), Int(2)), Tuple(1, Int(divisor), Int(0))];
            return IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(inputs, inputs, IrValue.Of(true)).Read(rule), IrValue.Of(true)).IsTrue;
        }

        Assert.IsTrue(Holds(1));
        Assert.IsFalse(Holds(0));
    }

    [TestMethod]
    [DataRow("(string?, int?)", "t == u")]
    [DataRow("(string?, int?)", "t == (\"a\", 1)")]
    [DataRow("(string?, int?)", "t == (null, null)")]
    [DataRow("(string?, int?)", "(null, null) != t")]
    [DataRow("(string?, int?)", "(t.Item1, t.Item2) == (u.Item1, 3L)")]
    [DataRow("(Box?, int)", "t == (null, 1)")]
    [DataRow("(decimal, Tone)", "t == u")]
    [DataRow("(decimal, Tone)", "t == (1m, Tone.High)")]
    [DataRow("((int, bool), string?)", "t == u")]
    [DataRow("(int, bool)", "Spec.Old(t) == u")]
    public void EqualityKnowsThePartsOfTheProfile(string type, string condition)
        => Bound("Spec.Ensures((bool r) => " + condition + ");", "bool M(" + type + " t, " + type + " u)");

    [TestMethod]
    [DataRow("(Box?, int)", "t == u", "t == u", "SEL1001", DisplayName = "two references")]
    [DataRow("(Same?, int)", "t == (null, 1)", "t == (null, 1)", "SEL1001", DisplayName = "an operator of the class")]
    [DataRow("(int, int)", "t.Equals(u)", "t.Equals(u)", "SEL1002")]
    [DataRow("(int, int)", "t.CompareTo(u) == 0", "t.CompareTo(u)", "SEL1002")]
    [DataRow("(int, int)", "t.GetHashCode() == 0", "t.GetHashCode()", "SEL1002")]
    public void WhatHasNoExactMeaningIsRefusedAtItsPlace(string type, string condition, string at, string id)
        => Refused("Spec.Ensures((bool r) => " + condition + ");", "bool M(" + type + " t, " + type + " u)", id, at, "");

    /* A list of tuples */

    [TestMethod]
    [DataRow("List<(int N, string? S)>")]
    [DataRow("IReadOnlyList<(int N, string? S)>")]
    public void AnEntryHasItsParts(string type)
    {
        var rule = Bound("Spec.Requires(xs != null && xs.Count > 0); Spec.Ensures((int r) => r == xs[0].N);", "int M(" + type + " xs)");
        CollectionAssert.Contains(rule.Observed.Select(Show).ToArray(), "Value arg0.0.Item1 Int32");
        Assert.DoesNotContain(o => o.Kind == IrObservationKind.Items, rule.Observed);

        // That the entry is there is assumed, because a tuple cannot be null, and only where the list has one.
        bool Admits(IrObject? list) => IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered([list]).Read(rule), null).IsTrue;
        var entry = new IrObject(1, "");
        entry.Fields[new IrField("System.ValueTuple`2<System.Int32,System.String>", "Item1")] = Int(1);
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [entry] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [null] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [] }));
        Assert.IsFalse(Admits(null));
    }

    /// <summary>For an entry at a position that the call says (ADR-79) the rule assumes that no entry is null, because the position can be each of them.</summary>
    [TestMethod]
    public void AnEntryAtAPositionHasItsParts() // issues 579 and 580
    {
        var rule = Bound("Spec.Requires(xs != null); Spec.Ensures((int r) => r < 0 || xs[r].N > 0);", "int M(List<(int N, string? S)> xs)");
        Assert.ContainsSingle(o => o.Kind == IrObservationKind.Entry, rule.Observed);
        bool Admits(IrObject? list) => IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered([list]).Read(rule), null).IsTrue;
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [] }));
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [new IrObject(1, ""), new IrObject(2, "")] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [new IrObject(1, ""), null] }));

        // The precondition knows no result.
        Assert.IsNull(Bound("Spec.Ensures((List<(int N, string? S)> r) => r[i].N > 0);", "List<(int N, string? S)> M(int i)").Requires);
    }

    /// <summary>An entry that is an object can be null in .NET, and a number is never a reference. For them the rule assumes nothing, and the clause fails where the entry is null.</summary>
    [TestMethod]
    [DataRow("List<Box?>", "xs[r]!.N > 0")]
    [DataRow("IReadOnlyList<Box?>", "xs[r]!.N > 0")]
    [DataRow("Box?[]", "xs[r]!.N > 0")]
    [DataRow("List<Box?>", "xs.All(x => x != null && x.N > 0) && xs[0]!.N > 0")]
    [DataRow("List<int>", "xs[r] > 0")]
    [DataRow("int[]", "xs[r] > 0")]
    public void NothingIsAssumedOfAnEntryThatIsNoTuple(string type, string clause) // issues 579 and 580
    {
        var rule = Bound("Spec.Ensures((int r) => " + clause + ");", "int M(" + type + " xs)");
        Assert.IsNull(rule.Requires);
    }

    [TestMethod]
    public void NothingIsAssumedAboutAnEntryThatIsNotThere()
    {
        var rule = Bound("Spec.Ensures((int r) => xs == null || xs.Count < 2 || r == xs[1].P.Cents);", "int M(List<(int N, Money P)>? xs)");
        bool Admits(IrObject? list) => IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered([list]).Read(rule), null).IsTrue;
        IrObject Entry(object? money)
        {
            var entry = new IrObject(1, "");
            entry.Fields[new IrField("System.ValueTuple`2<System.Int32,Bank.Money>", "Item2")] = money;
            return entry;
        }

        Assert.IsTrue(Admits(null));
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [Entry(new IrObject(2, ""))] }));
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [Entry(new IrObject(2, "")), Entry(new IrObject(3, ""))] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [Entry(new IrObject(2, "")), null] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [Entry(new IrObject(2, "")), Entry(null)] }), "A struct in the entry.");
    }

    [TestMethod]
    [DataRow("xs.All(x => x.N > 0)")]
    [DataRow("xs.Any(x => x.N == 1 && x.P.Cents > 1)")]
    public void AConditionForTheEntriesReadsTheParts(string condition)
    {
        var rule = Bound("Spec.Ensures((bool r) => r == " + condition + ");", "bool M(List<(int N, Money P)>? xs)");
        Assert.HasCount(2, rule.Observed.Where(o => o.Kind == IrObservationKind.Items));

        // That no entry is null, and no struct in one, is assumed: .NET has no such list.
        bool Admits(IrObject? list) => IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered([list]).Read(rule), null).IsTrue;
        IrObject Entry(object? money)
        {
            var entry = new IrObject(1, "");
            entry.Fields[new IrField("System.ValueTuple`2<System.Int32,Bank.Money>", "Item2")] = money;
            return entry;
        }

        Assert.IsTrue(Admits(null));
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [] }));
        Assert.IsTrue(Admits(new IrObject(0, "") { Items = [Entry(new IrObject(2, "")), Entry(new IrObject(3, ""))] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [Entry(new IrObject(2, "")), null] }));
        Assert.IsFalse(Admits(new IrObject(0, "") { Items = [Entry(null)] }), "A struct in the entry.");
    }

    /* Names offered */

    [TestMethod]
    public void TheNamesOfThePartsAreOffered()
    {
        var compilation = TestSources.Compile(Source("Spec.Ensures((bool r) => r);", "bool M((int Count, Money Sum) t)"));
        var method = compilation.GetTypeByMetadataName("Bank.T")!.GetMembers("M").OfType<IMethodSymbol>().Single();
        var names = ClauseNames.Of(compilation, method).Select(n => n.Text).ToList();
        CollectionAssert.IsSubsetOf(new[] { "t.Count", "t.Sum" }, names);
    }
}
