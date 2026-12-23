using Microsoft.CodeAnalysis;
using Selvage.Frontend.Binding;
using Selvage.Frontend.Emit;
using Selvage.Frontend.Ir;

namespace Selvage.Frontend.Tests;

/// <summary>Enums in rules: an integer of the underlying type with its own name in the signature.</summary>
[TestClass]
public sealed class EnumTests
{
    private const string Types = """
        using Selvage;
        namespace N
        {
            public enum Color { Red, Green = 5, Low = -2 }
            public enum Wide : long { Zero, Far = 10000000000 }
            public enum Small : byte { A }
            public class Outer { public enum Inner { One = 1 } }
        """;

    private static BindingResult Bind(string member) => ContractBinder.Bind(TestSources.Compile(Types + "public static class T { " + member + " } }"));

    private static IrRule Single(string member)
    {
        var result = Bind(member);
        Assert.IsEmpty(result.Diagnostics, string.Join("\n", result.Diagnostics));
        return result.Rules.Single().Rule;
    }

    [TestMethod]
    public void EnumIsItsUnderlyingIntegerAndKeepsItsNameInTheSignature()
    {
        var rule = Single("[Verify] public static Color M(Wide w, Outer.Inner i, bool b) { Spec.Ensures((Color r) => r == Color.Red); return Color.Red; }");

        CollectionAssert.AreEqual(new[] { IrType.Int64, IrType.Int32, IrType.Bool }, rule.Target.Parameters.ToArray());
        Assert.AreEqual(IrType.Int32, rule.Target.Returns);
        Assert.AreEqual("N.Color N.T::M(N.Wide,N.Outer/Inner,System.Boolean)", rule.Target.Signature);
    }

    [TestMethod]
    [DataRow("(int r) => r == (int)c", "(Selvage.Expr.param 0 Selvage.Ty.int32)", DisplayName = "enum to int: the same value")]
    [DataRow("(int r) => c == (Color)r", "(Selvage.Expr.result Selvage.Ty.int32)", DisplayName = "int to enum: the same value")]
    [DataRow("(int r) => c != Color.Low", "(Selvage.Expr.const (Selvage.Val.int32 (-2)))", DisplayName = "negative member")]
    [DataRow("(int r) => c >= Color.Green", "(Selvage.Expr.const (Selvage.Val.int32 5))", DisplayName = "order of the values")]
    [DataRow("(int r) => c == 0", "(Selvage.Expr.const (Selvage.Val.int32 0))", DisplayName = "literal zero")]
    [DataRow("(int r) => (long)c >= -2L", "(Selvage.Expr.widen", DisplayName = "enum to long: widened like int")]
    public void ConversionsAndConstantsOfEnumsAreBound(string ensures, string expected)
        => StringAssert.Contains(LeanEmitter.Contract(Single("[Verify] public static int M(Color c) { Spec.Ensures(" + ensures + "); return (int)c; }")), expected);

    [TestMethod]
    public void MemberOfAnEnumOverLongKeepsItsWidth()
        => StringAssert.Contains(LeanEmitter.Contract(Single("[Verify] public static bool M(Wide w) { Spec.Ensures((bool r) => r == (w == Wide.Far)); return w == Wide.Far; }")),
            "(Selvage.Expr.const (Selvage.Val.int64 10000000000))");

    [TestMethod]
    [DataRow("public static bool M(Small s) { Spec.Ensures((bool r) => r); return true; }", "parameter type N.Small is an enum over byte; only enums over int and long are in the profile")]
    [DataRow("public static Small M(int a) { Spec.Ensures((Small r) => r == Small.A); return Small.A; }", "return type N.Small is an enum over byte; only enums over int and long are in the profile")]
    [DataRow("public static bool M(System.DayOfWeek d) { Spec.Ensures((bool r) => r); return true; }", "parameter type System.DayOfWeek is an enum of .NET itself; only enums of the same assembly and of the DLLs delivered with it are in the profile")]
    [DataRow("public static bool M(decimal d) { Spec.Ensures((bool r) => r); return true; }", "parameter type decimal is outside the profile (bool, int, long, enum)")]
    public void OtherTypesAreRefusedWithTheirReason(string member, string reason)
    {
        var result = Bind("[Verify] " + member);
        Assert.IsEmpty(result.Rules);
        var refused = result.Diagnostics.Single(d => d.Id == "SEL1009");
        StringAssert.Contains(refused.GetMessage(), reason);
    }

