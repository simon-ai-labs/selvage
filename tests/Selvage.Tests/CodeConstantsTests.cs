namespace Selvage.Tests;

/// <summary>The search for counterexamples tries the numbers a method is written with, because a special case in the code hangs on one of them.</summary>
[TestClass]
public sealed class CodeConstantsTests
{
    private static readonly byte[] Image = TestAssemblies.Compile("Constants", """
        public interface I { int Run(int a); }
        public static class T
        {
            public static long Direct(int a, long b) => a == 7777777 ? b - 5L : b == 123456789012L ? 1 : -9;
            public static int Calls(int a) => Helper(a) + System.Math.Abs(a);
            private static int Helper(int a) => a > 4242 ? Calls(a - 1) : 0;
            public static int Cases(int a) { switch (a) { case 500: return 11; case 501: return 12; case 502: return 13; case 503: return 14; case 504: return 15; default: return 0; } }
            public static int FromZero(int a) { switch (a) { case 0: return 31; case 1: return 32; case 2: return 33; case 3: return 34; default: return 0; } }
            public static int Abstract(I i, int a) => i.Run(a);
            public static bool Texts(string a) => a == "4294967338" || a == "-77" || a == "042" || a == "order";
        }
        """);

    private static long[] Of(string method)
        => CodeConstants.Of(Image, Assembly.Load(Image).GetType("T")!.GetMethod(method)!.MetadataToken).ToArray();

    // issue 574
    [TestMethod]
    public void ATextThatIsANumberCountsAsThisNumberAndNoOtherTextDoes()
    {
        CollectionAssert.IsSubsetOf(new[] { 4_294_967_338L, -77L }, Of("Texts"));
        CollectionAssert.DoesNotContain(Of("Texts"), 42L);
    }

    // issue 574
    [TestMethod]
    public void TextWhoseTokenNamesNoneSaysNothing()
    {
        var method = Assembly.Load(Image).GetType("T")!.GetMethod("Texts")!.MetadataToken;
        CollectionAssert.DoesNotContain(CodeConstants.Of(TestAssemblies.WithToken(Image, method, ProgramOp.Ldstr, _ => 0x70FFFFFF), method).ToArray(), 4_294_967_338L);
    }

    [TestMethod]
    public void IntegersOfBothWidthsAreFound()
        => CollectionAssert.IsSubsetOf(new[] { 7_777_777L, 5L, 123_456_789_012L, 1L, -9L }, Of("Direct"));

    [TestMethod]
    public void MethodsOfTheAssemblyAreFollowedOnceAndOthersNotAtAll()
        => CollectionAssert.AreEquivalent(new[] { 4242L, 1L, 0L }, Of("Calls"));

    [TestMethod]
    public void CasesOfASwitchCountFromItsSmallestLabel()
    {
        CollectionAssert.IsSubsetOf(new[] { 500L, 501L, 502L, 503L, 504L }, Of("Cases"));
        CollectionAssert.IsSubsetOf(new[] { 0L, 1L, 2L, 3L }, Of("FromZero"));
    }

    /// <summary>Any four bytes can stand behind the opcode; the extraction says so, and the search does not end there.</summary>
    [TestMethod]
    [DataRow(0x7A000004, DisplayName = "a table that metadata does not have")]
    [DataRow(0x70000001, DisplayName = "a string")]
    [DataRow(0x06000000, DisplayName = "row 0")]
    [DataRow(0x0600FFFF, DisplayName = "a method that is not there")]
    public void CallOfSomethingThatIsNoMethodIsNotFollowed(int token)
    {
        var method = Assembly.Load(Image).GetType("T")!.GetMethod("Cases")!.MetadataToken;
        var calls = Assembly.Load(Image).GetType("T")!.GetMethod("Calls")!.MetadataToken;
        CollectionAssert.IsSubsetOf(new[] { 500L }, CodeConstants.Of(TestAssemblies.WithToken(Image, calls, ProgramOp.Call, _ => method), calls).ToArray(), "Neighbouring case, a method that is there.");
        Assert.IsEmpty(CodeConstants.Of(TestAssemblies.WithToken(Image, calls, ProgramOp.Call, _ => token), calls));
    }

    [TestMethod]
    public void MethodWithoutABodyHasNoConstants() => Assert.IsEmpty(Of("Abstract"));

    [TestMethod]
    public void ConstantsOfTheCodeTakeNoPlaceFromTheOtherInputs()
    {
        var rule = new IrRule("R01", new IrTarget("Constants", "T", "M", [IrType.Int32, IrType.Int32, IrType.Int32], IrType.Int32), null, IrExpr.Bool(true));
        static string[] Lines(IEnumerable<IReadOnlyList<string>> inputs) => inputs.Select(i => string.Join(' ', i)).ToArray();

        var before = Lines(Prober.Candidates(rule, []));
        var extended = Lines(Prober.Candidates(rule, [], code: [429L, 500L, 1000L]));

        CollectionAssert.AreEqual(before, extended.Take(before.Length).ToArray(), "They come first and in the same order.");
        Assert.IsGreaterThan(before.Length, extended.Length);
        Assert.IsLessThanOrEqualTo(2 * 4096, extended.Length);
        CollectionAssert.AllItemsAreUnique(extended);
    }

    [TestMethod]
    public void ConstantsOfTheCodeAreTriedWithTheirNeighbours()
    {
        var rule = new IrRule("R01", new IrTarget("Constants", "T", "M", [IrType.Int32, IrType.Bool], IrType.Int32), null, IrExpr.Bool(true));

        var tried = Prober.Candidates(rule, [], code: [7_777_777L, 10_000_000_000L]).Select(c => c[0]).ToHashSet();

        CollectionAssert.IsSubsetOf(new[] { "7777776", "7777777", "7777778" }, tried.ToArray());
        Assert.DoesNotContain("10000000000", tried, "The value does not fit the parameter.");
        Assert.DoesNotContain(c => c[0] == "7777777", Prober.Candidates(rule, []));
    }
}
