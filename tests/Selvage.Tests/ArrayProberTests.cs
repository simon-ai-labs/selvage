namespace Selvage.Tests;

/// <summary>The search for counterexamples of rules about the length and the entries of arrays (ADR-29): new ones, arrays in fields and the kinds of entry a parameter can have.</summary>
[TestClass]
public sealed class ArrayProberTests
{
    private const string Source = """
        public sealed class Row { public int[] Items; public string[] Names; public Row[] Rows; public int Value; }
        public static class T
        {
            public static int[] Swapped(int a, int b) => new[] { b, a };
            public static string[] Named(string a) => new[] { a, "end" };
            public static Row[] Two(Row a) => new[] { a, new Row() };
            public static int NoMemory(int[] a) => throw new System.OutOfMemoryException();
            public static int First(Row x) => x.Items[0];
            public static bool IsNamed(Row x) => x.Names[0] == "abc";
            public static int Deep(Row x) => x.Rows[0].Value;
            public static uint Large(uint[] a) => a[0];
            public static byte Small(byte[] a) => a[0];
            public static bool Flag(bool[] a) => a[0];
            public static bool Yes(int[] a, int k, Row x) => true;
        }
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("ProbeArrays", Source);
    private static readonly Assembly Loaded = Assembly.Load(Image);
    private static readonly IrField Items = new("Row", "Items"), Names = new("Row", "Names"), Rows = new("Row", "Rows"), Value = new("Row", "Value");

    private static IrSlot Slot(Type type) => type.IsArray ? IrSlot.Array(Slot(type.GetElementType()!)) : type == typeof(bool) ? IrSlot.Of(IrType.Bool)
        : type.IsPrimitive ? IrSlot.Of(Enum.Parse<IrNumber>(type.Name)) : IrSlot.Class(type.FullName!);

    private static IrExpr Is(IrOp op, IrExpr left, IrExpr right) => IrExpr.Binary(op, IrType.Bool, false, left, right);

    private static IrObservation Read(int root, IrType type, params IrField[] steps) => IrObservation.Value(new IrPlace(root, steps, root >= 0), type);

    private static (IReadOnlyList<ObjectProber.Candidate> Inputs, Selvage.Evidence.Counterexample? Found) Search(string name, IrExpr? requires, IrExpr ensures, params IrObservation[] observed)
    {
        var method = Loaded.GetType("T")!.GetMethod(name)!;
        var names = method.GetParameters().Select(p => p.Name!).ToList();
        var rule = new IrRule("R", new IrTarget("ProbeArrays", "T", name, false, method.GetParameters().Select(p => Slot(p.ParameterType)).ToList(), Slot(method.ReturnType)), requires, ensures, observed);
        var program = ProgramExtractor.Extract(Image, method.MetadataToken, observed.Concat(observed.SelectMany(o => o.Entries)).SelectMany(o => o.Places).SelectMany(p => p.Fields).Distinct().Select(f => new FieldName(f.DeclaringType, f.Name)), texts: IrText.Number);
        Expect.Accepted(program.Unsupported);
        var inputs = ObjectProber.Candidates(rule, program.Image!, names);
        var writer = new StringWriter { NewLine = "\n" };
        string[] lines = [JsonSerializer.Serialize(program.Image!.Fields.Where(f => f.Kind.Shape != ProgramShape.Other).Select(f => f.Name)), .. inputs.Select(i => JsonSerializer.Serialize(i.Input))];
        Assert.IsTrue(ObjectProber.RunChild(Loaded, method.MetadataToken, lines, writer, _ => false));
        var outputs = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<ObjectProber.Output>(l)!).ToList();
        return (inputs, ObjectProber.Judge(rule, names, [], null, inputs, outputs).Counterexample);
    }

    // issue 294
    [TestMethod]
    public void ProbeMemoryExhaustionIsInconclusiveForObjectsToo()
        => Assert.IsNull(Search("NoMemory", null, IrExpr.Bool(true)).Found);

    [TestMethod]
    public void ANewArrayIsReportedWithTheEntriesTheContractReads()
    {
        var first = Read(IrPlace.ResultRoot, IrType.Int32, IrArray.Entry(0));
        var length = Read(IrPlace.ResultRoot, IrType.Int32, IrArray.Length);
        var found = Search("Swapped", null, Is(IrOp.Eq, IrExpr.Param(0, IrType.Int32), IrExpr.Param(2, IrType.Int32)), first, length, IrObservation.Value(new IrPlace(0, [], true), IrType.Int32)).Found!;
        CollectionAssert.AreEqual(new[] { "a = 0", "b = 1" }, found.Args.ToArray());
        Assert.AreEqual("[1, 0]", found.Actual);

        Assert.IsNull(Search("Swapped", null, Is(IrOp.Eq, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(2)), length).Found);
        Assert.IsNotNull(Search("Swapped", null, Is(IrOp.Eq, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(0)), Read(IrPlace.ResultRoot, IrType.Int32, IrArray.Entry(2))).Found, "There is no third entry.");
    }

    [TestMethod]
    public void AnEntryThatIsATextOrAnObjectIsReported()
    {
        var text = Read(IrPlace.ResultRoot, IrType.Int64, IrArray.Entry(1), IrText.Field);
        Assert.AreEqual("[\"end\", \"end\"]", Search("Named", null, Is(IrOp.Ne, IrExpr.Param(0, IrType.Int64), IrExpr.Literal("end")), text).Found!.Actual);

        var same = IrObservation.Same(new IrPlace(IrPlace.ResultRoot, [IrArray.Entry(0)], false), new IrPlace(0, [], true));
        Assert.IsNull(Search("Two", null, IrExpr.Param(0, IrType.Bool), same).Found);
        var missing = IrObservation.IsNull(new IrPlace(IrPlace.ResultRoot, [IrArray.Entry(1)], false));
        // The entry 0 is the argument, and the first input that is tried has an object there.
        var found = Search("Two", null, IrExpr.Param(0, IrType.Bool), missing).Found!;
        Assert.AreEqual("a = new", found.Args[0]);
        Assert.AreEqual("[Row, Row]", found.Actual);
    }

    // issue 567
    [TestMethod]
    public void AConditionForEntriesGivesItsConstantsAndTheObjectsItReads()
    {
        // Spec.Requires(a != null && a.All(e => e > 1000)); Spec.Ensures((bool r) => a.All(e => e > 1001));
        IrPlace there = new(0, [], true), entry = new(0, [], false);
        IrObservation Every(IrExpr condition, params IrObservation[] read) => IrObservation.Items(there, there, [IrObservation.Value(entry, IrType.Int32), .. read], condition);
        IrExpr Above(int limit) => Is(IrOp.Gt, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(limit));
        IrExpr And(IrExpr left, IrExpr right) => IrExpr.Binary(IrOp.And, IrType.Bool, false, left, right);
        var given = IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool));
        var found = Search("Yes", And(given, IrExpr.Param(1, IrType.Bool)), IrExpr.Param(2, IrType.Bool), IrObservation.IsNull(there), Every(Above(1000)), Every(Above(1001))).Found!;
        StringAssert.Contains(string.Join(", ", found.Args), "a[0] = 1001");

        // Spec.Requires(x != null && a.All(e => e > k)); Spec.Ensures((bool r) => a.All(e => e > x.Value));
        IrExpr Over(int read) => Is(IrOp.Gt, IrExpr.Param(0, IrType.Int32), IrExpr.Param(read, IrType.Int32));
        found = Search("Yes", And(given, IrExpr.Param(1, IrType.Bool)), IrExpr.Param(2, IrType.Bool), IrObservation.IsNull(new IrPlace(2, [], true)),
            Every(Over(1), Read(IrObservation.CallRoot + 1, IrType.Int32)), Every(Over(1), Read(IrObservation.CallRoot + 2, IrType.Int32, Value))).Found!;
        StringAssert.Contains(string.Join(", ", found.Args), "x.Value = ");
    }

    [TestMethod]
    public void AnArrayInAFieldIsFilled()
    {
        var length = Read(0, IrType.Int32, Items, IrArray.Length);
        var entry = Read(0, IrType.Int32, Items, IrArray.Entry(1));
        var there = IrObservation.IsNull(new IrPlace(0, [], true));
        var filled = IrObservation.IsNull(new IrPlace(0, [Items], true));
        IrExpr No(int index) => IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(index, IrType.Bool));
        var requires = IrExpr.Binary(IrOp.And, IrType.Bool, false, No(0), IrExpr.Binary(IrOp.And, IrType.Bool, false, No(1), Is(IrOp.Gt, IrExpr.Param(2, IrType.Int32), IrExpr.Int32(1))));
        var (inputs, found) = Search("First", requires, Is(IrOp.Eq, IrExpr.Param(3, IrType.Int32), IrExpr.Result(IrType.Int32)), there, filled, length, entry);
        StringAssert.StartsWith(string.Join(", ", found!.Args), "x = new, x.Items = new[");
        StringAssert.Contains(string.Join(", ", found.Args), "x.Items[1] = ");
        Assert.IsTrue(inputs.All(i => i.Input.Objects.Exists(o => o.Type == "Row::Items[]" && o.Fields.Count > 1)));
    }

    [TestMethod]
    public void TextsAndObjectsInAnArrayInAField()
    {
        var name = IrObservation.IsNull(new IrPlace(0, [Names, IrArray.Entry(0)], true));
        var found = Search("IsNamed", IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Param(0, IrType.Bool)), IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Result(IrType.Bool)), name).Found!;
        StringAssert.Contains(string.Join(", ", found.Args), "x.Names[0] = \"abc\"");

        var value = Read(0, IrType.Int32, Rows, IrArray.Entry(0), Value);
        found = Search("Deep", Is(IrOp.Lt, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(100)), Is(IrOp.Lt, IrExpr.Result(IrType.Int32), IrExpr.Int32(3)), value).Found!;
        StringAssert.Contains(string.Join(", ", found.Args), "x.Rows[0].Value = 3");
    }

    [TestMethod]
    public void EntriesHaveTheTypeOfTheParameter()
    {
        var entry = Read(0, IrType.UInt32, IrArray.Entry(0));
        var large = Search("Large", Is(IrOp.Ge, IrExpr.Param(0, IrType.UInt32), IrExpr.Const(IrType.UInt32, "0")), Is(IrOp.Lt, IrExpr.Result(IrType.UInt32), IrExpr.Const(IrType.UInt32, "3000000000")), entry).Found!;
        StringAssert.Contains(string.Join(", ", large.Args), "a[0] = 3000000000");
        entry = Read(0, IrType.Int32, IrArray.Entry(0));
        var small = Search("Small", Is(IrOp.Ge, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(0)), Is(IrOp.Lt, IrExpr.Result(IrType.Int32), IrExpr.Int32(200)), entry).Found!;
        StringAssert.Contains(string.Join(", ", small.Args), "a[0] = 2");
        var flag = Read(0, IrType.Bool, IrArray.Entry(0));
        Assert.IsNotNull(Search("Flag", IrExpr.Param(0, IrType.Bool), IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Result(IrType.Bool)), flag).Found);
    }
}
