namespace Selvage.Frontend.Tests;

/// <summary>Rules about objects (ADR-05): what a clause may name, how it is bound, and what is rejected where.</summary>
[TestClass]
public sealed class ObjectContractTests
{
    /// <summary>One method of the class Account; <paramref name="clauses"/> stand in front of its body.</summary>
    private static string Source(string clauses, string head = "public long M(Account other, long amount)", string body = "return amount;", string members = "") => $$"""
        using System;
        using Selvage;
        namespace Bank;
        public enum Mode { Off, On }
        public struct Point { public int X; }
        public sealed record Coin(long Cents) { public long Twice => Cents * 2; }
        public class Owner
        {
            private long _hidden;
            protected long _shared;
            public virtual long Level { get; set; }
            public long Hidden() => _hidden;
        }
        public class Account : Owner
        {
            internal long _balance; internal bool _closed; internal Mode _mode; internal Account _next; internal Coin _coin; internal string _name; internal int _small; internal string _title; internal int? _limit; internal Mode? _last; internal double? _rate; internal readonly object _gate = new object(); internal Point _point;
            internal static long Count; internal const long Limit = 5;
            public long Balance { get; private set; }
            public long Plain => _balance;
            public long Block { get { return this._balance; } }
            public long Arrow { get => _shared; }
            public long Wide => _small;
            public long Sum => _balance + 1;
            {{members}}
            [Verify]
            {{head}}
            {
                {{clauses}}
                {{body}}
            }
        }
        """;

    private static BoundRule Bound(string clauses, string head = "public long M(Account other, long amount)", string body = "return amount;")
    {
        var result = ContractBinder.Bind(TestSources.Compile(Source(clauses, head, body)));
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result.Rules.Single();
    }

    private static string Show(IrObservation o)
    {
        string Place(IrPlace p) => (p.Root < 0 ? "result" : "arg" + p.Root) + string.Concat(p.Fields.Select(f => "." + f.Name)) + (p.Old ? "@old" : "");
        return o.Kind + " " + string.Join(" ", o.Places.Select(Place)) + (o.Kind == IrObservationKind.Value ? " " + o.Type : "");
    }

    private static string[] Observed(string clauses, string head = "public long M(Account other, long amount)", string body = "return amount;")
        => Bound(clauses, head, body).Rule.Observed.Select(Show).ToArray();

    [TestMethod]
    [DataRow("_balance == 1L", "Value arg0._balance Int64")]
    [DataRow("this._balance == 1L", "Value arg0._balance Int64")]
    [DataRow("(this)._balance == 1L", "Value arg0._balance Int64")]
    [DataRow("_closed", "Value arg0._closed Bool")]
    [DataRow("_mode == Mode.On", "Value arg0._mode Int32")]
    [DataRow("Balance == 1L", "Value arg0.<Balance>k__BackingField Int64", DisplayName = "automatic property")]
    [DataRow("Plain == 1L", "Value arg0._balance Int64", DisplayName = "property that names a field")]
    [DataRow("Block == 1L", "Value arg0._balance Int64", DisplayName = "getter that returns a field")]
    [DataRow("Arrow == 1L", "Value arg0._shared Int64", DisplayName = "field of the base class")]
    [DataRow("_coin.Cents == 1L", "Value arg0._coin.<Cents>k__BackingField Int64", DisplayName = "property of a primary constructor of a record")]
    [DataRow("other._next._balance == 1L", "Value arg1._next._balance Int64")]
    [DataRow("amount == 1L", "Value arg2@old Int64", DisplayName = "a parameter means what was passed")]
    [DataRow("Spec.Old(_balance) == 1L", "Value arg0._balance@old Int64")]
    [DataRow("Spec.Old(_balance + other._balance) == 1L", "Value arg0._balance@old Int64", "Value arg1._balance@old Int64")]
    [DataRow("Spec.Old(_next) == _next", "Same arg0._next@old arg0._next")]
    [DataRow("other == null", "IsNull arg1@old")]
    [DataRow("null != _next", "IsNull arg0._next")]
    [DataRow("_next is null", "IsNull arg0._next")]
    [DataRow("_next is not null", "IsNull arg0._next")]
    [DataRow("_next == (Account)null", "IsNull arg0._next", DisplayName = "null of a class")]
    [DataRow("(object)(Account)null != _next", "IsNull arg0._next", DisplayName = "null of a class as an object")]
    [DataRow("ReferenceEquals(_next, (Account)(object)null)", "IsNull arg0._next", DisplayName = "null cast to a class")]
    [DataRow("_gate != null", "IsNull arg0._gate", DisplayName = "field of type object compared with null")]
    [DataRow("_next._gate is null", "IsNull arg0._next._gate")]
    [DataRow("_coin == null", "IsNull arg0._coin", DisplayName = "record compared with null")]
    [DataRow("_coin != null", "IsNull arg0._coin")]
    [DataRow("other == this", "Same arg1@old arg0@old")]
    [DataRow("ReferenceEquals(other, _next)", "Same arg1@old arg0._next")]
    [DataRow("_name == null", "IsNull arg0._name", "Value arg0._name.value BigInteger", "Value arg0._name.length Int32", DisplayName = "string and null")]
    [DataRow("_name == \"x\"", "IsNull arg0._name", "Value arg0._name.value BigInteger", "Value arg0._name.length Int32", DisplayName = "string and literal")]
    [DataRow("Spec.Old(_name) != _title", "IsNull arg0._name@old", "Value arg0._name.value@old BigInteger", "Value arg0._name.length@old Int32", "IsNull arg0._title", "Value arg0._title.value BigInteger", "Value arg0._title.length Int32", DisplayName = "two strings")]
    [DataRow("string.IsNullOrEmpty(_name)", "IsNull arg0._name", "Value arg0._name.value BigInteger", "Value arg0._name.length Int32")]
    [DataRow("_name.Length == 3", "IsNull arg0._name", "Value arg0._name.value BigInteger", "Value arg0._name.length Int32", DisplayName = "length of a string")]
    [DataRow("_limit == null", "IsNull arg0._limit", DisplayName = "empty Nullable")]
    [DataRow("_limit is not null", "IsNull arg0._limit")]
    [DataRow("_limit == (int?)null", "IsNull arg0._limit", DisplayName = "null of a Nullable")]
    [DataRow("_limit == (int?)(object)null", "IsNull arg0._limit", DisplayName = "null cast to a Nullable")]
    [DataRow("_limit.HasValue", "IsNull arg0._limit", "Value arg0._limit.value Int32")]
    [DataRow("_limit == 3", "IsNull arg0._limit", "Value arg0._limit.value Int32")]
    [DataRow("_limit > Spec.Old(_limit)", "IsNull arg0._limit", "Value arg0._limit.value Int32", "IsNull arg0._limit@old", "Value arg0._limit.value@old Int32")]
    [DataRow("_last == Mode.On", "IsNull arg0._last", "Value arg0._last.value Int32", DisplayName = "Nullable of an enum")]
    [DataRow("_balance == _balance", "Value arg0._balance Int64", DisplayName = "the same place is read once")]
    [DataRow("_balance <= Limit", "Value arg0._balance Int64", DisplayName = "constant")]
    public void ClauseReadsThePlacesItNames(string condition, params string[] expected)
        => CollectionAssert.AreEqual(expected, Observed($"Spec.Ensures((long r) => {condition});"));

    [TestMethod]
    public void PreconditionReadsTheValuesBeforeTheCallAndTheResultIsNoObservation()
    {
        var rule = Bound("Spec.Requires(_balance > 0L); Spec.Ensures((long r) => r == _balance);").Rule;

        CollectionAssert.AreEqual(new[] { "Value arg0._balance@old Int64", "Value arg0._balance Int64" }, rule.Observed.Select(Show).ToArray());
        Assert.AreEqual(IrOp.Gt, rule.Requires!.Op);
        Assert.AreEqual(IrOp.Eq, rule.Ensures.Op);
        Assert.IsTrue(rule.Target.IsInstance);
        Assert.IsFalse(rule.Target.IsScalar);
        Assert.AreEqual("System.Int64 Bank.Account::M(Bank.Account,System.Int64)", rule.Target.Signature);
        CollectionAssert.AreEqual(new[] { "Ref", "Ref", "Int64" }, rule.Target.Arguments.Select(a => a.Kind).ToArray());
    }

    [TestMethod]
    public void ReturnedObjectAndMethodWithoutResultAreBound()
    {
        CollectionAssert.AreEqual(new[] { "IsNull result", "Value result._balance Int64", "Same result arg0@old" },
            Observed("Spec.Ensures((Account r) => r != null && r._balance == 0L && r != this);", "public Account M()", "return new Account();"));

        var nothing = Bound("Spec.Ensures(() => _closed); Spec.Ensures(() => _balance == Spec.Old(_balance));", "public void M()", "_closed = true;");
        Assert.IsTrue(nothing.Rule.Target.Result.IsVoid);
        Assert.HasCount(2, nothing.Postconditions);
        Assert.AreEqual("System.Void Bank.Account::M()", nothing.Rule.Target.Signature);

        // A static method on numbers stays a rule without observations.
        Assert.IsTrue(Bound("Spec.Ensures((long r) => r == a);", "public static long M(long a)", "return a;").Rule.Target.IsScalar);
    }

