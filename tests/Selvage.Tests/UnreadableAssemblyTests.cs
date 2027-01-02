using Selvage.Cli.Identity;
using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>
/// Damage in the metadata that only the checks of the whole DLL come across. It is SEL4005, an error; as a method outside the model (SEL1101) a project could turn it into a warning.
/// </summary>
// issue 497
[TestClass]
public sealed class UnreadableAssemblyTests
{
    private const string Source = """
        using Selvage;
        public static class Sums
        {
            [Verify] public static long Plus(long x) { Spec.Requires(x < 100L); Spec.Ensures((long r) => r == x + 1L); return x + 1L; }
            [Verify] public static long Above(long x) { Spec.Ensures((long r) => r >= 0L); return System.Math.Max(x, 0L); }
        }
        public sealed class Count
        {
            private long value;
            private void Kept() { Spec.Always(value >= 0L); }
            [Verify] public Count() { Spec.Ensures(() => value == 0L); value = 0L; }
            [Verify] public long Value() { Spec.Ensures((long r) => r >= 0L); return value; }
        }
        """;

    /// <param name="damaged">The table whose first row names a place outside the heap of names.</param>
    private static ProofPlan Plan(string method, TableIndex? damaged, bool hasSource)
    {
        var compilation = CallPreconditionTests.Compilation(Source);
        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var bytes = buffer.ToArray();
        var bound = ContractProject.FromCompilation(compilation, CancellationToken.None);
        Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
        var source = bound.CodeRules.Single(c => c.Signature.Contains($"::{method}(", StringComparison.Ordinal));
        using var image = new AssemblyImage(damaged is { } table ? TestAssemblies.WithRow(bytes, table, 1, 2, _ => 0xFFF0) : bytes);
        var facts = AssemblyInspector.Inspect(image, "x.dll");
        var token = Convert.ToInt32(facts.Methods.Single(m => m.Signature == source.Signature).Token, 16);
        Assert.IsNull(CilExtractor.WhyNoBody(image, token), "The body itself is in order.");
        return ProofPlan.For(bound.Rules[source.Id], hasSource ? source : null, image, token, facts.Enums, null);
    }

    [TestMethod]
    [DataRow("Plus", TableIndex.MemberRef, true, DisplayName = "the model of a single method")]
    [DataRow("Above", TableIndex.MemberRef, true, DisplayName = "the model of programs")]
    [DataRow("Value", TableIndex.MemberRef, true, DisplayName = "a rule that starts from one of the class")]
    [DataRow("Value", TableIndex.Field, true, DisplayName = "the damage ends the search for writers of the class")]
    [DataRow("Plus", TableIndex.MemberRef, false, DisplayName = "another reason comes before the extraction")]
    public void DamageFoundInTheWholeDllIsNoMethodOutsideTheModel(string method, TableIndex table, bool hasSource)
    {
        var sound = Plan(method, null, hasSource);
        Assert.IsNull(sound.Unreadable);
        Assert.AreEqual(hasSource, sound.Hull is not null, sound.Unsupported ?? sound.Uncovered ?? sound.ClassProblem);

        var damaged = Plan(method, table, hasSource);
        Assert.IsNull(damaged.Hull);
        StringAssert.StartsWith(damaged.Unreadable, "The file is not a readable .NET assembly: ");
    }
}
