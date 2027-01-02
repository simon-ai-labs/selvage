namespace Selvage.Tests;

[TestClass]
public sealed class CallPreconditionTests
{
    // issue 293
    [TestMethod]
    public void CallerStatementTracksOnlyReachablePreconditionsOnTheSameImage()
    {
        static CSharpCompilation Compile(string guard, int unrelated)
        {
            var source = $$"""
                using Selvage;
                public static class Rates
                {
                    [Verify] public static long Percent(long x)
                    {
                        {{guard}}
                        Spec.Ensures((long r) => r == x);
                        return x;
                    }

                    [Verify] public static long Other(long x)
                    {
                        Spec.Requires(x < {{unrelated}}L);
                        Spec.Ensures((long r) => r == x);
                        return x;
                    }

                    public static long Forward(long x) => Percent(x);

                    [Verify] public static long Apply(long x)
                    {
                        Spec.Ensures((long r) => r == x);
                        return Forward(x);
                    }
                }
                """;
            return Compilation(source);
        }

        using var buffer = new MemoryStream();
        var emitted = Compile("", 10).Emit(buffer);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var image = buffer.ToArray();
        var token = Assembly.Load(image).GetType("Rates")!.GetMethod("Apply")!.MetadataToken;
        string Hull(string guard, int unrelated = 10)
        {
            var bound = ContractProject.FromCompilation(Compile(guard, unrelated), CancellationToken.None);
            Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
            var source = bound.CodeRules.Single(c => c.Signature.Contains("::Apply(", StringComparison.Ordinal));
            var plan = ProofPlan.For(bound.Rules[source.Id], source, image, token, new Dictionary<string, EnumFact>(), null);
            Assert.IsNotNull(plan.Hull, plan.Unsupported ?? plan.Uncovered);
            return plan.Hull;
        }

        var plain = Hull("");
        StringAssert.Contains(plain, "contract.Obligation Extracted.body");
        var guarded = Hull("Spec.Requires(x <= 100L);");
        Assert.AreNotEqual(plain, guarded, "A new callee precondition must change the caller proof even through Forward.");
        StringAssert.Contains(guarded, "contract.ObligationWithCalls");
        StringAssert.Contains(guarded, "sel_call_paths");
        Assert.IsFalse(guarded.Contains("sel_call_cases", StringComparison.Ordinal), "Never enumerate the full Int64 domain.");
        StringAssert.Contains(guarded, "Selvage.Op2.le");
        Assert.AreNotEqual(guarded, Hull("Spec.Requires(x <= 99L);"));
        Assert.AreEqual(guarded, Hull("Spec.Requires(x <= 100L);", 20));
    }

    // issue 293
    [TestMethod]
    public void FiniteCallPlansEnumerateTheDeclaredDomain()
    {
        var compilation = Compilation("""
            using Selvage;
            public static class Rates
            {
                [Verify] public static bool TrueOnly(bool b)
                {
                    Spec.Requires(b);
                    Spec.Ensures((bool r) => r == b);
                    return b;
                }

                [Verify] public static bool Apply(bool b)
                {
                    Spec.Ensures((bool r) => r == b);
                    return TrueOnly(b);
                }

                [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1)]
                public static int Stay(int s, int a)
                {
                    Spec.State((int state) => state != 1);
                    Spec.Step(s);
                    return s;
                }

                [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1)]
                public static int Forward(int s, int a)
                {
                    Spec.Step(s);
                    return Stay(s, a);
                }
            }
            """);
        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var image = buffer.ToArray();
        var type = Assembly.Load(image).GetType("Rates")!;
        var bound = ContractProject.FromCompilation(compilation, CancellationToken.None);
        Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
        foreach (var (method, strategy) in new[] { ("Apply", "bool-cases"), ("Forward", "transition-cases") })
        {
            var source = bound.CodeRules.Single(c => c.Signature.Contains("::" + method + "(", StringComparison.Ordinal));
            var plan = ProofPlan.For(bound.Rules[source.Id], source, image, type.GetMethod(method)!.MetadataToken, new Dictionary<string, EnumFact>(), null);
            Assert.AreEqual(strategy, plan.Strategy);
            Assert.IsTrue(plan.EnumeratesInputs);
            Assert.IsNotNull(plan.Hull);
            StringAssert.Contains(plan.Hull, "sel_call_cases");
            Assert.HasCount(1, plan.Calls);
        }
    }

    // issue 293
    [TestMethod]
    public void TheEntryReadsOnlyWhatThePreconditionNames()
    {
        var bound = ContractProject.FromCompilation(Compilation("""
            using Selvage;
            public sealed class Money
            {
                public long Cents;

                [Verify] public Money Plus(Money other, long fee)
                {
                    Spec.Requires(other != null && fee >= 0L && other.Cents <= fee);
                    Spec.Ensures((Money sum) => ReferenceEquals(sum, this) && Cents == Spec.Old(Cents));
                    return this;
                }
            }
            """), CancellationToken.None);
        Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
        var rule = bound.Rules.Values.Single();
        var entry = rule.Entry();

        Assert.Contains(p => p.Root == IrPlace.ResultRoot, rule.Observed.SelectMany(o => o.Places), "The rule reads the result.");
        Assert.DoesNotContain(p => p.Root == IrPlace.ResultRoot, entry.Observed.SelectMany(o => o.Places), "At the entry there is none.");
        Assert.HasCount(3, entry.Observed);
        Assert.AreEqual("true", entry.Ensures.Value);
        // Each parameter node reads the same place as before.
        static IEnumerable<int> Inputs(IrExpr e) => e.Kind == IrKind.Param ? [e.Index] : e.Children.SelectMany(Inputs);
        var before = Inputs(rule.Requires!).Distinct().ToList();
        var after = Inputs(entry.Requires!).Distinct().ToList();
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, after);
        CollectionAssert.AreEqual(before.Select(i => rule.Observed[i]).ToList(), after.Select(i => entry.Observed[i]).ToList());
    }

    internal static CSharpCompilation Compilation(string source)
        => CSharpCompilation.Create("Rates", [CSharpSyntaxTree.ParseText(source, path: "Rates.cs")],
            [.. TestAssemblies.Runtime, MetadataReference.CreateFromFile(typeof(VerifyAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "netstandard.dll"))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
}