    /// <summary>An enum that another project declares, as the compiler sees it: a reference to that DLL.</summary>
    private static BindingResult BindWithDomain(string member)
    {
        const string domain = "namespace D { public enum Outcome { Ok, Missing = 5 } public enum Small : byte { A } public class Order { public enum Kind : long { Big = 10000000000 } } }";
        var reference = TestSources.Compile(domain).WithAssemblyName("Domain").ToMetadataReference();
        return ContractBinder.Bind(TestSources.Compile(Types + member + " }", references: reference));
    }

    [TestMethod]
    public void EnumOfAReferencedProjectIsBoundLikeAnOwnOne()
    {
        var result = BindWithDomain("public static class T { [Verify] public static D.Outcome M(D.Order.Kind k) { Spec.Ensures((D.Outcome r) => r == D.Outcome.Missing && k != D.Order.Kind.Big); return D.Outcome.Missing; } }");

        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        var rule = result.Rules.Single().Rule;
        Assert.AreEqual("D.Outcome N.T::M(D.Order/Kind)", rule.Target.Signature);
        StringAssert.Contains(LeanEmitter.Contract(rule), "(Selvage.Expr.const (Selvage.Val.int32 5))");
        StringAssert.Contains(LeanEmitter.Contract(rule), "(Selvage.Expr.const (Selvage.Val.int64 10000000000))");
    }

    [TestMethod]
    public void FieldWithAnEnumOfAReferencedProjectCanBeRead()
    {
        var result = BindWithDomain("public class T { private D.Outcome _last; [Verify] public void M(D.Outcome o) { Spec.Ensures(() => _last == o); _last = o; } }");

        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        Assert.HasCount(1, result.Rules);
    }

    [TestMethod]
    public void EnumOverByteOfAReferencedProjectStaysOutside()
    {
        var refused = BindWithDomain("public static class T { [Verify] public static bool M(D.Small s) { Spec.Ensures((bool r) => r); return true; } }").Diagnostics.Single();

        Assert.AreEqual("SEL1009", refused.Id);
        StringAssert.Contains(refused.GetMessage(), "parameter type D.Small is an enum over byte");
    }

    [TestMethod]
    public void MembersOfAnEnumAreThoseTheCompilerSaw()
    {
        var compilation = TestSources.Compile(Types + "public static class T { public static Color M(Color c) => c; } }");
        var trace = SourceTrace.For(TestSources.Method(compilation, "N.T", "M"), compilation)!;

        CollectionAssert.AreEquivalent(new Dictionary<string, long> { ["Red"] = 0, ["Green"] = 5, ["Low"] = -2 }, trace.EnumMembers("N.Color")!.ToDictionary());
        CollectionAssert.AreEquivalent(new Dictionary<string, long> { ["One"] = 1 }, trace.EnumMembers("N.Outer/Inner")!.ToDictionary());
        Assert.IsNull(trace.EnumMembers("N.Outer"), "A class has no members of this kind.");
        Assert.IsNull(trace.EnumMembers("N.Missing"));
    }

    [TestMethod]
    public void CounterexampleNamesTheMemberOrSaysThatThereIsNone()
    {
        var compilation = TestSources.Compile(Types + "public static class T { public static Color M(Color c, int n) { Spec.Ensures((Color r) => r == c); return Color.Red; } } }");
        var trace = SourceTrace.For(TestSources.Method(compilation, "N.T", "M"), compilation)!;

        Assert.AreEqual("Green (5)", trace.DisplayArgument(0, "5"));
        Assert.AreEqual("Low (-2)", trace.DisplayArgument(0, "-2"));
        Assert.AreEqual("7 (no name in Color)", trace.DisplayArgument(0, "7"));
        Assert.AreEqual("7", trace.DisplayArgument(1, "7"), "An integer stays as it is.");
        Assert.AreEqual("8", trace.DisplayArgument(2, "8"), "There is no third parameter.");
        Assert.AreEqual("Red (0)", trace.DisplayResult("0"));
        Assert.AreEqual("throw System.OverflowException", trace.DisplayResult("throw System.OverflowException"));
        Assert.IsNotNull(trace.Explain(["5", "1"], "0").Clause, "The violated clause is found for enum values.");
    }
}