    [TestMethod]
    [DataRow("Spec.Ensures((long r) => Level == 1L);", "Level", "SEL1002", DisplayName = "virtual property")]
    [DataRow("Spec.Ensures((long r) => Sum == 1L);", "Sum", "SEL1002", DisplayName = "property with code")]
    [DataRow("Spec.Ensures((long r) => Wide == 1L);", "Wide", "SEL1002", DisplayName = "property that converts a field")]
    [DataRow("Spec.Ensures((long r) => _coin.Twice == 1L);", "_coin.Twice", "SEL1002")]
    [DataRow("Spec.Ensures((long r) => Hidden() == 1L);", "Hidden()", "SEL1002", DisplayName = "call")]
    [DataRow("Spec.Ensures((long r) => new Account()._balance == 1L);", "new Account()", "SEL1002")]
    [DataRow("Spec.Ensures((long r) => Count == 1L);", "Count", "SEL1004", DisplayName = "static field")]
    [DataRow("Spec.Ensures((long r) => _coin == other._coin);", "_coin == other._coin", "SEL1010", DisplayName = "records by content")]
    [DataRow("Spec.Ensures((long r) => ReferenceEquals(_name, _title));", "_name", "SEL1001", DisplayName = "strings as objects")]
    [DataRow("Spec.Ensures((long r) => string.Equals(_name, _title, StringComparison.OrdinalIgnoreCase));", "string.Equals(_name, _title, StringComparison.OrdinalIgnoreCase)", "SEL1002", DisplayName = "another comparison")]
    [DataRow("Spec.Ensures((long r) => _gate == other);", "_gate", "SEL1001", DisplayName = "field of type object compared with an object")]
    [DataRow("Spec.Ensures((long r) => ReferenceEquals(_gate, other));", "_gate", "SEL1001", DisplayName = "field of type object as an object")]
    [DataRow("Spec.Ensures((long r) => _name.Trim() == _title);", "_name.Trim()", "SEL1002", DisplayName = "another method of a string")]
    [DataRow("Spec.Ensures((long r) => _name + amount == _title);", "amount", "SEL1001", DisplayName = "a number joined to a string")]
    [DataRow("Spec.Ensures((long r) => $\"{_name}{amount}\" == _title);", "amount", "SEL1001", DisplayName = "a number in an interpolated string")]
    [DataRow("Spec.Ensures((long r) => $\"{_name,5}\" == _title);", "{_name,5}", "SEL1001", DisplayName = "an alignment")]
    [DataRow("Spec.Ensures((long r) => $\"{_name:X}\" == _title);", "{_name:X}", "SEL1001", DisplayName = "a format")]
    [DataRow("Spec.Ensures((long r) => _name + _name[0] == _title);", "_name[0]", "SEL1001", DisplayName = "a character joined to a string")]
    [DataRow("Spec.Ensures((long r) => string.Join(\"-\", _name, _title) == _title);", "string.Join(\"-\", _name, _title)", "SEL1002", DisplayName = "string.Join")]
    [DataRow("Spec.Ensures((long r) => string.Concat((object)_name, _title) == _title);", "string.Concat((object)_name, _title)", "SEL1002", DisplayName = "Concat of objects")]
    [DataRow("Spec.Requires(Spec.Old(_name + \"x\") == _title); Spec.Ensures((long r) => r == amount);", "Spec.Old(_name + \"x\")", "SEL1005", DisplayName = "Old of a joined text in a precondition")]
    [DataRow("Spec.Ensures((long r) => _name.Equals(_title));", "_name.Equals(_title)", "SEL1002", DisplayName = "Equals of a string that can be null")]
    [DataRow("Spec.Ensures((long r) => _rate == null);", "_rate", "SEL1001", DisplayName = "Nullable outside the profile")]
    [DataRow("Spec.Ensures((long r) => _limit.ToString() == null);", "_limit.ToString()", "SEL1002", DisplayName = "another method of Nullable")]
    [DataRow("Spec.Ensures((long r) => _point.X == 1);", "_point", "SEL1001", DisplayName = "struct")]
    [DataRow("Spec.Ensures((long r) => Spec.Old(r) == 1L);", "r", "SEL1001", DisplayName = "result before the call")]
    [DataRow("Spec.Ensures((long r) => Spec.Old(other)._balance == 1L);", "Spec.Old(other)._balance", "SEL1001", DisplayName = "field after Old")]
    [DataRow("Spec.Requires(Spec.Old(_balance) == 1L); Spec.Ensures((long r) => r == amount);", "Spec.Old(_balance)", "SEL1005", DisplayName = "Old in a precondition")]
    [DataRow("Spec.Ensures(() => _balance == 1L);", "Spec.Ensures(() => _balance == 1L)", "SEL1005", DisplayName = "no parameter for the result")]
    public void WhatIsNoPlaceIsReportedWhereItStands(string clauses, string at, string id)
    {
        var compilation = TestSources.Compile(Source(clauses));
        var result = ContractBinder.Bind(compilation);

        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id, diagnostic.ToString());
        var text = compilation.SyntaxTrees.Single().ToString();
        Assert.AreEqual(at, text.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        var clause = text.IndexOf(clauses, StringComparison.Ordinal);
        Assert.IsTrue(diagnostic.Location.SourceSpan.Start >= clause && diagnostic.Location.SourceSpan.End <= clause + clauses.Length, "The diagnostic stands in the clause.");
    }

    [TestMethod]
    [DataRow("public long Pay(ReadOnlySpan<int> p)", "System.ReadOnlySpan<int>", DisplayName = "struct of .NET")]
    [DataRow("public long Pay((int A, int B) p)", "(int A, int B)", DisplayName = "tuple")]
    [DataRow("public long Pay(Func<long> p)", "System.Func<long>")]
    [DataRow("public long Pay(char p)", "char")]
    [DataRow("public long Pay(IDisposable p)", "System.IDisposable")]
    [DataRow("public long Pay(System.Collections.Generic.List<double> p)", "System.Collections.Generic.List<double>")]
    public void ParameterOfAnotherTypeIsReportedAtTheMethod(string head, string type)
    {
        var result = ContractBinder.Bind(TestSources.Compile(Source("Spec.Ensures((long r) => r == 0L);", head, "return 0L;")));

        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Pay");
        StringAssert.Contains(diagnostic.GetMessage(), "parameter type " + type);
    }

    [TestMethod]
    public void OldOutsideAClauseIsReported()
    {
        var compilation = TestSources.Compile(Source("Spec.Ensures((long r) => r == amount);", body: "return Spec.Old(amount);"));
        var diagnostic = ContractBinder.Bind(compilation).Diagnostics.Single();
        Assert.AreEqual("SEL1005", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "Spec.Old(amount)");
        StringAssert.Contains(diagnostic.GetMessage(), "ordinary call");
    }

    [TestMethod]
    public void PrivateFieldOfABaseClassIsNotWhatAGetterNames()
    {
        // The name in the getter means the static field of the surrounding class.
        var compilation = TestSources.Compile("""
            using Selvage;
            public class Base { private long _x; public long Get() => _x; }
            public static class Outer
            {
                private static long _x = 3;
                public class Inner : Base
                {
                    public long X => _x;
                    [Verify]
                    public long M() { Spec.Ensures((long r) => r == X); return X; }
                }
            }
            """);
        var diagnostic = ContractBinder.Bind(compilation).Diagnostics.Single();
        Assert.AreEqual("SEL1002", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "X", occurrence: 1);
    }

    /* Null behind a conversion: one of the language leaves it null, a user-defined one can return anything */

    /// <summary>One method with these clauses; <c>Money</c>, <c>Percent</c> and <c>Coin</c> make a value of null, and <c>Name</c> is a string that can be null.</summary>
    private static string Converting(string clauses, string head) => $$"""
        #nullable enable
        using Selvage;
        public sealed class Money { public static implicit operator Money(string? s) => new Money(); }
        public sealed record Coin(int Cents) { public static implicit operator Coin(string? s) => new Coin(1); }
        public sealed class Name { public static implicit operator string?(Name n) => null; }
        public struct Percent { public static implicit operator int?(Percent? p) => 1; }
        public static class T
        {
            [Verify]
            public static {{head}}
            {
                {{clauses}}
                return a;
            }
        }
        """;

    private const string OnMoney = "Money? M(Money? a)", OnCoin = "Coin? M(Coin? a)", OnInt = "int? M(int? a)", OnLong = "long? M(long? a)";

