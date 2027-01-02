namespace Selvage.Tests;

/// <summary>The search for counterexamples of a rule about a returned list (ADR-76): what the child process reports of it, and how the message shows it.</summary>
[TestClass]
public sealed class ListResultProberTests // issue 570
{
    private const string Source = """
        using System.Collections.Generic;
        public enum Mode { Off, On }
        public sealed class Row { public int Units; public string Name; public int? Rest; public Mode Mode; public Row Next; public int[] Parts; }
        public static class T
        {
            public static IReadOnlyList<int> Pair(int a) => new[] { a, 7 };
            public static List<int> None(int a) => new List<int>();
            public static List<int> Null(int a) => null;
            public static IReadOnlyList<int> Long(int a) { var x = new int[a >= 0 && a <= 11 ? a + 10 : 3]; x[x.Length - 1] = 5; return x; }
            public static List<int> Same(List<int> a) { a?.Add(9); return a; }
            public static IReadOnlyList<int> Written(int a) => [a, 7];
            public static IReadOnlyList<Mode> Modes(int a) => new[] { Mode.On, (Mode)7 };
            public static IReadOnlyCollection<string> Names(int a) => new List<string> { "a\"", null };
            public static List<Row> Rows(int a) => new List<Row> { new Row { Units = 3, Name = "b", Rest = 4, Mode = Mode.On, Parts = new int[2] }, null, new Row { Parts = new int[1], Next = new Row() } };
            public static IReadOnlyCollection<int> Set(int a) => new HashSet<int> { a };
        }
        """;

    private static readonly Assembly Loaded = Assembly.Load(TestAssemblies.Compile("ProbeLists", Source));

    private static IrSlot Slot(Type type) => type.IsGenericType ? IrSlot.List(Slot(type.GetGenericArguments()[0]), type.GetGenericTypeDefinition().FullName + "<")
        : type == typeof(string) || !type.IsValueType ? IrSlot.Class(type.FullName!) : IrSlot.Of(type.IsEnum ? IrNumber.Int32 : Enum.Parse<IrNumber>(type.Name), type.FullName);

    private static IrField Of(string name) => new("Row", name);

    private static IrObservation Result(IrType type, params IrField[] steps) => IrObservation.Value(new IrPlace(IrPlace.ResultRoot, steps, false), type);

