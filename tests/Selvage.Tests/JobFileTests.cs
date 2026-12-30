using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Selvage.Tests;

/// <summary>What the clean-up takes away of a rule that is gone, also after an interrupted run, and what it leaves alone.</summary>
[TestClass]
public sealed class JobFileTests
{
    /// <summary>The name under which Lean 4.37.1 writes the compiled proof file before it renames it; the number is that of its process.</summary>
    private const string Unfinished = "hull.olean.tmp.4711";

    private static string Put(string root, string directory, params string[] files)
    {
        var path = Directory.CreateDirectory(Path.Combine(root, directory)).FullName;
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(path, file), "x");
        }

        return path;
    }

    private static string[] Names(string root) => [.. JobFile.Directories(root).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal)];

    [TestMethod]
    public void EveryNamedFileIsInTheList()
    {
        var named = typeof(JobFile).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.Name != nameof(JobFile.ComparisonDirectory))
            .Select(f => (string)f.GetRawConstantValue()!).ToList();

        CollectionAssert.AreEquivalent(named, JobFile.All.ToList());
        CollectionAssert.AllItemsAreUnique(named);
        CollectionAssert.IsSubsetOf(new[] { "hints.lean", "question.lean", "part.lean", "comparison.lean", "kernel.export", "kernel.json" }, named);
        Assert.AreEqual("evidence.json", JobFile.All[0], "A clean-up that is stopped leaves no evidence without what it names.");
    }

    [TestMethod]
    public void TheToolNamesEveryFileOnlyInTheList()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Selvage.slnx")))
        {
            root = root.Parent;
        }

        var files = new[] { "Selvage.Cli", "Selvage.Backend.Lean" }.SelectMany(p => Directory.EnumerateFiles(Path.Combine(root!.FullName, "src", p), "*.cs", SearchOption.AllDirectories));
        var nodes = files.SelectMany(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot().DescendantNodes()).ToList();
        var literals = nodes.OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText).ToList();
        foreach (var name in JobFile.All)
        {
            Assert.AreEqual(1, literals.Count(l => l == name), name);
        }

        // A file in the directory of a rule or of a comparison that has a name of its own would be missing in the list.
        // Of a rule, two classes call it otherwise.
        var classes = new[] { "RuleJob.cs", "OpenQuestions.cs" }.SelectMany(f => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root!.FullName, "src", "Selvage.Cli", "Pipeline", f))).GetRoot().DescendantNodes());
        bool In(InvocationExpressionSyntax i, params string[] names) => i.Expression.ToString() is "Path.Combine" or "Path.Join" && names.Contains(i.ArgumentList.Arguments[0].ToString());
        var places = nodes.OfType<InvocationExpressionSyntax>().Where(i => In(i, "jobDirectory", "workDirectory")).Concat(classes.OfType<InvocationExpressionSyntax>().Where(i => In(i, "directory", "planned.Directory"))).ToList();
        Assert.IsGreaterThan(15, places.Count, "The search finds the places.");
        var own = places.SelectMany(i => i.ArgumentList.Arguments.Skip(1)).Select(a => a.ToString()).Where(a => !a.StartsWith("JobFile.", StringComparison.Ordinal)).ToHashSet();
        CollectionAssert.AreEquivalent(new[] { "name" }, own.ToList(), "Only a name from the list or from the evidence.");
    }

    [TestMethod]
    public void AnInterruptedRunIsFoundByAnySingleFile()
    {
        foreach (var file in JobFile.All.Append(Unfinished))
        {
            using var root = new TempDirectory();
            var job = Put(root.Path, "OLD123", file);
            CollectionAssert.AreEqual(new[] { "OLD123" }, Names(root.Path), file);

            JobFile.Delete(job);
            Assert.IsFalse(Directory.Exists(job), file);
        }
    }

    [TestMethod]
    public void ADirectoryThatNoRuleCanHaveIsOnlyFoundByEvidence()
    {
        using var root = new TempDirectory();
        Put(root.Path, "mine", [.. JobFile.All.Skip(1), Unfinished]);
        Put(root.Path, "Old123", JobFile.Hull);
        Put(root.Path, "stray", JobFile.Evidence);
        Put(root.Path, JobFile.ComparisonDirectory, JobFile.Comparison);

        CollectionAssert.AreEqual(new[] { "comparison", "stray" }, Names(root.Path));
    }

    [TestMethod]
    public void ADirectoryWithoutAFileOfARunIsNotFound()
    {
        using var root = new TempDirectory();
        Put(root.Path, "EMPTY1");
        Put(root.Path, JobFile.ComparisonDirectory);
        Put(root.Path, "NOTES1", "notes.txt", "hull.olean.bak", "HULL.txt");
        Put(root.Path, Path.Combine("NESTED1", JobFile.Hull), JobFile.Evidence);
        Put(root.Path, "", JobFile.Evidence);

        Assert.IsEmpty(Names(root.Path));
        Assert.IsEmpty(JobFile.Directories(Path.Combine(root.Path, "missing")));
    }

    [TestMethod]
    public void AForeignFileStaysWithItsDirectory()
    {
        using var root = new TempDirectory();
        var job = Put(root.Path, "OLD123", [.. JobFile.All, Unfinished, "notes.txt"]);
        var nested = Put(root.Path, "OLD124", JobFile.Hints);
        Put(nested, "sub");

        JobFile.Delete(job);
        JobFile.Delete(nested);
        JobFile.Delete(Path.Combine(root.Path, "missing"));

        CollectionAssert.AreEqual(new[] { Path.Combine(job, "notes.txt") }, Directory.GetFileSystemEntries(job));
        CollectionAssert.AreEqual(new[] { Path.Combine(nested, "sub") }, Directory.GetFileSystemEntries(nested));
    }
}
