namespace Selvage.Tests;

/// <summary>The search for counterexamples of rules about objects: which inputs it tries, how a method runs on them and what it reports.</summary>
[TestClass]
public sealed class ObjectProberTests
{
    private const string Source = """
        using System;
        namespace N
        {
            public enum Mode { Off, On }
            public class Box
            {
                public long Total { get; set; }
                public int Count; public bool Open; public Mode Mode; public Box Next; public string Name;
                public Box(int never) { throw new InvalidOperationException("The search uses no constructor."); }
                public long Add(long amount) { if (Count == 7) throw new ArgumentException("seven"); Total = unchecked(Total + amount); return Total; }
                public Box Rest() => Next;
                public void Link(Box other) { other.Next = this; }
                public static bool Same(Box a, Box b) => ReferenceEquals(a, b);
            }
            public sealed class Line { public int Units; }
            public static class Written
            {
                public static bool IsThis(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture) == "4294967338";
                public static bool IsNone(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture) == "04294967338";
                public static bool Any(long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture) == "x";
            }
            public static class Lines
            {
                public static bool Same(Line[] a, Line[] b)
                {
                    if (a == null || b == null) return a == b;
                    if (a.Length != b.Length) return false;
                    for (var i = 0; i < a.Length; i++) if (a[i] == null ? b[i] != null : b[i] == null || a[i].Units != b[i].Units) return false;
                    return true;
                }
                public static bool Short(Line[] a, Line[] b)
                {
                    if (a == null || b == null) return a == b;
                    if (a.Length != b.Length) return false;
                    for (var i = 0; i < a.Length - 1; i++) if (a[i] == null ? b[i] != null : b[i] == null || a[i].Units != b[i].Units) return false;
                    return true;
                }
                public static bool Clear(Line[] a, Line[] b) { a[0].Units = 0; return true; }
                static bool Alike(Line a, Line b) => a == null ? b == null : b != null && a.Units == b.Units;
                static int Number(System.Collections.Generic.List<Line> list, Line line) { var n = 0; for (var i = 0; i < list.Count; i++) if (Alike(list[i], line)) n++; return n; }
                public static bool Listed(System.Collections.Generic.List<Line> a, System.Collections.Generic.List<Line> b)
                {
                    if (a == null || b == null) return a == b;
                    if (a.Count != b.Count) return false;
                    for (var i = 0; i < a.Count; i++) if (!Alike(a[i], b[i])) return false;
                    return true;
                }
                public static bool Mixed(System.Collections.Generic.List<Line> a, System.Collections.Generic.List<Line> b)
                {
                    if (a == null || b == null) return a == b;
                    if (a.Count != b.Count) return false;
                    for (var i = 0; i < a.Count; i++) if (Number(a, a[i]) != Number(b, a[i])) return false;
                    return true;
                }
                public static bool AsSet(System.Collections.Generic.List<Line> a, System.Collections.Generic.List<Line> b)
                {
                    if (a == null || b == null) return a == b;
                    if (a.Count != b.Count) return false;
                    for (var i = 0; i < a.Count; i++) if (Number(b, a[i]) == 0) return false;
                    return true;
                }
            }
            public abstract class Shape { public int Area; public int Get() => Area; }
            public sealed class Square : Shape { public int Edge; }
            public static class Asks { public static int Of(Shape shape) => shape is Square s ? s.Edge : -1; public static int Get(Shape shape) => shape.Area; }
            public sealed class Round : Shape { }
            public sealed class Note
            {
                public string Text;
                public void Set(string text) { Text = text; }
                public void Mark() { Text = "done"; }
                public static int Rank(string text) => text == "hi\"gh" ? 2 : 1;
                public static string Named(string text) => text ?? "none";
                public static bool IsName(string text, int max) => text != null && text.Length <= max && text.Length <= 255 && text.Length >= 3 && text[0] != '.' && text[0] != '-' && !text.EndsWith('.');
                public static bool IsCode(string text) => text != null && text.Length >= 5 && text[0] == 'P';
            }
            public sealed class Door { public object Gate; public int Count; public int Enter() => Gate == null ? 0 : 1; }
            public sealed class Desk
            {
                public System.Collections.Generic.HashSet<string> Closed;
                public bool Opens(string name) => true;
                public static long Price(System.Collections.Generic.IReadOnlyDictionary<int, long> prices, int key) => prices.TryGetValue(key, out var price) ? price : -1;
                public static bool Has(System.Collections.Generic.List<int> list, int key) => list.Contains(key);
            }
            public sealed class Store
            {
                public System.Collections.Generic.Dictionary<Guid, int> ByGuid;
                public System.Collections.Generic.Dictionary<string, int> ByName;
                public System.Collections.Generic.HashSet<string> Names;
                public System.Collections.Generic.IReadOnlySet<Guid> Ids;
                public System.Collections.Generic.IReadOnlyDictionary<DateTime, string> ByDay;
                public System.Collections.Generic.Dictionary<int, int> Counts;
                public bool HasByGuid() => ByGuid != null;
                public bool HasByName() => ByName != null;
                public bool HasNames() => Names != null;
                public bool HasIds() => Ids != null;
                public bool HasByDay() => ByDay != null;
                public bool HasCounts() => Counts != null;
            }
            public sealed class Maybe
            {
                public Mode? Mode;
                public Mode? Flip() { var old = Mode; if (old != null) Mode = N.Mode.On; return old; }
                public static int OrFive(int? a) => a ?? 5;
                public static int? Next(int? a) { if (a == null) return null; return unchecked(a.Value + 1); }
            }
            public static class Pairs
            {
                public static (int A, int B) Turn((int A, int B) t) => (t.B, t.A);
                public static (string Name, (bool Open, int? Limit) More, Line Line) Deep((string Name, (bool Open, int? Limit) More, Line Line) t) => t;
                public static int First(System.Collections.Generic.List<(int N, (Mode Mode, long Sum) More)> xs) => xs == null || xs.Count < 2 ? 0 : xs[1].N;
            }
            public readonly record struct Span(int From, int To) { public static Span Turn(Span s, bool b) => b ? new Span(s.To, s.From) : s; }
            public abstract class Never { public int Area; public int Get() => Area; }
        }
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("ProbeObjects", Source);
    private static readonly Assembly Loaded = Assembly.Load(Image);
    private static readonly IrField Total = new("N.Box", "<Total>k__BackingField"), Count = new("N.Box", "Count"), Next = new("N.Box", "Next");

    private static IrPlace At(int root, bool old, params IrField[] fields) => new(root, fields, old);

    private static MethodInfo Method(string type, string name) => Loaded.GetType("N." + type)!.GetMethod(name)!;

    private static IrSlot Slot(Type type) => type is { IsGenericType: true, Namespace: "System.Collections.Generic" } && IrSlot.Class(Keyed(type)) is { IsKeyed: true } keyed ? keyed : type == typeof(void) ? IrSlot.Void : type == typeof(long) ? IrSlot.Of(IrType.Int64) : type == typeof(int) ? IrSlot.Of(IrType.Int32)
        : type == typeof(string) ? IrSlot.Class("System.String") : type == typeof(bool) ? IrSlot.Of(IrType.Bool) : type.IsArray ? IrSlot.Array(Slot(type.GetElementType()!)) : Nullable.GetUnderlyingType(type) is { } value ? IrSlot.Class($"System.Nullable`1<{value.FullName}>") : type is { IsGenericType: true, IsValueType: true } ? IrSlot.Class($"{type.GetGenericTypeDefinition().FullName}<{string.Join(',', type.GetGenericArguments().Select(a => Slot(a).Name))}>") : type.IsGenericType ? IrSlot.List(Slot(type.GetGenericArguments()[0])) : IrSlot.Class(type.FullName!);

    private static (IrRule Rule, ProgramImage Image) Rule(string type, string name, IrExpr? requires, IrExpr ensures, params IrObservation[] observed)
    {
        var method = Method(type, name);
        var target = new IrTarget("ProbeObjects", "N." + type, name, !method.IsStatic, method.GetParameters().Select(p => Slot(p.ParameterType)).ToList(), Slot(method.ReturnType));
        var program = ProgramExtractor.Extract(Image, method.MetadataToken, observed.Concat(observed.SelectMany(o => o.Entries)).SelectMany(o => o.Places).SelectMany(p => p.Fields).Select(f => new FieldName(f.DeclaringType, f.Name)), loops: true, texts: IrText.Number);
        return (new IrRule("R", target, requires, ensures, observed), program.Image!);
    }

    private static List<ObjectProber.Output> Run(string type, string name, ProgramImage image, IEnumerable<ObjectProber.Input> inputs)
    {
        var writer = new StringWriter { NewLine = "\n" };
        string[] lines = [JsonSerializer.Serialize(image.Fields.Where(f => f.Kind.Shape != ProgramShape.Other).Select(f => f.Name)), .. inputs.Select(i => JsonSerializer.Serialize(i))];
        Assert.IsTrue(ObjectProber.RunChild(Loaded, Method(type, name).MetadataToken, lines, writer, _ => false));
        return writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<ObjectProber.Output>(l)!).ToList();
    }

    private static Selvage.Evidence.Observations Judge(string type, string name, (IrRule Rule, ProgramImage Image) rule, params string[] names)
    {
        var candidates = ObjectProber.Candidates(rule.Rule, rule.Image, names);
        return ObjectProber.Judge(rule.Rule, names, [], null, candidates, Run(type, name, rule.Image, candidates.Select(c => c.Input)));
    }

    private static readonly IrExpr True = IrExpr.Const(IrType.Bool, "true");

    [TestMethod]
    public void CandidatesContainNullAliasesAndLinkedObjectsButNoNullForThis()
    {
        var (rule, image) = Rule("Box", "Link", null, True, IrObservation.IsNull(At(1, true)), IrObservation.IsNull(At(0, true, Next)));
        var inputs = ObjectProber.Candidates(rule, image, ["this", "other"]).Select(c => c.Input).ToList();

        Assert.IsFalse(inputs.Exists(i => i.Arguments[0] == "null"), "C# calls an instance method on an object.");
        Assert.IsTrue(inputs.Exists(i => i.Arguments[1] == "null"));
        Assert.IsTrue(inputs.Exists(i => i.Arguments[1] == i.Arguments[0]), "Two arguments can be the same object.");
        Assert.IsTrue(inputs.Exists(i => i.Arguments[1] != "null" && i.Arguments[1] != i.Arguments[0]));
        Assert.IsTrue(inputs.Exists(i => i.Objects[0].Fields["N.Box::Next"] == "#1"), "An object behind a field.");
        CollectionAssert.AreEqual(inputs.Select(i => JsonSerializer.Serialize(i)).ToList(), inputs.Select(i => JsonSerializer.Serialize(i)).Distinct().ToList(), "No input is tried twice.");
        CollectionAssert.AreEqual(inputs.Select(i => JsonSerializer.Serialize(i)).ToList(),
            ObjectProber.Candidates(rule, image, ["this", "other"]).Select(c => JsonSerializer.Serialize(c.Input)).ToList(), "Every run tries the same inputs.");
    }

    [TestMethod]
    public void CandidatesKeepThePreconditionTheLimitAndTheConstantsOfTheRule()
    {
        // this.Count == 4711 and amount is any number.
        var requires = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Const(IrType.Int32, "4711"));
        var (rule, image) = Rule("Box", "Add", requires, True, IrObservation.Value(At(0, true, Count), IrType.Int32));
        var candidates = ObjectProber.Candidates(rule, image, ["this", "amount"], limit: 50);

        Assert.HasCount(50, candidates);
        Assert.IsTrue(candidates.All(c => c.Input.Objects[0].Fields["N.Box::Count"] == "4711"));
        Assert.IsTrue(candidates.Any(c => c.Input.Arguments[1] == long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.IsEmpty(ObjectProber.Candidates(new IrRule("R", rule.Target, IrExpr.Const(IrType.Bool, "false"), True, rule.Observed), image, ["this", "amount"]));
    }

    [TestMethod]
    public void MethodRunsOnObjectsWithoutAConstructorAndReportsThemAfterwards()
    {
        var (_, image) = Rule("Box", "Link", null, True, IrObservation.Value(At(0, false, Total), IrType.Int64), IrObservation.Value(At(0, false, new IrField("N.Box", "Mode")), IrType.Int32),
            IrObservation.Value(At(0, false, new IrField("N.Box", "Open")), IrType.Bool));
        ObjectProber.Cell Box(string total, string next) => new("N.Box", new() { ["N.Box::<Total>k__BackingField"] = total, ["N.Box::Next"] = next, ["N.Box::Mode"] = "1", ["N.Box::Open"] = "true" });
        var output = Run("Box", "Link", image, [new([Box("5", "null"), Box("6", "null")], ["#0", "#1"]), new([Box("5", "null")], ["#0", "null"])]);

        Assert.AreEqual((true, null, "void"), (output[0].Built, output[0].Threw, output[0].Result));
        Assert.AreEqual("#0", output[0].Objects[1].Fields["N.Box::Next"], "The same number is the same object, before and after.");
        Assert.AreEqual("6", output[0].Objects[1].Fields["N.Box::<Total>k__BackingField"]);
        Assert.AreEqual("1", output[0].Objects[0].Fields["N.Box::Mode"]);
        Assert.AreEqual("true", output[0].Objects[0].Fields["N.Box::Open"]);
        Assert.AreEqual("System.NullReferenceException", output[1].Threw);
    }

    [TestMethod]
    public void AbstractClassIsRunWithADerivedOneAndWithoutOneNotAtAll()
    {
        var (_, shape) = Rule("Shape", "Get", null, True);
        var ran = Run("Shape", "Get", shape, [new([new("N.Shape", new() { ["N.Shape::Area"] = "9" })], ["#0"])]).Single();
        Assert.AreEqual("9", ran.Result);
        Assert.AreEqual("N.Square", ran.Objects[0].Type);

        var never = Rule("Never", "Get", null, IrExpr.Const(IrType.Bool, "false"));
        Assert.IsFalse(Run("Never", "Get", never.Image, [new([new("N.Never", [])], ["#0"])]).Single().Built);
        var observations = Judge("Never", "Get", never, "this");
        Assert.IsNull(observations.Counterexample, "A method that never ran refutes nothing.");
        Assert.AreEqual(0, observations.InDomain);
    }

    [TestMethod]
    public void ObjectsOfADerivedClassAreTriedWhereTheCodeAsksForIt()
    {
        var (rule, image) = Rule("Asks", "Of", null, True);
        var inputs = ObjectProber.Candidates(rule, image, ["shape"]).Select(c => c.Input).ToList();
        var squares = inputs.Where(i => i.Objects.Exists(o => o.Type == "N.Square")).ToList();
        Assert.IsTrue(squares.Exists(i => i.Objects[0].Fields["N.Square::Edge"] == "7"));
        Assert.IsTrue(squares.TrueForAll(i => i.Objects[0].Fields.Count == 1));
        Assert.IsTrue(inputs.Where(i => i.Objects.Exists(o => o.Type == "N.Shape")).All(i => !i.Objects[0].Fields.ContainsKey("N.Square::Edge")), "An object has only the fields of its own classes.");
        Assert.AreEqual("7", Run("Asks", "Of", image, [squares.First(i => i.Objects[0].Fields["N.Square::Edge"] == "7")]).Single().Result);

        Assert.AreEqual("N.Round", Run("Asks", "Of", image, [inputs.First(i => i.Objects.Exists(o => o.Type == "N.Shape"))]).Single().Objects[0].Type,
            "For the abstract class stands one the code did not ask for.");

        var (other, plain) = Rule("Asks", "Get", null, True);
        Assert.IsFalse(ObjectProber.Candidates(other, plain, ["shape"]).Any(c => c.Input.Objects.Exists(o => o.Type == "N.Square")), "Neighbouring case: the code does not ask.");
    }

    [TestMethod]
    public void MissingLibraryEndsTheRunWithoutAResult()
    {
        var writer = new StringWriter();
        string[] lines = ["[]", JsonSerializer.Serialize(new ObjectProber.Input([new("N.Box", [])], ["#0", "null"]))];
        Assert.IsFalse(ObjectProber.RunChild(Loaded, Method("Box", "Link").MetadataToken, lines, writer, _ => true));
        Assert.AreEqual("", writer.ToString());
        Assert.ThrowsExactly<FormatException>(() => ObjectProber.RunChild(Loaded, Method("Box", "Link").MetadataToken, ["[\"N.Box::Gone\"]"], writer, _ => false));
        Assert.ThrowsExactly<FormatException>(() => ObjectProber.RunChild(Loaded, Method("Box", "Link").MetadataToken, [], writer, _ => false)); // issue 466
    }

    [TestMethod]
    public void FirstViolationIsReportedWithInputsResultAndChangedFields()
    {
        // The result is the total before the call: wrong as soon as amount is not 0.
        var wrong = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int64), IrExpr.Param(0, IrType.Int64));
        var rule = Rule("Box", "Add", null, wrong, IrObservation.Value(At(0, true, Total), IrType.Int64), IrObservation.Value(At(0, false, Total), IrType.Int64));
        var found = Judge("Box", "Add", rule, "this", "amount").Counterexample!;

        CollectionAssert.Contains(found.Args.ToList(), "this = new");
        CollectionAssert.Contains(found.Args.ToList(), "this.Total = 0", "The property, not the field behind it.");
        Assert.IsTrue(found.Args.Any(a => a.StartsWith("amount = ", StringComparison.Ordinal) && a != "amount = 0"));
        Assert.MatchesRegex(@"^(-?\d+), afterwards this\.Total = \1$", found.Actual);

        // The right rule finds only the exception at Count == 7.
        var right = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int64), IrExpr.Param(0, IrType.Int64));
        var thrown = Judge("Box", "Add", Rule("Box", "Add", null, right, IrObservation.Value(At(0, false, Total), IrType.Int64), IrObservation.Value(At(0, true, Count), IrType.Int32)), "this", "amount").Counterexample!;
        Assert.AreEqual("throw System.ArgumentException", thrown.Actual);
        CollectionAssert.Contains(thrown.Args.ToList(), "this.Count = 7");
    }

    [TestMethod]
    public void HeldRuleHasNoCounterexampleAndAReturnedObjectIsNamed()
    {
        var same = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Bool), IrExpr.Param(0, IrType.Bool));
        var held = Judge("Box", "Same", Rule("Box", "Same", null, same, IrObservation.Same(At(0, true), At(1, true))), "a", "b");
        Assert.IsNull(held.Counterexample);
        Assert.IsGreaterThan(0, held.InDomain);

        var returned = Judge("Box", "Rest", Rule("Box", "Rest", null, IrExpr.Param(0, IrType.Bool), IrObservation.IsNull(At(IrPlace.ResultRoot, false)), IrObservation.IsNull(At(0, true, Next))), "this").Counterexample!;
        Assert.AreEqual("an object of N.Box", returned.Actual);
        CollectionAssert.Contains(returned.Args.ToList(), "this.Next = new");
    }

    /// <summary>Two lines are the same: both null, or neither and with the same units.</summary>
    private static (IrRule Rule, ProgramImage Image) Lines(string method, bool anyOrder = false)
    {
        IrField units = new("N.Line", "Units");
        IrExpr Entry(int i, IrType type) => IrExpr.Param(i, type);
        var equal = IrExpr.Cond(IrType.Bool, Entry(0, IrType.Bool), Entry(1, IrType.Bool), IrExpr.Binary(IrOp.And, IrType.Bool, false,
            IrExpr.Unary(IrOp.Not, IrType.Bool, false, Entry(1, IrType.Bool)), IrExpr.Binary(IrOp.Eq, IrType.Bool, false, Entry(2, IrType.Int32), Entry(3, IrType.Int32))));
        var items = IrObservation.Items(At(0, true), At(1, true),
            [IrObservation.IsNull(At(0, true)), IrObservation.IsNull(At(1, true)), IrObservation.Value(At(0, true, units), IrType.Int32), IrObservation.Value(At(1, true, units), IrType.Int32)], equal, anyOrder);
        return Rule("Lines", method, null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Bool), IrExpr.Param(0, IrType.Bool)), items);
    }

    [TestMethod]
    public void ArraysAreTriedEmptyLongNullAndTwiceTheSame()
    {
        var (rule, image) = Lines("Same");
        var inputs = ObjectProber.Candidates(rule, image, ["a", "b"]).Select(c => c.Input).ToList();
        int? Length(ObjectProber.Input input, int argument) => input.Arguments[argument] == "null" ? null : input.Objects[int.Parse(input.Arguments[argument][1..], System.Globalization.CultureInfo.InvariantCulture)].Fields.Count;

        CollectionAssert.AreEquivalent(new int?[] { null, 0, 1, 2, 3 }, inputs.Select(i => Length(i, 0)).Distinct().ToArray());
        Assert.IsTrue(inputs.Exists(i => i.Arguments[0] != "null" && i.Arguments[0] == i.Arguments[1]), "Both arguments can be the same array.");
        Assert.IsTrue(inputs.Exists(i => i.Objects.Exists(o => o.Type == "N.Line[]" && o.Fields.ContainsValue("null"))), "A missing entry.");
        CollectionAssert.AreEqual(inputs.Select(i => JsonSerializer.Serialize(i)).Distinct().ToList(), inputs.Select(i => JsonSerializer.Serialize(i)).ToList(), "No input is tried twice.");
    }

    [TestMethod]
    public void LoopThatStopsTooEarlyIsRefutedAndTheRightOneIsNot()
    {
        var held = Judge("Lines", "Same", Lines("Same"), "a", "b");
        Assert.IsNull(held.Counterexample);
        Assert.IsGreaterThan(0, held.InDomain);

        var found = Judge("Lines", "Short", Lines("Short"), "a", "b").Counterexample!;
        Assert.AreEqual("true", found.Actual);
        Assert.IsTrue(found.Args.Any(a => a.StartsWith("a = new[", StringComparison.Ordinal)), string.Join(", ", found.Args));
        Assert.IsTrue(found.Args.Any(a => a.StartsWith("b[0]", StringComparison.Ordinal)), string.Join(", ", found.Args));
    }

    [TestMethod]
    public void ListsAreTriedLikeArraysAndPassedAsLists()
    {
        var (rule, image) = Lines("Listed");
        var inputs = ObjectProber.Candidates(rule, image, ["a", "b"]).Select(c => c.Input).ToList();
        Assert.IsTrue(inputs.Exists(i => i.Objects.Exists(o => o.Type == "System.Collections.Generic.List`1<N.Line>" && o.Fields.Count == 3)));
        Assert.IsTrue(inputs.Exists(i => i.Arguments[0] != "null" && i.Arguments[0] == i.Arguments[1]), "Both arguments can be the same list.");
        var held = Judge("Lines", "Listed", (rule, image), "a", "b");
        Assert.IsNull(held.Counterexample);
        Assert.IsGreaterThan(0, held.InDomain);
    }

    [TestMethod]
    public void ComparisonThatIgnoresHowOftenAnEntryOccursIsRefuted()
    {
        Assert.IsNull(Judge("Lines", "Mixed", Lines("Mixed", anyOrder: true), "a", "b").Counterexample);
        var found = Judge("Lines", "AsSet", Lines("AsSet", anyOrder: true), "a", "b").Counterexample!;
        Assert.AreEqual("true", found.Actual);
        Assert.IsNotNull(Judge("Lines", "Mixed", Lines("Mixed"), "a", "b").Counterexample, "Another order is a difference where the order counts.");
        Assert.IsNotNull(Judge("Lines", "Listed", Lines("Listed", anyOrder: true), "a", "b").Counterexample, "Another order is no difference where it does not count.");
    }

    [TestMethod]
    public void EntriesOfAnArrayAreReportedAsTheMethodLeavesThem()
    {
        var (_, image) = Rule("Lines", "Clear", null, True, IrObservation.Value(At(0, false, new IrField("N.Line", "Units")), IrType.Int32));
        var output = Run("Lines", "Clear", image, [new([new("N.Line[]", new() { ["0"] = "#1", ["1"] = "null" }), new("N.Line", new() { ["N.Line::Units"] = "5" })], ["#0", "null"])]).Single();
        CollectionAssert.AreEquivalent(new Dictionary<string, string> { ["0"] = "#1", ["1"] = "null" }, output.Objects[0].Fields);
        Assert.AreEqual("0", output.Objects[1].Fields["N.Line::Units"]);
    }

    [TestMethod]
    public void ChildModeOfTheCommandLineRunsAMethodByItsToken()
    {
        // The DLL stays loaded in this process, and Windows deletes no loaded file: a fixed place that the next run overwrites.
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "probe-objects")).FullName;
        var dll = Path.Combine(directory, "ProbeObjects.dll");
        File.WriteAllBytes(dll, Image);
        var input = Path.Combine(directory, "input.txt");
        File.WriteAllLines(input, ["[\"N.Shape::Area\"]", JsonSerializer.Serialize(new ObjectProber.Input([new("N.Square", new() { ["N.Shape::Area"] = "3" })], ["#0"]))]);
        using var state = new ProcessState();
        Assert.AreEqual(0, Prober.RunChild([dll, Method("Shape", "Get").MetadataToken.ToString(System.Globalization.CultureInfo.InvariantCulture), input]), state.Error);
        Assert.AreEqual("3", JsonSerializer.Deserialize<ObjectProber.Output>(state.Out)!.Result);
    }

    /* Structs of the assembly (ADR-23) */

    [TestMethod]
    public void StructIsNeverNullAndItsResultIsRead()
    {
        IrField from = new("N.Span", "<From>k__BackingField"), to = new("N.Span", "<To>k__BackingField");
        IrObservation Value(int root, IrField field) => IrObservation.Value(At(root, root >= 0, field), IrType.Int32);
        IrExpr Equal(int a, int b) => IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(a, IrType.Int32), IrExpr.Param(b, IrType.Int32));
        var turned = Rule("Span", "Turn", null, IrExpr.Cond(IrType.Bool, IrExpr.Param(3, IrType.Bool), Equal(0, 1), Equal(0, 2)),
            Value(IrPlace.ResultRoot, from), Value(0, to), Value(0, from), IrObservation.Value(At(1, true), IrType.Bool));
        var inputs = ObjectProber.Candidates(turned.Rule, turned.Image, ["s", "b"]).Select(c => c.Input).ToList();
        Assert.IsGreaterThan(2, inputs.Count);
        Assert.IsTrue(inputs.TrueForAll(i => i.Arguments[0] == "#0"), "No input without the struct.");
        Assert.IsNull(Judge("Span", "Turn", turned, "s", "b").Counterexample);

        var wrong = Rule("Span", "Turn", null, Equal(0, 1), Value(IrPlace.ResultRoot, from), Value(0, from));
        var found = Judge("Span", "Turn", wrong, "s", "b").Counterexample!;
        CollectionAssert.AreEqual(new[] { "s = new", "s.From = 0", "s.To = 1", "b = true" }, found.Args.ToArray());
        StringAssert.Contains(found.Actual, "result.From = 1");
    }

    /* Tuples (ADR-78) */

    [TestMethod]
    public void TupleIsNeverNullAndIsShownWithItsParts() // issue 579
    {
        const string Two = "System.ValueTuple`2<System.Int32,System.Int32>";
        IrObservation Part(int root, int part) => IrObservation.Value(At(root, root >= 0, new IrField(Two, "Item" + part)), IrType.Int32);
        IrExpr Equal(int a, int b) => IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(a, IrType.Int32), IrExpr.Param(b, IrType.Int32));
        var turned = Rule("Pairs", "Turn", null, Equal(0, 1), Part(IrPlace.ResultRoot, 1), Part(0, 2));
        Assert.IsTrue(ObjectProber.Candidates(turned.Rule, turned.Image, ["t"]).All(c => c.Input.Arguments[0] == "#0"), "No input without the tuple.");
        Assert.IsNull(Judge("Pairs", "Turn", turned, "t").Counterexample);

        var found = Judge("Pairs", "Turn", Rule("Pairs", "Turn", null, Equal(0, 1), Part(IrPlace.ResultRoot, 1), Part(0, 1)), "t").Counterexample!;
        CollectionAssert.AreEqual(new[] { "t = new", "t.Item1 = 0", "t.Item2 = 1" }, found.Args.ToArray());
        Assert.AreEqual("(1, 0)", found.Actual);
    }

    [TestMethod]
    public void EveryPartOfATupleReachesTheMethodAndComesBack() // issue 579
    {
        const string Inner = "System.ValueTuple`2<System.Boolean,System.Nullable`1<System.Int32>>", Outer = "System.ValueTuple`3<System.String," + Inner + ",N.Line>";
        IrPlace Rest(int root, int part) => At(root, root >= 0, new IrField(Outer, "Item2"), new IrField(Inner, "Item" + part));
        var (_, image) = Rule("Pairs", "Deep", null, True, IrObservation.Value(Rest(0, 1), IrType.Bool), IrObservation.Value(At(0, true, new IrField(Outer, "Item3"), new IrField("N.Line", "Units")), IrType.Int32));
        var input = new ObjectProber.Input(
        [
            new(Outer, new() { [Outer + "::Item1"] = "#1", [Outer + "::Item2"] = "#2", [Outer + "::Item3"] = "#4" }),
            new("System.String", new() { ["System.String::value"] = "7" }),
            new(Inner, new() { [Inner + "::Item1"] = "true", [Inner + "::Item2"] = "#3" }),
            new("System.Nullable`1<System.Int32>", new() { ["System.Nullable`1<System.Int32>::value"] = "5" }),
            new("N.Line", new() { ["N.Line::Units"] = "9" }),
        ], ["#0"], null, new() { ["7"] = "seven" });
        var output = Run("Pairs", "Deep", image, [input]).Single();
        ObjectProber.Cell Held(string reference) => output.Objects[int.Parse(reference.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)];
        var result = Held(output.Result);
        Assert.AreEqual(Outer, result.Type);
        Assert.AreEqual("seven", output.Texts![Held(result.Fields[Outer + "::Item1"]).Fields["System.String::value"]]);
        var inner = Held(result.Fields[Outer + "::Item2"]);
        Assert.AreEqual("true", inner.Fields[Inner + "::Item1"]);
        Assert.AreEqual("5", Held(inner.Fields[Inner + "::Item2"]).Fields.Values.Single());
        Assert.AreEqual("#4", result.Fields[Outer + "::Item3"], "The same object.");

        var wrong = Rule("Pairs", "Deep", null, IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)), IrObservation.Value(Rest(IrPlace.ResultRoot, 1), IrType.Bool));
        StringAssert.Contains(Judge("Pairs", "Deep", wrong, "t").Counterexample!.Actual, ", (true, ");
    }

    [TestMethod]
    public void EntriesOfAListCanBeTuples() // issue 579
    {
        const string Inner = "System.ValueTuple`2<N.Mode,System.Int64>", Entry = "System.ValueTuple`2<System.Int32," + Inner + ">";
        var first = IrObservation.Value(At(0, false, IrArray.Entry(1), new IrField(Entry, "Item1")), IrType.Int32);
        var inner = IrObservation.Value(At(0, false, IrArray.Entry(1), new IrField(Entry, "Item2"), new IrField(Inner, "Item2")), IrType.Int64);
        var length = IrObservation.Value(At(0, true, IrArray.Length), IrType.Int32);
        var two = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(2));
        var right = Rule("Pairs", "First", two, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(1, IrType.Int32)), length, first, inner);
        Assert.IsTrue(ObjectProber.Candidates(right.Rule, right.Image, ["xs"]).All(c => c.Input.Objects[0].Fields.Values.All(v => v[0] == '#')), "No entry is null.");
        var judged = Judge("Pairs", "First", right, "xs");
        Assert.IsGreaterThan(0, judged.InDomain);
        Assert.IsNull(judged.Counterexample);
        var wrong = Rule("Pairs", "First", two, IrExpr.Binary(IrOp.Ne, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(1, IrType.Int32)), length, first, inner);
        CollectionAssert.Contains(Judge("Pairs", "First", wrong, "xs").Counterexample!.Args.ToArray(), "xs[1].Item2 = new");
    }

    /* Nullable (ADR-20) */

    private static IrField ValueOf(string number) => new($"System.Nullable`1<System.{number}>", "value");

    [TestMethod]
    public void NullableIsTriedWithAndWithoutAValueAndShownAsTheValue()
    {
        IrObservation Value(int root, string number, IrType type) => IrObservation.Value(At(root, root >= 0, ValueOf(number)), type);
        var none = IrExpr.Param(0, IrType.Bool);
        var ensures = IrExpr.Cond(IrType.Bool, none, True, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(1, IrType.Int32)));
        var rule = Rule("Maybe", "OrFive", null, ensures, IrObservation.IsNull(At(0, true)), Value(0, "Int32", IrType.Int32));
        var inputs = ObjectProber.Candidates(rule.Rule, rule.Image, ["a"]).Select(c => c.Input).ToList();
        Assert.IsTrue(inputs.Exists(i => i.Arguments[0] == "null"));
        Assert.IsTrue(inputs.Exists(i => i.Arguments[0] == "#0" && i.Objects[0].Fields.Values.Single() == "0"));
        Assert.IsNull(Judge("Maybe", "OrFive", rule, "a").Counterexample);

        var wrong = Rule("Maybe", "OrFive", null, IrExpr.Unary(IrOp.Not, IrType.Bool, false, none), IrObservation.IsNull(At(0, true)));
        CollectionAssert.AreEqual(new[] { "a = null" }, Judge("Maybe", "OrFive", wrong, "a").Counterexample!.Args.ToArray());

        var returned = Rule("Maybe", "Next", null, IrExpr.Param(0, IrType.Bool), IrObservation.IsNull(At(IrPlace.ResultRoot, false)));
        var found = Judge("Maybe", "Next", returned, "a").Counterexample!;
        CollectionAssert.AreEqual(new[] { "a = 0" }, found.Args.ToArray());
        Assert.AreEqual("1", found.Actual);
    }

    [TestMethod]
    public void FieldAndResultOfNullableKeepTheTypeOfTheEnum()
    {
        var mode = new IrField("N.Maybe", "Mode");
        var (_, image) = Rule("Maybe", "Flip", null, True, IrObservation.IsNull(At(0, false, mode)), IrObservation.Value(At(0, false, mode, ValueOf("Int32")), IrType.Int32));
        ObjectProber.Input Input(string? value) => new([new("N.Maybe", new() { ["N.Maybe::Mode"] = value is null ? "null" : "#1" }), .. value is null ? Array.Empty<ObjectProber.Cell>()
            : [new("System.Nullable`1<System.Int32>", new() { ["System.Nullable`1<System.Int32>::value"] = value })]], ["#0"]);
        var outputs = Run("Maybe", "Flip", image, [Input("0"), Input(null)]);

        string Held(ObjectProber.Output o, string reference) => reference == "null" ? reference : o.Objects[int.Parse(reference.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)].Fields.Values.Single();
        Assert.AreEqual("0", Held(outputs[0], outputs[0].Result), "The old value is returned.");
        Assert.AreEqual("1", Held(outputs[0], outputs[0].Objects[0].Fields["N.Maybe::Mode"]));
        Assert.AreEqual("null", outputs[1].Result);
        Assert.AreEqual("null", outputs[1].Objects[0].Fields["N.Maybe::Mode"]);
    }

    /* Strings (ADR-21) */

    [TestMethod]
    public void StringIsTriedWithTheTextsOfTheCodeAndShownAsText()
    {
        var isNull = IrExpr.Param(0, IrType.Bool);
        var rule = Rule("Note", "Rank", null, IrExpr.Binary(IrOp.Ne, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Int32(2)), IrObservation.IsNull(At(0, true)), IrObservation.Value(At(0, true, IrText.Field), IrType.Int64));
        CollectionAssert.AreEqual(new[] { "text = \"hi\\\"gh\"" }, Judge("Note", "Rank", rule, "text").Counterexample!.Args.ToArray());
        Assert.IsNotNull(Judge("Note", "Rank", Rule("Note", "Rank", null, isNull, IrObservation.IsNull(At(0, true))), "text").Counterexample);

        var named = Rule("Note", "Named", null, IrExpr.Param(0, IrType.Bool), IrObservation.IsNull(At(IrPlace.ResultRoot, false)));
        var found = Judge("Note", "Named", named, "text").Counterexample!;
        StringAssert.StartsWith(found.Actual, "\"");
        Assert.AreEqual("text = " + found.Actual, found.Args[0], "The method returns what it was given.");
    }

    /// <summary>The number a decimal text names is an input to try: no other one shows that a rule about its text is wrong.</summary>
    // issue 574
    [TestMethod]
    public void TheNumberATextNamesIsTried()
    {
        bool Tried(string method, IrExpr? requires = null)
        {
            var (rule, image) = Rule("Written", method, requires, True, IrObservation.Value(At(0, true), IrType.Int64));
            return ObjectProber.Candidates(rule, image, ["n"], code: CodeConstants.Of(Image, Method("Written", method).MetadataToken)).Any(c => c.Input.Arguments[0] == "4294967338");
        }

        Assert.IsTrue(Tried("IsThis"), "a text of the code");
        Assert.IsFalse(Tried("IsNone"), "No number has this text.");
        Assert.IsTrue(Tried("Any", IrExpr.Binary(IrOp.Ne, IrType.Bool, false, IrExpr.Literal("4294967338"), IrExpr.Literal("x"))), "a text of the rule");
        Assert.IsFalse(Tried("Any", IrExpr.Binary(IrOp.Ne, IrType.Bool, false, IrExpr.Literal("04294967338"), IrExpr.Literal("x"))));
    }

    [TestMethod]
    public void TextsReachTheOtherProcessUnchanged()
    {
        var texts = new Dictionary<string, string> { ["1"] = "", ["2"] = "\ud800", ["3"] = "a\udc00\ud800", ["4"] = "\ud83d\ude00\"\0" };
        var input = JsonSerializer.Deserialize<ObjectProber.Input>(JsonSerializer.Serialize(new ObjectProber.Input([], [], null, texts)))!;
        CollectionAssert.AreEqual(texts.ToList(), input.Texts!.ToList(), "Also with a surrogate that stands alone.");
        var output = JsonSerializer.Deserialize<ObjectProber.Output>(JsonSerializer.Serialize(new ObjectProber.Output(true, null, "", [], texts)))!;
        CollectionAssert.AreEqual(texts.ToList(), output.Texts!.ToList());
        Assert.IsNull(JsonSerializer.Deserialize<ObjectProber.Input>(JsonSerializer.Serialize(new ObjectProber.Input([], [])))!.Texts);
    }

    [TestMethod]
    public void JoinedTextsAreTriedWithThePiecesOfTheTextsOfTheRule()
    {
        // Requires(text + "-" + text == "ab-ab"); the texts of the rule alone do not meet it.
        var text = IrJoined.At(At(0, true));
        var twice = IrObservation.Joined(IrJoined.Join(IrJoined.Join(text, IrJoined.Of("-")), text), false);
        var requires = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(1, IrType.Int64), IrExpr.Literal("ab-ab"));
        var rule = Rule("Note", "Rank", requires, IrExpr.Binary(IrOp.Ne, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Int32(1)), IrObservation.IsNull(At(0, true)), twice);
        CollectionAssert.AreEqual(new[] { "text = \"ab\"" }, Judge("Note", "Rank", rule, "text").Counterexample!.Args.ToArray());
    }

    [TestMethod]
    public void TextsAreAsLongAsTheCodeSaysAndMadeOfItsCharacters()
    {
        var length = IrExpr.Binary(IrOp.BitAnd, IrType.Int32, false, IrExpr.Param(1, IrType.Int32), IrExpr.Int32(IrText.LengthMask));
        var five = IrExpr.Cond(IrType.Bool, IrExpr.Result(IrType.Bool), IrExpr.Binary(IrOp.Eq, IrType.Bool, false, length, IrExpr.Int32(5)), True);
        var rule = Rule("Note", "IsCode", null, five, IrObservation.IsNull(At(0, true)), IrObservation.Value(At(0, true, IrText.Length), IrType.Int32));
        var candidates = ObjectProber.Candidates(rule.Rule, rule.Image, ["text"], code: [5, 'P', 0]);
        var found = ObjectProber.Judge(rule.Rule, ["text"], [], null, candidates, Run("Note", "IsCode", rule.Image, candidates.Select(c => c.Input))).Counterexample!;
        CollectionAssert.AreEqual(new[] { "text = \"PPPPPP\"" }, found.Args.ToArray());
        // Where nobody asks for a length, no such text is tried.
        var plain = Rule("Note", "Rank", null, True, IrObservation.IsNull(At(0, true)), IrObservation.Value(At(0, true, IrText.Field), IrType.Int64));
        Assert.IsTrue(ObjectProber.Candidates(plain.Rule, plain.Image, ["text"]).All(c => c.Input.Texts!.Values.All(t => t is "" or "a" or "b" or "hi\"gh")));
    }

    /// <summary>A rule about a text of at most 255 characters, with the numbers that its code names.</summary>
    private static ((IrRule Rule, ProgramImage Image) Rule, IReadOnlyList<ObjectProber.Candidate> Candidates) IsName()
    {
        var rule = Rule("Note", "IsName", null, IrExpr.Binary(IrOp.Or, IrType.Bool, false, IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Result(IrType.Bool)), IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool))),
            IrObservation.IsNull(At(0, true)), IrObservation.Value(At(0, true, IrText.Length), IrType.Int32));
        return (rule, ObjectProber.Candidates(rule.Rule, rule.Image, ["text", "max"], code: [255, 3, '.', '-', 0]));
    }

    // issue 466
    [TestMethod]
    public void AnInputCarriesOnlyTheTextsItUses()
    {
        static void Check(IEnumerable<ObjectProber.Candidate> candidates, Func<ObjectProber.Cell, IEnumerable<string>> numbers)
        {
            var some = 0;
            foreach (var input in candidates.Select(c => c.Input))
            {
                var named = input.Objects.SelectMany(numbers).Distinct().Order(StringComparer.Ordinal).ToArray();
                CollectionAssert.AreEqual(named, input.Texts!.Keys.Order(StringComparer.Ordinal).ToArray(), JsonSerializer.Serialize(input));
                some += named.Length;
            }

            Assert.AreNotEqual(0, some);
        }

        Check(IsName().Candidates, c => c.Type == "System.String" ? [c.Fields["System.String::value"]] : []);

        var closed = new IrField("N.Desk", "Closed");
        var set = Rule("Desk", "Opens", null, True, IrObservation.IsNull(At(0, true, closed)), IrObservation.Asked(At(0, true, closed), IrKey.At(At(1, true), true), IrType.Bool));
        Check(ObjectProber.Candidates(set.Rule, set.Image, ["this", "name"]), c => c.Type == "System.String" ? [c.Fields["System.String::value"]] : c.Type == closed + "{}" ? c.Fields.Keys : []);
    }

    // issue 466
    [TestMethod]
    public void NoInputWithTextsIsTriedTwiceAlsoIfTheCodeAddsNumbers()
    {
        var inputs = IsName().Candidates.Select(c => JsonSerializer.Serialize(new { c.Input.Objects, c.Input.Arguments })).ToList();
        Assert.IsGreaterThan(4096, inputs.Count, "The code adds inputs.");
        Assert.HasCount(inputs.Count, inputs.Distinct().ToList());
    }

    // issue 466
    [TestMethod]
    public async Task TheSearchOfALongTextEndsWithTheMemoryOfTheChild()
    {
        var (rule, candidates) = IsName();
        var directory = Directory.CreateTempSubdirectory("selvage-tests-").FullName;
        try
        {
            var dll = Path.Combine(directory, "ProbeObjects.dll");
            await File.WriteAllBytesAsync(dll, Image);
            var (outputs, error, _) = await ObjectProber.ExecuteAsync(dll, Method("Note", "IsName").MetadataToken, rule.Image, candidates, directory, TimeSpan.FromMinutes(5), CancellationToken.None);
            Assert.IsNull(error);
            Assert.HasCount(candidates.Count, outputs!);
            Assert.IsTrue(outputs!.All(o => o.Built));
            Assert.IsNull(ObjectProber.Judge(rule.Rule, ["text", "max"], [], null, candidates, outputs!).Counterexample);
            CollectionAssert.AreEquivalent(new[] { "true", "false" }, outputs!.Select(o => o.Result).Distinct().ToArray());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void FieldOfTypeObjectIsTriedWithAnObjectAndWithNull()
    {
        var gate = new IrField("N.Door", "Gate");
        var rule = Rule("Door", "Enter", null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Int32(1)), IrObservation.IsNull(At(0, true, gate)));
        CollectionAssert.Contains(Judge("Door", "Enter", rule, "this").Counterexample!.Args.ToArray(), "this.Gate = null");
        var there = Rule("Door", "Enter", null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Int32(0)), IrObservation.IsNull(At(0, true, gate)));
        CollectionAssert.Contains(Judge("Door", "Enter", there, "this").Counterexample!.Args.ToArray(), "this.Gate = new");
    }

    // issue 467
    /// <summary>The model has no numbers for these keys, so the input says only that there is an object. It has to be one that the field can hold.</summary>
    [TestMethod]
    [DataRow("ByGuid")]
    [DataRow("ByName")]
    [DataRow("Names")]
    [DataRow("Ids")]
    [DataRow("ByDay")]
    public void SetOrDictionaryWhoseKeysHaveNoNumberIsTriedEmptyAndWithNull(string name)
    {
        var field = new IrField("N.Store", name);
        IrExpr Is(bool there) => IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Bool), there ? IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)) : IrExpr.Param(0, IrType.Bool));
        var right = Rule("Store", "Has" + name, null, Is(true), IrObservation.IsNull(At(0, true, field)));
        Assert.IsEmpty(right.Image.Keyed, "Neighbouring case: a type with contents has its own test.");
        var inputs = ObjectProber.Candidates(right.Rule, right.Image, ["this"]).Select(c => c.Input).ToList();
        var outputs = Run("Store", "Has" + name, right.Image, inputs);

        Assert.HasCount(inputs.Count, outputs);
        CollectionAssert.AreEquivalent(new[] { "true", "false" }, outputs.Select(o => o.Result).ToArray());
        Assert.IsTrue(outputs.TrueForAll(o => o.Built && o.Threw is null));
        Assert.IsTrue(outputs.Zip(inputs).All(o => o.First.Objects.Count == o.Second.Objects.Count), "The set in the field is the object of the input, not a second one.");
        Assert.IsNull(Judge("Store", "Has" + name, right, "this").Counterexample);

        var wrong = Judge("Store", "Has" + name, Rule("Store", "Has" + name, null, Is(false), IrObservation.IsNull(At(0, true, field))), "this").Counterexample!;
        Assert.IsTrue(wrong.Args.Any(a => a.StartsWith("this." + name + " = ", StringComparison.Ordinal)), string.Join(", ", wrong.Args));
    }

    // issue 467
    [TestMethod]
    public void DictionaryWhoseKeysAreNumbersKeepsItsContents()
    {
        var counts = new IrField("N.Store", "Counts");
        var (rule, image) = Rule("Store", "HasCounts", null, True, IrObservation.IsNull(At(0, true, counts)));
        var inputs = ObjectProber.Candidates(rule, image, ["this"]).Select(c => c.Input).ToList();
        Assert.IsTrue(inputs.Exists(i => i.Objects.Exists(o => o.Type == counts + "{}" && o.Fields.Count > 1)));
        Assert.HasCount(inputs.Count, Run("Store", "HasCounts", image, inputs));
    }

    private static string Keyed(Type type) => type.Namespace + "." + type.Name + "<" + string.Join(",", type.GetGenericArguments().Select(a => a.FullName)) + ">";

    [TestMethod]
    public void SetInAFieldThatOnlyTheRuleAsksIsFilled() // issue 117
    {
        var closed = new IrField("N.Desk", "Closed");
        var rule = Rule("Desk", "Opens", IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)), IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(1, IrType.Bool)),
            IrObservation.IsNull(At(0, true, closed)), IrObservation.Asked(At(0, true, closed), IrKey.At(At(1, true), true), IrType.Bool));
        Assert.AreEqual("System.Collections.Generic.HashSet`1<System.String>", rule.Image.Keyed.Values.Single());
        var violated = Judge("Desk", "Opens", rule, "this", "name").Counterexample!;
        StringAssert.StartsWith(string.Join(", ", violated.Args), "this = new, this.Closed = {\"");
        StringAssert.Contains(string.Join(", ", violated.Args), ", name = \"");
    }

    [TestMethod]
    public void DictionaryIsTriedWithTheKeysOfTheInputsAndWithNone() // issue 117
    {
        var slot = Slot(typeof(IReadOnlyDictionary<int, long>));
        Assert.IsTrue(slot.IsKeyed);
        IrObservation Asked(IrType type) => IrObservation.Asked(At(0, true), IrKey.At(At(1, true), false), type);
        IrExpr Is(IrExpr value) => IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int64), value);
        var there = IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(2, IrType.Bool));
        var right = Rule("Desk", "Price", there, IrExpr.Cond(IrType.Bool, IrExpr.Param(0, IrType.Bool), Is(IrExpr.Param(1, IrType.Int64)), Is(IrExpr.Int64(-1))), Asked(IrType.Bool), Asked(IrType.Int64), IrObservation.IsNull(At(0, true)));
        Assert.IsNull(Judge("Desk", "Price", right, "prices", "key").Counterexample);
        var missing = Rule("Desk", "Price", there, IrExpr.Cond(IrType.Bool, IrExpr.Param(0, IrType.Bool), Is(IrExpr.Param(1, IrType.Int64)), Is(IrExpr.Int64(0))), Asked(IrType.Bool), Asked(IrType.Int64), IrObservation.IsNull(At(0, true)));
        var violated = Judge("Desk", "Price", missing, "prices", "key").Counterexample!;
        StringAssert.StartsWith(violated.Args[0], "prices = {");
        Assert.AreEqual("-1", violated.Actual);
        var choices = ObjectProber.Candidates(right.Rule, right.Image, ["prices", "key"]).Select(c => c.Input.Objects.Single(o => o.Type.Contains("Dictionary", StringComparison.Ordinal)).Fields.Count).Distinct().ToList();
        CollectionAssert.IsSubsetOf(new[] { 0, 1 }, choices);
        Assert.IsLessThanOrEqualTo(6, choices.Max());
    }

    [TestMethod]
    public void QuestionToAListIsAnsweredByItsEntries() // issue 117
    {
        var asked = IrObservation.Asked(At(0, true), IrKey.At(At(1, true), false), IrType.Bool);
        var there = IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(1, IrType.Bool));
        var same = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Bool), IrExpr.Param(0, IrType.Bool));
        Assert.IsNull(Judge("Desk", "Has", Rule("Desk", "Has", there, same, asked, IrObservation.IsNull(At(0, true))), "list", "key").Counterexample);
        var wrong = Judge("Desk", "Has", Rule("Desk", "Has", there, IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)), asked, IrObservation.IsNull(At(0, true))), "list", "key").Counterexample!;
        StringAssert.StartsWith(wrong.Args[0], "list = new[");
        Assert.AreEqual("true", wrong.Actual);
    }

    [TestMethod]
    public void FieldWithAStringIsFilledAndReadByItsText()
    {
        var text = new IrField("N.Note", "Text");
        var set = Rule("Note", "Set", null, IrExpr.Param(0, IrType.Bool), IrObservation.IsNull(At(0, false, text)));
        StringAssert.StartsWith(string.Join(", ", Judge("Note", "Set", set, "this", "text").Counterexample!.Args), "this = new, this.Text = ");
        var mark = Rule("Note", "Mark", null, IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)), IrObservation.IsNull(At(0, true, text)), IrObservation.Value(At(0, false, text, IrText.Field), IrType.Int64));
        Assert.AreEqual("void, afterwards this.Text = \"done\"", Judge("Note", "Mark", mark, "this").Counterexample!.Actual);
    }
}