    /// <summary>The first output that violates the rule, for the inputs <c>0</c>, <c>1</c> and <c>2</c>, or for a list with the entry 1 and for null.</summary>
    private static Selvage.Evidence.Observations Judge(string name, IrExpr ensures, params IrObservation[] observed)
    {
        var method = Loaded.GetType("T")!.GetMethod(name)!;
        var rule = new IrRule("R", new IrTarget("ProbeLists", "T", name, false, [Slot(method.GetParameters()[0].ParameterType)], Slot(method.ReturnType)), null, ensures, observed);
        var list = rule.Target.Arguments[0].IsList;
        ObjectProber.Input[] inputs = list ? [new([new(rule.Target.Arguments[0].Name, new() { ["0"] = "1" })], ["#0"]), new([], ["null"])] : [new([], ["0"]), new([], ["1"]), new([], ["2"])];
        var writer = new StringWriter { NewLine = "\n" };
        var fields = JsonSerializer.Serialize(Loaded.GetType("Row")!.GetFields().Select(f => "Row::" + f.Name));
        Assert.IsTrue(ObjectProber.RunChild(Loaded, method.MetadataToken, [fields, .. inputs.Select(i => JsonSerializer.Serialize(i))], writer, _ => false));
        var outputs = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<ObjectProber.Output>(l)!).ToList();
        return ObjectProber.Judge(rule, ["a"], [], null, [.. inputs.Select(i => new ObjectProber.Candidate { Input = i })], outputs);
    }

    private static string? Shown(string name, params IrObservation[] observed) => Judge(name, IrExpr.Bool(false), observed).Counterexample?.Actual;

    private static IrExpr Is(IrExpr left, int right) => IrExpr.Binary(IrOp.Eq, IrType.Bool, false, left, IrExpr.Int32(right));

    [TestMethod]
    [DataRow("Pair", "[0, 7]", DisplayName = "an array behind an interface")]
    [DataRow("Written", "[0, 7]", DisplayName = "what C# makes for a collection expression")]
    [DataRow("None", "[]")]
    [DataRow("Null", "null")]
    [DataRow("Long", "[0, 0, 0, 0, 0, 0, 0, 0, 0, 5]", DisplayName = "ten entries are shown")]
    [DataRow("Modes", "[1, 7]")]
    [DataRow("Names", "[\"a\\\"\", null]")]
    [DataRow("Rows", "[Row, null, Row]")]
    public void TheReturnedListIsShown(string name, string shown) => Assert.AreEqual(shown, Shown(name));

    [TestMethod]
    public void ALongListIsCutAfterTenEntries()
    {
        var length = Result(IrType.Int32, IrArray.Length);
        var found = Judge("Long", Is(IrExpr.Param(0, IrType.Int32), 10), length).Counterexample!;
        Assert.AreEqual("[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, ...] with 11 entries", found.Actual);

        // What the rule reads behind the cut stands beside it.
        found = Judge("Long", Is(IrExpr.Param(0, IrType.Int32), 10), length, Result(IrType.Int32, IrArray.Entry(9)), Result(IrType.Int32, IrArray.Entry(10))).Counterexample!;
        Assert.AreEqual("[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, ...] with 11 entries, afterwards result[10] = 5", found.Actual);
    }

    [TestMethod]
    public void OfAnObjectTheFieldsTheRuleReadsAreShown()
    {
        IrObservation Entry(IrField field) => IrObservation.Value(new IrPlace(0, [field], false), IrType.Int32);
        var there = new IrPlace(IrPlace.ResultRoot, [], false);
        var units = IrObservation.Items(there, there, [IrObservation.IsNull(new IrPlace(0, [], false)), Entry(Of("Units"))], IrExpr.Bool(true));
        Assert.AreEqual("[Row { Units = 3 }, null, Row { Units = 0 }]", Shown("Rows", units));

        var all = new[] { Of("Name"), Of("Rest"), Of("Parts"), Of("Next") }.Select(f => IrObservation.IsNull(new IrPlace(IrPlace.ResultRoot, [IrArray.Entry(0), f], false))).ToArray();
        Assert.AreEqual("[Row { Name = \"b\", Rest = 4, Parts = 2 entries, Next = null }, null, Row { Name = null, Rest = null, Parts = 1 entry, Next = Row }]", Shown("Rows", all));
    }

    /// <summary>The list of the caller comes back: its entries are those after the call, and it is the same object.</summary>
    [TestMethod]
    public void TheListOfTheCallerIsTheSameObject()
    {
        var same = IrObservation.Same(new IrPlace(IrPlace.ResultRoot, [], false), new IrPlace(0, [], true));
        var before = IrObservation.Value(new IrPlace(0, [IrArray.Length], true), IrType.Int32);
        IrExpr And(IrExpr a, IrExpr b) => IrExpr.Binary(IrOp.And, IrType.Bool, false, a, b);
        var right = And(IrExpr.Param(0, IrType.Bool), IrExpr.Cond(IrType.Bool, IrExpr.Param(3, IrType.Bool), IrExpr.Bool(true), And(Is(IrExpr.Param(1, IrType.Int32), 1), Is(IrExpr.Param(2, IrType.Int32), 2))));
        IrObservation[] read = [same, before, Result(IrType.Int32, IrArray.Length), IrObservation.IsNull(new IrPlace(0, [], true))];

        Assert.IsNull(Judge("Same", right, read).Counterexample);
        Assert.AreEqual("[1, 9]", Judge("Same", Is(IrExpr.Param(2, IrType.Int32), 1), read).Counterexample!.Actual);
        Assert.AreEqual("null", Judge("Same", IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(3, IrType.Bool)), read).Counterexample!.Actual);
    }

    [TestMethod]
    public void AnotherClassBehindTheInterfaceRefutesNothing() => Assert.IsNull(Judge("Set", IrExpr.Bool(false)).Counterexample);
}