    [TestMethod]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => r == (Money)(string?)null);", "(Money)(string?)null", "SEL1001", DisplayName = "==, conversion on the right")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => (Money)(string?)null == r);", "(Money)(string?)null", "SEL1001", DisplayName = "==, conversion on the left")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => r != (Money)(string?)null);", "(Money)(string?)null", "SEL1001", DisplayName = "!=")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => ReferenceEquals(r, (Money)(string?)null));", "(Money)(string?)null", "SEL1001", DisplayName = "ReferenceEquals, conversion on the right")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => ReferenceEquals((Money)(string?)null, r));", "(Money)(string?)null", "SEL1001", DisplayName = "ReferenceEquals, conversion on the left")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => r == (object)(Money)(string?)null);", "(object)(Money)(string?)null", "SEL1001", DisplayName = "behind a cast to object")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => (Money)(string?)null is null);", "(Money)(string?)null", "SEL1001", DisplayName = "is null")]
    [DataRow(OnMoney, "Spec.Requires(a != (Money)(string?)null); Spec.Ensures((Money? r) => r != null);", "(Money)(string?)null", "SEL1001", DisplayName = "precondition")]
    [DataRow(OnCoin, "Spec.Ensures((Coin? r) => r == (Coin)(string?)null);", "r == (Coin)(string?)null", "SEL1010", DisplayName = "record, whose == compares the content")]
    [DataRow(OnInt, "Spec.Ensures((int? r) => r == (int?)(Percent?)null);", "(int?)(Percent?)null", "SEL1001", DisplayName = "conversion to a Nullable")]
    [DataRow(OnInt, "Spec.Ensures((int? r) => (int?)(Percent?)null != r);", "(int?)(Percent?)null", "SEL1001", DisplayName = "conversion to a Nullable on the left")]
    [DataRow(OnLong, "Spec.Ensures((long? r) => r == (long?)(int?)(Percent?)null);", "(int?)(Percent?)null", "SEL1001", DisplayName = "conversion to a Nullable, then widened")]
    [DataRow(OnInt, "Spec.Ensures((int? r) => r == (int)(int?)null);", "(int)(int?)null", "SEL1006", DisplayName = "value of an empty Nullable, which throws")]
    [DataRow(OnInt, "Spec.Ensures((int? r) => r == (int)(object?)null!);", "(int)(object?)null!", "SEL1006", DisplayName = "unboxed null, which throws")]
    [DataRow("bool M(bool a, Name? n)", "Spec.Ensures((bool r) => (n ?? \"x\") != null);", "n ?? \"x\"", "SEL1001", DisplayName = "conversion inside ??")]
    public void ConversionThatCanMakeAValueOfNullIsReportedWhereItStands(string head, string clauses, string at, string id)
    {
        var result = ContractBinder.Bind(TestSources.Compile(Converting(clauses, head)));

        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id, diagnostic.ToString());
        TestSources.AssertAt(diagnostic, at);
    }

    [TestMethod]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => r == null);")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => r == (Money?)null);")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => (object?)(Money?)null == r);")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => ReferenceEquals(r, (Money?)null));")]
    [DataRow(OnMoney, "Spec.Ensures((Money? r) => r is null);")]
    [DataRow(OnCoin, "Spec.Ensures((Coin? r) => r == (Coin?)null);")]
    [DataRow(OnInt, "Spec.Ensures((int? r) => r == (int?)null);")]
    [DataRow(OnLong, "Spec.Ensures((long? r) => r == (long?)(int?)null);")]
    public void NullBehindConversionsOfTheLanguageStaysNull(string head, string clauses)
    {
        var result = ContractBinder.Bind(TestSources.Compile(Converting(clauses, head)));

        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        CollectionAssert.Contains(rule.Observed.Select(Show).ToArray(), "IsNull result");
        Assert.AreEqual(IrKind.Param, rule.Ensures.Kind, "The clause is the question alone.");
    }

    /* A member of an extension block has the Nullable as its receiver, but it is code of the user */

    [TestMethod]
    [DataRow("a.GetValueOrDefault(5, 6)", "SEL1002", DisplayName = "more arguments than the method of .NET")]
    [DataRow("a.GetValueOrDefault(5L)", "SEL1002", DisplayName = "argument of another type")]
    [DataRow("a.GetValueOrDefault(5)", null, DisplayName = "the method of .NET, which C# prefers")]
    [DataRow("a.GetValueOrDefault()", null, DisplayName = "the method of .NET without an argument")]
    [DataRow("(a.HasValue ? a.Value : 0)", null, DisplayName = "properties of .NET, which C# prefers")]
    public void ExtensionMemberIsNotTakenForTheMemberOfNullable(string value, string? id)
    {
        var result = ContractBinder.Bind(TestSources.Compile($$"""
            using Selvage;
            public static class Ext
            {
                extension(int? x)
                {
                    public int GetValueOrDefault(int a, int b) => 78;
                    public int GetValueOrDefault(long d) => 79;
                    public bool HasValue => false;
                    public int Value => 80;
                }
            }
            public static class T
            {
                [Verify]
                public static int M(int? a) { Spec.Requires(a != null); Spec.Ensures((int r) => {{value}} == r); return a.Value; }
            }
            """));

        if (id is null)
        {
            Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
            CollectionAssert.AreEqual(new[] { "IsNull arg0@old", "Value arg0.value@old Int32" }, result.Rules.Single().Rule.Observed.Select(Show).ToArray());
            return;
        }

        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id, diagnostic.ToString());
        TestSources.AssertAt(diagnostic, value);
    }

    /* A record compared with null: == asks the virtual Equals of the object, which only the compiler may have written */

    private static BindingResult Recorded(string records, string condition) => ContractBinder.Bind(TestSources.Compile($$"""
        #nullable enable
        using Selvage;
        {{records}}
        public static class T
        {
            [Verify]
            internal static bool M(Coin? a) { Spec.Ensures((bool r) => r == ({{condition}})); return a is null; }
        }
        """));

    [TestMethod]
    [DataRow("public record Coin;", DisplayName = "a derived record can stand in another assembly")]
    [DataRow("record Coin; record Gold : Coin { public virtual bool Equals(Gold? o) => true; public override int GetHashCode() => 0; }", DisplayName = "derived record")]
    [DataRow("public sealed record Coin { public bool Equals(Coin? o) => true; public override int GetHashCode() => 0; }", DisplayName = "the record itself")]
    [DataRow("public record Metal { public virtual bool Equals(Metal? o) => true; public override int GetHashCode() => 0; } public sealed record Coin : Metal;", DisplayName = "base record")]
    [DataRow("public record Thing { public virtual bool Equals(Thing? o) => true; public override int GetHashCode() => 0; } public record Metal : Thing; public sealed record Coin : Metal;", DisplayName = "base of the base record")]
    public void RecordWhoseEqualsCanBeWrittenByHandIsNotComparedWithNull(string records)
    {
        foreach (var condition in new[] { "a == null", "null == a", "a != null", "a == (Coin?)null" })
        {
            var result = Recorded(records, condition);

            Assert.IsEmpty(result.Rules);
            var diagnostic = result.Diagnostics.Single();
            Assert.AreEqual("SEL1010", diagnostic.Id, diagnostic.ToString());
            TestSources.AssertAt(diagnostic, condition);
            StringAssert.Contains(diagnostic.GetMessage(), condition.Contains('!') ? "'op_Inequality'" : "'op_Equality'");
            StringAssert.Contains(diagnostic.GetMessage(), "'is null'");
        }

        // The question that calls nothing.
        foreach (var condition in new[] { "a is null", "ReferenceEquals(a, null)" })
        {
            var result = Recorded(records, condition);
            Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
            CollectionAssert.AreEqual(new[] { "IsNull arg0@old" }, result.Rules.Single().Rule.Observed.Select(Show).ToArray());
        }
    }

    [TestMethod]
    [DataRow("public sealed record Coin;")]
    [DataRow("public record Metal(int Grams); public sealed record Coin(int Grams) : Metal(Grams);", DisplayName = "with a base record")]
    [DataRow("public record Metal; public record Gold : Metal { public virtual bool Equals(Gold? o) => true; public override int GetHashCode() => 0; } public sealed record Coin : Metal;", DisplayName = "beside a record with an Equals of its own")]
    public void SealedRecordWithTheEqualsOfTheCompilerIsComparedWithNull(string records)
    {
        foreach (var condition in new[] { "a == null", "null == a", "a != null", "a == (Coin?)null" })
        {
            var result = Recorded(records, condition);
            Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
            CollectionAssert.AreEqual(new[] { "IsNull arg0@old" }, result.Rules.Single().Rule.Observed.Select(Show).ToArray());
        }
    }

    /* Partial properties: a clause names the half without code, and the getter stands in the other one */

    /// <summary>The rule names <c>X</c> once, in its clause; the two halves stand in the given order.</summary>
    private static CSharpCompilation Partial(string first, string second) => TestSources.Compile($$"""
        using Selvage;
        public sealed partial class Box
        {
            private int _x;
            public int Raw { get => _x; set => _x = value; }
            public partial int X {{first}}
            public partial int X {{second}}
            [Verify]
            public void Set(int v) { Spec.Ensures(() => this.X == v); Raw = v; }
        }
        """);

    [TestMethod]
    [DataRow("{ get; set; } = 0;", "{ get => field + 1; set => field = value; }", DisplayName = "getter that computes, initializer at the declaring half")]
    [DataRow("{ get; set; } = 0;", "{ get => 7; set => field = value; }", DisplayName = "getter that returns a constant, initializer at the declaring half")]
    [DataRow("{ get; set; } = 0;", "{ get { return 7; } set { field = value; } }", DisplayName = "the same with a block")]
    [DataRow("{ get; } = 3;", "{ get => field + 1; }", DisplayName = "property without a setter")]
    [DataRow("{ get; } = 3;", "=> field + 1;", DisplayName = "property with an expression body")]
    [DataRow("{ get; set; }", "{ get => field + 1; set => field = value; }", DisplayName = "without an initializer")]
    [DataRow("{ get; set; }", "{ get => field + 1; set => field = value; } = 0;", DisplayName = "initializer at the implementing half")]
    [DataRow("{ get; set; } = 0;", "{ get => field; set => field = value; }", DisplayName = "getter that returns field, as for a property that is not partial")]
    public void PartialPropertyWithCodeInItsGetterIsNoPlace(string declaring, string implementing)
    {
        foreach (var compilation in new[] { Partial(declaring, implementing), Partial(implementing, declaring) })
        {
            var result = ContractBinder.Bind(compilation);

            Assert.IsEmpty(result.Rules);
            var diagnostic = result.Diagnostics.Single();
            Assert.AreEqual("SEL1002", diagnostic.Id, diagnostic.ToString());
            TestSources.AssertAt(diagnostic, "this.X");
        }
    }

    [TestMethod]
    [DataRow("{ get; set; } = 0;", "{ get => _x; set => field = value; }", "_x", DisplayName = "getter that names a field, initializer at the declaring half")]
    [DataRow("{ get; set; } = 0;", "{ get { return this._x; } set => field = value; }", "_x", DisplayName = "the same with a block")]
    [DataRow("{ get; }", "=> _x;", "_x", DisplayName = "property with an expression body")]
    [DataRow("{ get; set; }", "{ get => _x; set => _x = value; }", "_x", DisplayName = "without a hidden field")]
    [DataRow("{ get; set; } = 0;", "{ get; set => field = value; }", "<X>k__BackingField", DisplayName = "automatic getter, initializer at the declaring half")]
    [DataRow("{ get; set; }", "{ get; set => field = value; } = 0;", "<X>k__BackingField", DisplayName = "automatic getter, initializer at the implementing half")]
    [DataRow("{ get; set; }", "{ get; set => field = value; }", "<X>k__BackingField", DisplayName = "automatic getter without an initializer")]
    public void PartialPropertyIsTheFieldItsImplementingHalfReturns(string declaring, string implementing, string field)
    {
        foreach (var compilation in new[] { Partial(declaring, implementing), Partial(implementing, declaring) })
        {
            var result = ContractBinder.Bind(compilation);

            Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
            CollectionAssert.AreEqual(new[] { "Value arg0." + field + " Int32" }, result.Rules.Single().Rule.Observed.Where(o => o.Places.All(p => p.Root == 0)).Select(Show).ToArray());
        }
    }

    [TestMethod]
    public void ContractRepresentationAndLeanTextNameTheObservations()
    {
        var rule = Bound("Spec.Requires(other != null && other != this); Spec.Ensures((long r) => r == checked(Spec.Old(other._balance) + amount));").Rule;

        var json = IrJsonWriter.Write([rule]);
        StringAssert.Contains(json, "\"observe\"");
        StringAssert.Contains(json, "Bank.Account::_balance");
        Assert.AreNotEqual(json, IrJsonWriter.Write([Bound("Spec.Requires(other != null && other != this); Spec.Ensures((long r) => r == checked(other._balance + amount));").Rule]),
            "The value before the call is another contract than the one after it.");

        var contract = LeanEmitter.ProgramContract(rule, _ => "0x02000004", f => f.Name == "_balance" ? "0x04000001" : "?");
        StringAssert.Contains(contract, "params := [.ref (some 0x02000004), .ref (some 0x02000004), .int64]");
        StringAssert.Contains(contract, ".isNull ⟨.arg 1, [], true⟩");
        StringAssert.Contains(contract, ".same ⟨.arg 1, [], true⟩ ⟨.arg 0, [], true⟩");
        StringAssert.Contains(contract, ".value ⟨.arg 1, [0x04000001], true⟩ Selvage.Ty.int64");
    }

    /* Concrete calls */

    private static readonly IrField Balance = new("Bank.Account", "_balance"), Next = new("Bank.Account", "_next");

    private static IrObject Account(int id, long balance, object? next = null)
        => new(id, "Bank.Account") { Fields = { [Balance] = IrValue.Of(balance), [Next] = next } };

    [TestMethod]
    public void CallReadsPlacesBeforeAndAfterAndMissingPlacesAreErrors()
    {
        var call = IrCall.Returned([Account(0, 5), null], [Account(0, 7, Account(1, 9)), null], Account(1, 9));
        IrPlace At(int root, bool old, params IrField[] fields) => new(root, fields, old);
        IrValue Read(IrPlace place) => call.Read(IrObservation.Value(place, IrType.Int64));

        Assert.AreEqual(IrValue.Of(5L), Read(At(0, true, Balance)));
        Assert.AreEqual(IrValue.Of(7L), Read(At(0, false, Balance)));
        Assert.AreEqual(IrValue.Of(9L), Read(At(0, false, Next, Balance)));
        Assert.IsTrue(Read(At(0, true, Next, Balance)).IsOverflow, "Beyond null there is no value.");
        Assert.IsTrue(Read(At(1, true, Balance)).IsOverflow);
        Assert.IsTrue(Read(At(0, true)).IsOverflow, "A reference is not a number.");

        Assert.AreEqual(IrValue.Of(true), call.Read(IrObservation.IsNull(At(1, true))));
        Assert.AreEqual(IrValue.Of(true), call.Read(IrObservation.IsNull(At(0, true, Next))));
        Assert.AreEqual(IrValue.Of(false), call.Read(IrObservation.IsNull(At(0, false, Next))));
        Assert.IsTrue(call.Read(IrObservation.IsNull(At(1, false, Next))).IsOverflow);

        Assert.AreEqual(IrValue.Of(true), call.Read(IrObservation.Same(At(IrPlace.ResultRoot, false), At(0, false, Next))));
        Assert.AreEqual(IrValue.Of(false), call.Read(IrObservation.Same(At(IrPlace.ResultRoot, false), At(0, true))));
        Assert.AreEqual(IrValue.Of(true), call.Read(IrObservation.Same(At(1, true), At(0, true, Next))), "Null is null.");
        Assert.IsTrue(call.Read(IrObservation.Same(At(0, true), At(1, true, Next))).IsOverflow);

        Assert.IsTrue(IrCall.Entered([null]).Read(IrObservation.IsNull(At(IrPlace.ResultRoot, false))).IsOverflow, "Before the call there is no result.");
    }

    [TestMethod]
    public void PlacesFieldsAndObservationsAreEqualByContent()
    {
        var place = new IrPlace(0, [Balance], true);
        Assert.AreEqual(place, new IrPlace(0, [], true).Then(new IrField("Bank.Account", "_balance")));
        Assert.AreEqual(place.GetHashCode(), new IrPlace(0, [new IrField("Bank.Account", "_balance")], true).GetHashCode());
        Assert.AreNotEqual(place, new IrPlace(0, [Balance], false));
        Assert.AreNotEqual(place, new IrPlace(1, [Balance], true));
        Assert.AreNotEqual(place, new IrPlace(0, [Next], true));
        Assert.AreNotEqual<object>("Bank.Account::_balance", Balance);
        Assert.AreEqual(IrObservation.IsNull(place), IrObservation.IsNull(place));
        Assert.AreEqual(IrObservation.IsNull(place).GetHashCode(), IrObservation.IsNull(place).GetHashCode());
        Assert.AreNotEqual(IrObservation.IsNull(place), IrObservation.Value(place, IrType.Bool));
        Assert.AreNotEqual(IrObservation.Same(place, place), IrObservation.Same(place, new IrPlace(1, [], true)));
    }

    /* Structs of the assembly (ADR-23) */

    /// <summary>In the model a struct is an object. That it is never null is part of every rule.</summary>
    [TestMethod]
    [DataRow("", "public long M(Point p)", 1, DisplayName = "one")]
    [DataRow("Spec.Requires(p.X > 0);", "public long M(Point p, Account other, Point q)", 2, DisplayName = "two, a class between them and a precondition")]
    [DataRow("", "public long M(Account p)", 0, DisplayName = "neighbouring case: a class")]
    public void StructIsNeverNull(string requires, string head, int structs)
    {
        var rule = Bound(requires + "Spec.Ensures((long r) => r == 0L);", head, "return 0L;").Rule;
        Assert.AreEqual(structs, rule.Observed.Count(o => o.Kind == IrObservationKind.IsNull));
        Assert.AreEqual(structs == 0, rule.Requires is null);
        if (structs == 0)
        {
            return;
        }

        IrObject Of(int x) => new(0, "Bank.Point") { Fields = { [new IrField("Bank.Point", "X")] = IrValue.Of(IrType.Int32, x) } };
        bool Admits(params object?[] arguments) => IrEvaluator.Evaluate(rule.Requires!, IrCall.Entered([new IrObject(1, "Bank.Account"), .. arguments]).Read(rule), null).IsTrue;
        Assert.IsTrue(structs == 1 ? Admits(Of(1)) : Admits(Of(1), null, Of(0)));
        Assert.IsFalse(structs == 1 ? Admits([null]) : Admits(Of(1), null, null));
        if (structs == 2)
        {
            Assert.IsFalse(Admits(null, null, Of(0)));
            Assert.IsFalse(Admits(Of(0), null, Of(0)), "The precondition still counts.");
        }
    }

    [TestMethod]
    public void FieldsOfAStructAreRead()
        => CollectionAssert.AreEqual(new[] { "IsNull arg1@old", "Value result.X Int32", "Value arg1.X Int32" }, Observed("Spec.Ensures((Point r) => r.X == p.X);", "public Point M(Point p)", "return p;"));

    [TestMethod]
    public void StructCarriesNoRuleItself()
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile("public struct P { public int X; [Selvage.Verify] public int M(int a) { Selvage.Spec.Ensures((int r) => r == a); return a; } }")).Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "M");
        StringAssert.Contains(diagnostic.GetMessage(), "instance methods of structs and interfaces are outside the profile");
    }

    /// <summary>A struct whose one marked member is on line 5.</summary>
    private static string Struct(string member, string head = "public struct P") => $$"""
        using Selvage;
        {{head}}
        {
            public int X;
            {{member}}
        }
        """;

    [TestMethod]
    [DataRow("public struct P", "[Verify] public static P Of(int x) { Spec.Ensures((P r) => r.X == x); return default; }", "P P::Of(System.Int32)", DisplayName = "result of the struct itself")]
    [DataRow("public struct P", "[Verify] public static P Max(P a, P b) { Spec.Ensures((P r) => r.X >= a.X); return a; }", "P P::Max(P,P)", DisplayName = "parameters of the struct itself")]
    [DataRow("public struct P", "[Verify] internal static int Twice(int x) { Spec.Ensures((int r) => r >= x); return x; }", "System.Int32 P::Twice(System.Int32)", DisplayName = "numbers alone")]
    [DataRow("public struct P", "[Verify] private static P Hidden(P a) { Spec.Ensures((P r) => r.X == a.X); return a; }", "P P::Hidden(P)", DisplayName = "private")]
    [DataRow("public struct P", "public static P Zero { [Verify] get { Spec.Ensures((P r) => r.X == 0); return default; } }", "P P::get_Zero()", DisplayName = "getter")]
    [DataRow("public struct P", "private static int Seven { [Verify] get { Spec.Ensures((int r) => r == 7); return 7; } }", "System.Int32 P::get_Seven()", DisplayName = "getter of a number")]
    [DataRow("public record struct P", "[Verify] public static bool Same(P a, P b) { Spec.Ensures((bool r) => r == (a.X == b.X)); return a.X == b.X; }", "System.Boolean P::Same(P,P)", DisplayName = "record")]
    [DataRow("public class P", "public static int Seven { [Verify] get { Spec.Ensures((int r) => r == 7); return 7; } }", "System.Int32 P::get_Seven()", DisplayName = "getter of a class")]
    [DataRow("public interface P", "static int Seven { [Verify] get { Spec.Ensures((int r) => r == 7); return 7; } }", "System.Int32 P::get_Seven()", DisplayName = "getter of an interface")]
    public void StaticMemberOfAStructCarriesARule(string head, string member, string signature)
    {
        var source = Struct(member, head);
        var result = ContractBinder.Bind(TestSources.Compile(head.Contains("interface", StringComparison.Ordinal) ? source.Replace("public int X;", "", StringComparison.Ordinal) : source));

        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.AreEqual(signature, result.Rules.Single().Rule.Target.Signature);
    }

    /// <summary>A static getter has no input, so its rule reads nothing but the result.</summary>
    [TestMethod]
    public void RuleOfAStaticGetterSpeaksAboutTheResultAlone()
    {
        const string Member = "public static P Zero { [Verify] get { Spec.Ensures((P r) => r.X == 0); return default; } }";
        var rule = ContractBinder.Bind(TestSources.Compile(Struct(Member))).Rules.Single().Rule;

        Assert.IsEmpty(rule.Target.Arguments);
        Assert.IsNull(rule.Requires);
        CollectionAssert.AreEqual(new[] { "Value result.X Int32" }, rule.Observed.Select(Show).ToArray());
    }

    private const string StaticInstead = "A static method or getter can carry a rule";
    private const string NoThis = "in a struct no lambda can read 'this' (CS1673), so no clause could speak about it. " + StaticInstead;
    private const string OfARefStruct = "'P' is a ref struct; .NET does not call its methods by reflection, so no run could refute the rule";

    [TestMethod]
    [DataRow("public struct P", "[Verify] public int |M|(int a) { Spec.Ensures((int r) => r == a); return a; }", NoThis, DisplayName = "instance method")]
    [DataRow("public record struct P(int Y)", "[Verify] public int |M|(int a) { Spec.Ensures((int r) => r == a); return a; }", NoThis, DisplayName = "instance method of a record")]
    [DataRow("public struct P", "public int M { [Verify] |get| { Spec.Ensures((int r) => r == 1); return 1; } }", NoThis, DisplayName = "instance getter")]
    [DataRow("public struct P", "public int M { get => 1; [Verify] |set| { Spec.Ensures(() => value == value); X = value; } }", NoThis, DisplayName = "setter that changes the struct")]
    [DataRow("public ref struct P", "[Verify] public int |M|(int a) { Spec.Ensures((int r) => r == a); return a; }", OfARefStruct, DisplayName = "instance method of a ref struct")]
    [DataRow("public ref struct P", "public int M { [Verify] |get| { Spec.Ensures((int r) => r == 1); return 1; } }", OfARefStruct, DisplayName = "instance getter of a ref struct")]
    [DataRow("public ref struct P", "[Verify] public static int |M|(int a) { Spec.Ensures((int r) => r == a); return a; }", OfARefStruct, DisplayName = "static method of a ref struct")]
    [DataRow("public ref struct P", "public static int M { [Verify] |get| { Spec.Ensures((int r) => r == 1); return 1; } }", OfARefStruct, DisplayName = "static getter of a ref struct")]
    [DataRow("public struct P<T>", "[Verify] public static int |M|(int a) { Spec.Ensures((int r) => r == a); return a; }", "non-generic types", DisplayName = "static method of a generic struct")]
    [DataRow("public struct P<T>", "public static int M { [Verify] |get| { Spec.Ensures((int r) => r == 1); return 1; } }", "non-generic types", DisplayName = "static getter of a generic struct")]
    [DataRow("public struct P<T>", "public struct Q { [Verify] public static int |M|(int a) { Spec.Ensures((int r) => r == a); return a; } }", "non-generic types", DisplayName = "struct in a generic one")]
    [DataRow("public struct P", "[Verify] public static P |M|() { Spec.Ensures((P r) => r.X == 0); return default; }", "it is static and has no parameters", DisplayName = "static method without parameters")]
    [DataRow("public struct P", "[Verify] public static P operator |-|(P a) { return a; }", "only an ordinary method", DisplayName = "operator")]
    [DataRow("public struct P", "[Verify] public static int |M|(System.Collections.Generic.List<P> a) { Spec.Ensures((int r) => r == 0); return 0; }", "parameter type System.Collections.Generic.List<P> is outside", DisplayName = "list of the struct itself")]
    [DataRow("public struct P", "[Verify] public static int |M|(in P a) { Spec.Ensures((int r) => r == 0); return 0; }", "ref, out and in parameters", DisplayName = "in parameter")]
    [DataRow("public struct P", "[Verify] public static P? |M|(int a) { Spec.Ensures((P? r) => r == null); return null; }", "return type P? is outside", DisplayName = "Nullable of the struct itself")]
    public void OtherMembersOfAStructAreReportedAtTheirName(string head, string member, string reason)
    {
        // The place is written between two bars.
        var parts = Struct(member, head).Split('|');
        var diagnostic = ContractBinder.Bind(TestSources.Compile(string.Concat(parts))) is { Rules.IsEmpty: true } result ? result.Diagnostics.Single() : throw new AssertFailedException("The method is bound.");

        Assert.AreEqual("SEL1009", diagnostic.Id);
        Assert.AreEqual(new TextSpan(parts[0].Length, parts[1].Length), diagnostic.Location.SourceSpan, diagnostic.ToString());
        StringAssert.Contains(diagnostic.GetMessage(), reason);
        Assert.AreEqual(reason == NoThis, diagnostic.GetMessage().Contains(StaticInstead, StringComparison.Ordinal), "Only where a static member would be accepted may the message recommend one.");
    }

    [TestMethod]
    public void InstanceMethodOfAnInterfaceIsNotRefusedForTheReasonOfAStruct()
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile("public interface P { [Selvage.Verify] public int M(int a) { Selvage.Spec.Ensures((int r) => r == a); return a; } }")).Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, "M");
        StringAssert.EndsWith(diagnostic.GetMessage(), "instance methods of structs and interfaces are outside the profile");
    }

    /// <summary>The compiler puts such a member elsewhere than a rule about it would look for it.</summary>
    [TestMethod]
    [DataRow("[Selvage.Verify] public static int M(int a) { Selvage.Spec.Ensures((int r) => r == a); return a; }", "M")]
    [DataRow("public static int M { [Selvage.Verify] get { Selvage.Spec.Ensures((int r) => r == 1); return 1; } }", "get")]
    public void MemberOfAnExtensionBlockIsReportedAtItsName(string member, string name)
    {
        var diagnostic = ContractBinder.Bind(TestSources.Compile("public static class E { extension(int) { " + member + " } }")).Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        TestSources.AssertAt(diagnostic, name);
        StringAssert.Contains(diagnostic.GetMessage(), "a member of an extension block is outside the profile");
    }

    /* Nullable (ADR-20) */

    /// <summary>The conditions with an operator: each comparison with each kind of operand on either side, and each arithmetic one, checked and not.</summary>
    private static IEnumerable<object[]> Operators()
    {
        foreach (var op in new[] { "<", "<=", ">", ">=", "==", "!=" })
        {
            yield return [$"a {op} b", false];
            yield return [$"a {op} d", false];
            foreach (var operand in new[] { "1 / d", "box.B", "box.N", "checked(b + 1)", "(b ?? 1 / d)" })
            {
                yield return [$"a {op} {operand}", true];
                yield return [$"{operand} {op} a", true];
            }
        }

        foreach (var op in new[] { "+", "-", "*", "/", "%" })
        {
            foreach (var mode in new[] { "checked", "unchecked" })
            {
                var throws = mode == "checked" || op is "/" or "%";
                yield return [$"{mode}(a {op} b).HasValue", throws];
                yield return [$"{mode}(a {op} b) == 5", throws];
                yield return [$"{mode}(a {op} b).GetValueOrDefault(7) > 5", throws];
                yield return [$"{mode}(a {op} 2) == b", throws && op is not ("/" or "%")];
                yield return [$"{mode}(a {op} (1 / d)).HasValue", true];
                yield return [$"{mode}(box.B {op} a) < b", true];
                yield return [$"{mode}(a {op} b).Value == 5", true];
            }
        }
    }

    /// <summary>
    /// What a condition about <c>a</c> and <c>b</c> says, for no value, the smallest, small ones and the largest, compared with the compiled condition.
    /// Where that throws, the contract gives an error, and only there.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Operators))]
    [DataRow("a.HasValue && a.Value > 4", false)]
    [DataRow("(a ?? 7) == (b ?? 9)", false)]
    [DataRow("a.GetValueOrDefault() == b.GetValueOrDefault(3)", false)]
    [DataRow("(a > 4 ? a : null) == b", false)]
    [DataRow("(a) == null || a == 8", false)]
    [DataRow("wide == a", false)]
    [DataRow("wide == 5 || wide > b", false)]
    [DataRow("a is null && b is not null", false)]
    [DataRow("a.Value == 5", true)]
    [DataRow("a.GetValueOrDefault(1 / d) == 5", true, DisplayName = "argument that is not needed")]
    [DataRow("a.GetValueOrDefault(box.B) == 5", true)]
    [DataRow("a.GetValueOrDefault(b.Value) == 5", true)]
    [DataRow("a.GetValueOrDefault(b.GetValueOrDefault(1 / d)) == 5", true)]
    [DataRow("box.N.GetValueOrDefault(d) == 5", true)]
    [DataRow("a.GetValueOrDefault(d / 2) == 5", false, DisplayName = "divisor that fits every dividend")]
    [DataRow("a.GetValueOrDefault(d / -1) == 5", true, DisplayName = "divisor that does not")]
    [DataRow("(a ?? 1 / d) == 5", true, DisplayName = "right side of ??, which C# evaluates only without a value")]
    [DataRow("(a ?? box.B) == 5", true)]
    [DataRow("a.HasValue || (b ?? 1 / d) == 5", true)]
    [DataRow("((int?)(1 / d)).HasValue", true)]
    [DataRow("((int?)(1 / d) ?? 5) == a", true)]
    [DataRow("((long?)(a + 1 / d)).HasValue", true)]
    [DataRow("wide > a + 1 / d", true)]
    [DataRow("(d > 0 ? a : 1 / d) == b", true)]
    [DataRow("(d > 0 ? a : (int?)5).HasValue", false)]
    [DataRow("(a + b + 1 / d).HasValue", true)]
    [DataRow("(a + (b + 1 / d)).HasValue", true)]
    [DataRow("(1 / d == 1 ? true : (bool?)null) == (a == b)", true)]
    [DataRow("(d > 0 ? a : null).Value == 5", true, DisplayName = "value of the constant null")]
    [DataRow("((int?)null).Value == 0", true)]
    [DataRow("(d > 0 ? a : (int?)null).GetValueOrDefault() == 5", false)]
    [DataRow("(d > 0 ? a == b : (bool?)null).Value", true)]
    [DataRow("(a + null).Value == a", true)]
    public void ConditionOnNullableMeansWhatCSharpSays(string condition, bool throws)
    {
        const string Box = "public sealed class Box { public int B; public int? N; } ";
        const string Parameters = "(int? a, int? b, long? wide, int d, ";
        var bound = ContractBinder.Bind(TestSources.Compile(Box + "public static class T { [Selvage.Verify] public static bool M" + Parameters + "Box box) { Selvage.Spec.Ensures((bool r) => r == (" + condition + ")); return true; } }"));
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        var rule = bound.Rules.Single().Rule;
        Assert.IsEmpty(IrTypeChecker.Check(rule));

        using var image = new MemoryStream();
        Assert.IsTrue(TestSources.Compile(Box + "public static class E { public static bool M" + Parameters + "object held) { var box = (Box)held; return " + condition + "; } }").Emit(image).Success);
        var assembly = System.Reflection.Assembly.Load(image.ToArray());
        var evaluated = assembly.GetType("E")!.GetMethod("M")!.CreateDelegate<Func<int?, int?, long?, int, object?, bool>>();
        object? NewBox(int value, int? optional)
        {
            var made = Activator.CreateInstance(assembly.GetType("Box")!)!;
            made.GetType().GetField("B")!.SetValue(made, value);
            made.GetType().GetField("N")!.SetValue(made, optional);
            return made;
        }

        static object? Held(string type, IrType content, long? value) => value is { } v ? new IrObject(0, type) { Fields = { [new IrField(type, "value")] = IrValue.Of(content, v) } } : null;
        static object? Int(int? value) => Held("System.Nullable`1<System.Int32>", IrType.Int32, value);
        static object BoxOf(int value, int? optional) => new IrObject(1, "Box") { Fields = { [new IrField("Box", "B")] = IrValue.Of(value), [new IrField("Box", "N")] = Int(optional) } };
        var boxes = new[] { (Real: null, Model: null), (Real: NewBox(0, null), Model: BoxOf(0, null)), (Real: NewBox(int.MaxValue, 5), Model: (object?)BoxOf(int.MaxValue, 5)) };
        var ends = new int?[] { null, int.MinValue, -1, 0, 4, 5, 8, int.MaxValue };
        var thrown = false;
        foreach (var a in ends)
        {
            foreach (var b in ends)
            {
                foreach (var wide in new long?[] { null, 5, 8 })
                {
                    foreach (var d in new[] { int.MinValue, 0, 1 })
                    {
                        foreach (var box in boxes)
                        {
                            var arguments = new List<object?> { Int(a), Int(b), Held("System.Nullable`1<System.Int64>", IrType.Int64, wide), IrValue.Of(d), box.Model };
                            var expected = Answer(() => evaluated(a, b, wide, d, box.Real));
                            thrown |= expected is null;
                            foreach (var returned in new[] { false, true })
                            {
                                var result = IrValue.Of(returned);
                                Assert.AreEqual(expected is { } answer ? IrValue.Of(returned == answer) : IrValue.Overflow, IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(arguments, arguments, result).Read(rule), result),
                                    $"{condition} with a = {a}, b = {b}, wide = {wide}, d = {d}, box = {(box.Model is null ? "null" : box.Real!.GetType().GetField("B")!.GetValue(box.Real))}");
                            }
                        }
                    }
                }
            }
        }

        Assert.AreEqual(throws, thrown, "Whether some input makes C# throw.");
    }

    /// <summary>What the compiled condition returns, or null where it throws.</summary>
    private static bool? Answer(Func<bool> condition)
    {
        try
        {
            return condition();
        }
        catch (Exception e) when (e is DivideByZeroException or OverflowException or NullReferenceException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Where every operand has a value, or C# evaluates it only if it is needed, the contract asks for nothing in addition, so its digest stays the one of 1.1.0.</summary>
    [TestMethod]
    [DataRow("a.GetValueOrDefault(7) == r", "Eq(Cond(IsNull arg1@old, 7, Value arg1.value@old Int32), r)", DisplayName = "constant")]
    [DataRow("a.GetValueOrDefault(d) == r", "Eq(Cond(IsNull arg1@old, Value arg2@old Int32, Value arg1.value@old Int32), r)", DisplayName = "parameter")]
    [DataRow("a.GetValueOrDefault(_small) == r", "Eq(Cond(IsNull arg1@old, Value arg0._small Int32, Value arg1.value@old Int32), r)", DisplayName = "field of this")]
    [DataRow("a.GetValueOrDefault(p.X) == r", "Eq(Cond(IsNull arg1@old, Value arg3.X Int32, Value arg1.value@old Int32), r)", DisplayName = "field of a struct")]
    [DataRow("a.GetValueOrDefault(d % 3) == r", "Eq(Cond(IsNull arg1@old, Rem(Value arg2@old Int32, 3), Value arg1.value@old Int32), r)", DisplayName = "divisor that fits every dividend")]
    [DataRow("(a ?? 1 / d) == r", "Eq(Cond(IsNull arg1@old, Div(1, Value arg2@old Int32), Value arg1.value@old Int32), r)", DisplayName = "right side of ??")]
    [DataRow("a < d", "Cond(IsNull arg1@old, false, Cond(false, false, Lt(Value arg1.value@old Int32, Value arg2@old Int32)))", DisplayName = "order")]
    [DataRow("(a + d).HasValue", "Not(Or(IsNull arg1@old, false))", DisplayName = "sum that wraps around")]
    [DataRow("(d > 0 ? a : null) == r", "Cond(Cond(Gt(Value arg2@old Int32, 0), IsNull arg1@old, true), false, Cond(false, false, Eq(Cond(Gt(Value arg2@old Int32, 0), Value arg1.value@old Int32, 0), r)))", DisplayName = "constant null whose value is not read")]
    [DataRow("a.GetValueOrDefault(other._small) == r", "Eq(Cond(And(Eq(Value arg4._small Int32, Value arg4._small Int32), IsNull arg1@old), Value arg4._small Int32, Value arg1.value@old Int32), r)", DisplayName = "neighbouring case: field of an object that can be null")]
    [DataRow("a.GetValueOrDefault(d % 0x7fffffff / -1) == r", "Eq(Cond(And(Eq(Div(Rem(Value arg2@old Int32, 2147483647), -1), Div(Rem(Value arg2@old Int32, 2147483647), -1)), IsNull arg1@old), Div(Rem(Value arg2@old Int32, 2147483647), -1), Value arg1.value@old Int32), r)", DisplayName = "neighbouring case: divisor -1")]
    public void OnlyAnOperandThatCanFailIsAskedForInAddition(string condition, string expected)
    {
        var rule = Bound("Spec.Ensures((int r) => " + condition + ");", "public int M(int? a, int d, Point p, Account other)", "return 0;").Rule;
        string Text(IrExpr e) => e.Kind switch
        {
            IrKind.Const => e.Value!,
            IrKind.Param => Show(rule.Observed[e.Index]),
            IrKind.Result => "r",
            _ => (e.Op == IrOp.None ? e.Kind.ToString() : e.Op.ToString()) + "(" + string.Join(", ", e.Children.Select(Text)) + ")",
        };

        Assert.AreEqual(expected, Text(rule.Ensures));
    }

    [TestMethod]
    [DataRow("(a & true) == b", "a & true", "SEL1001", DisplayName = "logic with three values")]
    [DataRow("(a ?? b) == true", "a ?? b", "SEL1001", DisplayName = "a Nullable in place of another")]
    public void ConditionOnNullableOutsideTheLanguageIsReportedWhereItStands(string condition, string at, string id)
    {
        var source = "public static class T { [Selvage.Verify] public static bool M(bool? a, bool? b) { Selvage.Spec.Ensures((bool r) => " + condition + "); return true; } }";
        var diagnostic = ContractBinder.Bind(TestSources.Compile(source)).Diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id, diagnostic.ToString());
        Assert.AreEqual(at, source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
    }

    [TestMethod]
    public void NullableOfATypeOutsideTheProfileIsNoParameter()
    {
        var source = "public static class T { [Selvage.Verify] public static bool M(int? a, double? b) { Selvage.Spec.Ensures((bool r) => r); return true; } }";
        var diagnostic = ContractBinder.Bind(TestSources.Compile(source)).Diagnostics.Single();
        Assert.AreEqual("SEL1009", diagnostic.Id);
        StringAssert.Contains(diagnostic.GetMessage(), "double? is outside the profile");
    }

    /* Strings (ADR-21) */

    [TestMethod]
    [DataRow("a == b")]
    [DataRow("a != b")]
    [DataRow("a == \"x\" || b is null")]
    [DataRow("null != b")]
    [DataRow("string.Equals(a, b)")]
    [DataRow("string.Equals(a, b, System.StringComparison.Ordinal)")]
    [DataRow("string.IsNullOrEmpty(a)")]
    [DataRow("a != null && a.Length == 1")]
    [DataRow("(a ?? \"xyz\").Length > (b ?? \"xy\").Length")]
    [DataRow("(a ?? \"x\") == b")]
    [DataRow("(a ?? b) == null")]
    [DataRow("(b == null ? a : \"\") == a")]
    [DataRow("a + b == \"xy\"")]
    [DataRow("a + b == b + a")]
    [DataRow("a + null == a")]
    [DataRow("$\"{a}\" == a")]
    [DataRow("a + \"\" == null")]
    [DataRow("(a + \"-\" + b).Length == 3")]
    [DataRow("string.IsNullOrEmpty(a + b)")]
    [DataRow("$\"{a}-{b}\" == \"x-\"")]
    [DataRow("$\"{{{a}\\\"\" == \"{y\\\"\"")]
    [DataRow("string.Concat(a, string.Concat(b, \"x\")) == \"yx\"")]
    [DataRow("string.Concat(a, null, b) == b")]
    [DataRow("string.Concat(str1: a, str0: b) == \"xy\"")]
    [DataRow("string.Concat(\"x\", null) == a")]
    [DataRow("a + (b ?? \"x\") + \"y\" == \"yxy\"")]
    [DataRow("a + (b == null ? a : \"x\") == \"yx\"")]
    [DataRow("(b == null ? a : a + b) == null")]
    [DataRow("a + 'y' + null + \"x\" == \"xyx\"")]
    [DataRow("a.Length == 1", DisplayName = "length of a text that can be null")]
    [DataRow("(b == null ? a : null).Length == 1", DisplayName = "length of the constant null")]
    [DataRow("(a ?? null).Length == 0")]
    [DataRow("(a == null ? b : a).Length == 0", DisplayName = "neighbouring case: null in the condition alone")]
    public void ConditionOnStringsMeansWhatCSharpSays(string condition)
    {
        var rule = StringRule(condition);
        using var image = new MemoryStream();
        Assert.IsTrue(TestSources.Compile("public static class E { public static bool M(string a, string b) => " + condition + "; }").Emit(image).Success);
        var evaluated = System.Reflection.Assembly.Load(image.ToArray()).GetType("E")!.GetMethod("M")!.CreateDelegate<Func<string?, string?, bool>>();
        foreach (var a in new[] { null, "", "x", "y" })
        {
            foreach (var b in new[] { null, "", "x", "y" })
            {
                static object? Held(string? text) => text is null ? null : new IrObject(0, "System.String") { Text = text, Fields = { [IrText.Field] = IrValue.Of(IrType.Int64, IrText.Number(text)), [IrText.Length] = IrValue.Of(IrType.Int32, text.Length) } };
                var arguments = new List<object?> { Held(a), Held(b) };
                var expected = Answer(() => evaluated(a, b));
                foreach (var returned in new[] { false, true })
                {
                    var result = IrValue.Of(returned);
                    Assert.AreEqual(expected is { } answer ? IrValue.Of(returned == answer) : IrValue.Overflow, IrEvaluator.Evaluate(rule.Ensures, IrCall.Returned(arguments, arguments, result).Read(rule), result), $"{condition} with a = {a ?? "null"}, b = {b ?? "null"}");
                }
            }
        }
    }

    /* Joined texts (ADR-31) */

    /// <summary>The steps of a joined text, as the C# compiler makes them: only then does a rule name the same text as the code.</summary>
    [TestMethod]
    [DataRow("a + b", "[0, 1]")]
    [DataRow("a + (b + a)", "[[0, 1], 2]", DisplayName = "a sum on the right")]
    [DataRow("a + \"x\" + \"y\" + b", "[[0, \"xy\"], 1]", DisplayName = "neighbouring constants")]
    [DataRow("a + 'x' + null + \"\" + b", "[[0, \"x\"], 1]", DisplayName = "a character, null and the empty text")]
    [DataRow("a + \"\" + b", "[0, 1]", DisplayName = "nothing between two parts")]
    [DataRow("$\"{a}: {b}\"", "[[0, \": \"], 1]", DisplayName = "holes")]
    [DataRow("$\"{a}{$\"-{b}\"}\" + \"!\"", "[[[0, \"-\"], 1], \"!\"]", DisplayName = "one interpolated string in another")]
    [DataRow("a + string.Concat(b, a)", "[[0, 1], 2]", DisplayName = "Concat in a sum")]
    [DataRow("string.Concat(a, string.Concat(b, a))", "[0, [1, 2]]", DisplayName = "Concat in Concat")]
    [DataRow("string.Concat(a, null, \"\")", "[[0, null], \"\"]", DisplayName = "Concat as it is written")]
    [DataRow("string.Concat(str1: a, str0: b)", "[0, 1]", DisplayName = "named arguments")]
    [DataRow("a + \"1\" + b + \"2\" + a", "[[[[0, \"1\"], 1], \"2\"], 2]", DisplayName = "more parts than one call of the code takes")]
    [DataRow("$\"{a}-{b}-{a}\"", "[[[[0, \"-\"], 1], \"-\"], 2]", DisplayName = "an interpolation that is built")]
    [DataRow("$\"{a}-{\"x\"}-{b}\"", "[[[[0, \"-\"], \"x\"], \"-\"], 1]", DisplayName = "a constant in a hole of one that is built")]
    [DataRow("$\"{a}{\"x\"}-{b}\"", "[[0, \"x-\"], 1]", DisplayName = "a constant in a hole of one that is joined")]
    [DataRow("$\"{a}{null}{b}\"", "[[0, \"\"], 1]", DisplayName = "null in a hole")]
    [DataRow("$\"{a}\" + $\"-{b}-\" + $\"{a}\"", "[[[[0, \"-\"], 1], \"-\"], 2]", DisplayName = "a sum of interpolations that is built")]
    [DataRow("a + $\"{b}-{a}-{b}\"", "[0, [[[[1, \"-\"], 2], \"-\"], 3]]", DisplayName = "one that is built in a sum")]
    [DataRow("$\"{a}-{$\"{b}{a}\"}-{b}\"", "[[[[0, \"-\"], [1, 2]], \"-\"], 3]", DisplayName = "one that is joined in one that is built")]
    public void JoinedTextIsWrittenInTheStepsOfTheCompiler(string text, string steps)
    {
        var rule = StringRule(text + " == b");
        var joined = rule.Observed.Where(o => o.Kind == IrObservationKind.Joined).ToList();
        CollectionAssert.AreEqual(new[] { IrType.BigInteger, IrType.Int32 }, joined.Select(o => o.Type).ToArray(), "The number and the length.");
        Assert.AreEqual(2, IrJsonWriter.WriteRule(rule).Split("\"joined\": " + steps + "}").Length - 1, IrJsonWriter.WriteRule(rule));
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        CollectionAssert.AreEquivalent(joined[0].Text!.All.Where(t => t is { IsLiteral: true, Text: not null }).Select(t => t.Text).Distinct().ToList(), IrText.In(rule).Distinct().ToList());
    }

    /// <summary>
    /// C# takes a builder of the project before the one of .NET, without a warning, and then the clause means what that one does. A short interpolation does not use it, and neither does the
    /// compiler see one that another library keeps to itself.
    /// </summary>
    [TestMethod]
    [DataRow("$\"{a}-{b}-{a}\"", "public", true, false, DisplayName = "built, with one of the project")]
    [DataRow("a + ($\"{a}-{b}\" + $\"{a}-{b}\")", "internal", true, false, DisplayName = "a sum inside of another one")]
    [DataRow("$\"{a}-{b}\"", "public", true, true, DisplayName = "joined at once")]
    [DataRow("a + \"-\" + b + \"-\" + a", "public", true, true, DisplayName = "a sum of strings")]
    [DataRow("$\"{a}-{b}-{a}\"", "public", false, false, DisplayName = "one of a library")]
    [DataRow("$\"{a}-{b}-{a}\"", "internal", false, true, DisplayName = "one that a library keeps to itself")]
    public void BuilderOfTheProjectIsNotReadAsTheOneOfDotNet(string text, string access, bool own, bool read)
    {
        var builder = "namespace System.Runtime.CompilerServices { " + access + " readonly struct DefaultInterpolatedStringHandler { public DefaultInterpolatedStringHandler(int a, int b) { } public void AppendLiteral(string s) { } public void AppendFormatted(string s) { } public string ToStringAndClear() => \"other\"; } }";
        var source = "public static class T { [Selvage.Verify] public static bool M(string a, string b) { Selvage.Spec.Ensures((bool r) => r == (" + text + " == b)); return true; } } ";
        var compilation = TestSources.Compile(own ? source + builder : source);
        if (!own)
        {
            compilation = compilation.AddReferences(TestSources.Compile(builder).WithAssemblyName("Other").ToMetadataReference());
        }

        var result = ContractBinder.Bind(compilation);
        Assert.HasCount(read ? 1 : 0, result.Rules);
        if (!read)
        {
            var diagnostic = result.Diagnostics.Single();
            Assert.AreEqual("SEL1001", diagnostic.Id);
            StringAssert.Contains(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), "DefaultInterpolatedStringHandler of its own");
            var at = compilation.SyntaxTrees.Single().ToString().Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length);
            Assert.AreEqual(text.StartsWith('a') ? "$\"{a}-{b}\" + $\"{a}-{b}\"" : text, at, "The text that is built, and nothing around it.");
        }
    }

    [TestMethod]
    [DataRow("a + null", DisplayName = "null")]
    [DataRow("a + \"\"", DisplayName = "the empty text")]
    [DataRow("$\"{a}\"", DisplayName = "one hole")]
    public void SinglePartIsNoJoinButNullBecomesEmpty(string text)
    {
        var rule = StringRule("(" + text + ") == b");
        Assert.IsFalse(rule.Observed.Any(o => o.Kind == IrObservationKind.Joined));
        CollectionAssert.AreEqual(new[] { "" }, IrText.In(rule).Distinct().ToArray());
    }

    [TestMethod]
    public void JoinedTextStandsInLeanAsItsSteps()
    {
        var lean = LeanEmitter.ProgramContract(StringRule("string.Concat(a, null) + \"x\" + b == b"), _ => "0x7A000001", _ => "?");
        StringAssert.Contains(lean, $".joined (.join (.join (.place ⟨.arg 0, [], true⟩) (.literal {IrText.Number("x")} 1)) (.place ⟨.arg 1, [], true⟩)) false");
        StringAssert.Contains(LeanEmitter.ProgramContract(StringRule("string.Concat(a, null) == b"), _ => "0x7A000001", _ => "?"), ".joined (.join (.place ⟨.arg 0, [], true⟩) (.literal 0 0)) true");
        // Two choices make four texts, and the constants next to a choice stay apart from it, as in the code.
        Assert.AreEqual(4, StringRule("(a ?? \"1\") + \"2\" + (b ?? \"3\") == b").Observed.Count(o => o.Kind == IrObservationKind.Joined && o.Type == IrType.BigInteger));
    }

    [TestMethod]
    public void ObservationsOfJoinedTextsAreTheSameOnlyForTheSameSteps()
    {
        var a = IrJoined.At(new IrPlace(0, new IrField[0], true));
        var b = IrJoined.At(new IrPlace(1, new IrField[0], true));
        var one = IrObservation.Joined(IrJoined.Join(IrJoined.Join(a, IrJoined.Of("x")), b), false);
        Assert.AreEqual(one, IrObservation.Joined(IrJoined.Join(IrJoined.Join(a, IrJoined.Of("x")), b), false));
        Assert.AreEqual(one.GetHashCode(), IrObservation.Joined(IrJoined.Join(IrJoined.Join(a, IrJoined.Of("x")), b), false).GetHashCode());
        Assert.AreEqual(IrJoined.Of("x").GetHashCode(), IrJoined.Of("x").GetHashCode());
        foreach (var other in new[] { IrJoined.Join(a, IrJoined.Join(IrJoined.Of("x"), b)), IrJoined.Join(IrJoined.Join(a, IrJoined.Of(null)), b), IrJoined.Join(IrJoined.Join(a, IrJoined.Of("y")), b), IrJoined.Join(b, a) })
        {
            Assert.AreNotEqual(one, IrObservation.Joined(other, false));
            Assert.AreNotEqual(one.Text!.GetHashCode(), other.GetHashCode());
        }

        Assert.AreNotEqual(one, IrObservation.Joined(one.Text!, true));
        Assert.IsFalse(one.Text!.Equals((object)"x"));
        Assert.AreNotEqual(IrJoined.Of(null).GetHashCode(), IrJoined.Of("x").GetHashCode());
    }

    /// <summary>An operator or a conversion of the user is code of its own, also where its operand is null.</summary>
    [TestMethod]
    [DataRow("(Own?)null + a == b", "(Own?)null + a", DisplayName = "an operator with null in front")]
    [DataRow("$\"<{a + Own.None}>\" == b", "a + Own.None", DisplayName = "an operator in a hole")]
    [DataRow("(Own)(string?)null == null", "(Own)(string?)null", DisplayName = "a conversion of null")]
    [DataRow("(int?)(Own?)null == null", "(int?)(Own?)null", DisplayName = "a conversion of null to a Nullable")]
    [DataRow("(Text.Some ?? a) == b", "Text.Some ?? a", DisplayName = "a conversion on the left of ??")]
    [DataRow("(Text.Some ?? a) + a == b", "Text.Some ?? a", DisplayName = "the same in a joined text")]
    public void OperatorOfTheUserIsNoJoinAndItsConversionOfNullIsNotNull(string condition, string at)
    {
        var source = "#nullable enable\npublic sealed class Own { public const Own? None = null; public static string operator +(Own? p, string? s) => \"z\"; public static string operator +(string? s, Own? p) => \"z\"; "
            + "public static explicit operator Own(string? s) => new Own(); public static explicit operator int?(Own? o) => 5; } "
            + "public sealed class Text { public const Text? Some = null; public static implicit operator string?(Text? t) => null; } "
            + "public static class T { [Selvage.Verify] public static bool M(string? a, string? b) { Selvage.Spec.Ensures((bool r) => r == (CONDITION)); return true; } }";
        var compilation = TestSources.Compile(source.Replace("CONDITION", condition, StringComparison.Ordinal));
        var result = ContractBinder.Bind(compilation);
        Assert.IsEmpty(result.Rules);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("SEL1001", diagnostic.Id, diagnostic.ToString());
        Assert.AreEqual(at, compilation.SyntaxTrees.Single().ToString().Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
    }

    [TestMethod]
    public void OnlyStringsAreJoined()
    {
        var at = new IrPlace(0, new IrField[0], true);
        IReadOnlyList<string> Errors(IrSlot slot, IrPlace place) => IrTypeChecker.Check(new IrRule("R1", new IrTarget("A", "N.T", "M", false, [slot], IrSlot.Of(IrType.Bool)), null, IrExpr.Bool(true),
            [IrObservation.Joined(IrJoined.Join(IrJoined.At(place), IrJoined.Of("x")), true)]));
        Assert.IsEmpty(Errors(IrSlot.Class("System.String"), at));
        Assert.Contains("observe/0: only strings are joined.", Errors(IrSlot.Class("N.C"), at));
        Assert.Contains("observe/0: only strings are joined.", Errors(IrSlot.Class("System.String"), new IrPlace(1, new IrField[0], true)));
        Assert.Contains("observe/0: only strings are joined.", Errors(IrSlot.Class("System.String"), new IrPlace(IrPlace.ResultRoot, new IrField[0], false)));
        Assert.IsEmpty(Errors(IrSlot.Class("N.C"), at.Then(new IrField("N.C", "Name"))));
    }

    [TestMethod]
    public void JoinedTextBehindNullHasNoValue()
    {
        var name = new IrField("N.C", "Name");
        var text = IrJoined.Join(IrJoined.Of("x"), IrJoined.At(new IrPlace(0, new[] { name }, true)));
        IrValue Length(object? argument) => IrCall.Entered([argument]).Read(IrObservation.Joined(text, true));
        Assert.IsTrue(Length(null).IsOverflow);
        Assert.AreEqual("1", Length(new IrObject(0, "N.C") { Fields = { [name] = null } }).ToString());
        Assert.AreEqual("3", Length(new IrObject(0, "N.C") { Fields = { [name] = new IrObject(1, "System.String") { Text = "ab" } } }).ToString());
        Assert.IsTrue(Length(new IrObject(0, "N.C") { Fields = { [name] = new IrObject(1, "System.String") } }).IsOverflow, "Without its text nothing is known.");
    }

    private static IrRule StringRule(string condition)
    {
        var bound = ContractBinder.Bind(TestSources.Compile("public static class T { [Selvage.Verify] public static bool M(string a, string b) { Selvage.Spec.Ensures((bool r) => r == (" + condition + ")); return true; } }"));
        Assert.IsEmpty(bound.Diagnostics, TestSources.Show(bound.Diagnostics));
        return bound.Rules.Single().Rule;
    }

    /// <summary>The record of a contract stays as it was before the numbers of the texts changed, so that an approval of an earlier version holds (ADR-71). The digests were made by the code before that change.</summary>
    [TestMethod]
    [DataRow("a == \"high\" || b == null || a == \"\"", "C6EE71A50E29CC275D8533B212D44A6AF161CC776CD3A6B164B79D3E24468F61")]
    [DataRow("a == \"42\" || a != \"-2147483648\" && a == \"2147483648\"", "189A32F9138DB801105E067C4351F90911366F66216FFF6D921DA26C46A12BA7")]
    [DataRow("(a ?? \"none\") + \"-7\" + b == (b == null ? null : a)", "8F3718C469A81FD780EDD347D5F92E2B1F524C3290ABD2834C7AF6A61FA1467D")]
    [DataRow("(a == null ? b : a) == (b == \"\\uffff\" ? null : \"x\")", "B2072E58D17A6F18F895575A8A754876E9220C492FD8FB117BAFA74D370CD90A")]
    [DataRow("a.Length > 3 && string.IsNullOrEmpty(b)", "B27A315C9D978148894A2136917C15010536B23C8D4CCAAF8E534D760EF0E215")]
    public void TheRecordOfAContractAboutStringsIsTheOneOfEarlierVersions(string condition, string digest) // issue 574
        => Assert.AreEqual(digest, System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(IrJsonWriter.WriteRule(StringRule(condition))))));

    [TestMethod]
    public void TextOfALiteralStandsInTheContractAndTwoTextsWithOneNumberAreNoticed()
    {
        var rule = StringRule("a == \"high\" || a == \"l\\u00f6w\"");
        CollectionAssert.AreEqual(new[] { "high", "l\u00f6w" }, IrText.In(rule).ToArray());
        StringAssert.Contains(IrJsonWriter.WriteRule(rule), "\"text\": \"l\\u00f6w\"");
        // The first six bytes of the SHA-256 of no byte are e3 b0 c4 42 98 fc.
        Assert.AreEqual(new System.Numerics.BigInteger(0xFC9842C4B0E3L), IrText.Number(""));
        Assert.AreEqual('\uffff', (char)(ushort)(IrText.Number("\uffffa") >> 80), "The first character stands in front.");
        Assert.AreNotEqual(IrText.Number("a"), IrText.Number("\u6100"));
        Assert.IsFalse(IrText.Collide(["a", "b", "a"], IrText.Number));
        Assert.IsTrue(IrText.Collide(["a", "b"], _ => 1L));
    }
}
