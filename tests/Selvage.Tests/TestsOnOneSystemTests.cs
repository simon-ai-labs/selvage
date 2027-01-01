using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Selvage.Tests;

/// <summary>A test that returns early on one system is reported as passed there, although the rest of it did not run. With <c>OSCondition</c> it is reported as skipped.</summary>
// issue 536
[TestClass]
public sealed class TestsOnOneSystemTests
{
    /// <summary>It states what holds on Windows before it returns: there .NET runs the method, and the other systems refuse it.</summary>
    private const string StatesItsOwnCase = "ReferencedMemberTests.AMethodOfALibraryThatCannotBeCalledIsRefused";

    /// <summary>The methods with a <c>return;</c> under a question for the operating system.</summary>
    private static IEnumerable<string> EarlyReturns(string source)
        => CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<ReturnStatementSyntax>()
            .Where(r => r.Expression is null && r.Ancestors().OfType<IfStatementSyntax>().Any(i => AsksForTheSystem(i.Condition)))
            .Select(r => r.Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text + "." + r.Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text);

    private static bool AsksForTheSystem(ExpressionSyntax condition)
        => condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text is nameof(OperatingSystem) or "IsOSPlatform" or "OSVersion");

    [TestMethod]
    public void NoTestReturnsEarlyOnOneSystem()
    {
        var tests = Path.Combine(DiagnosticInventoryTests.Root, "tests");
        var found = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories).SelectMany(f => EarlyReturns(File.ReadAllText(f))).Distinct().Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(new[] { StatesItsOwnCase }, found, string.Join(", ", found));
    }

    [TestMethod]
    [DataRow("if (OperatingSystem.IsWindows()) { return; }", true)]
    [DataRow("if (x && !OperatingSystem.IsLinux()) return;", true)]
    [DataRow("if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) { F(); } else { return; }", true)]
    [DataRow("if (OperatingSystem.IsWindows()) { F(); }", false)]
    [DataRow("if (x) { return; }", false)]
    public void ReturnIsFoundOnlyUnderAQuestionForTheSystem(string statement, bool expected)
        => CollectionAssert.AreEqual(expected ? new[] { "T.M" } : [], EarlyReturns($"class T {{ void M(bool x) {{ {statement} F(); }} }}").ToArray());
}
