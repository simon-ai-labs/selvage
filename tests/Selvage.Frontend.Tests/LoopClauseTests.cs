namespace Selvage.Frontend.Tests;

/// <summary><c>Spec.Invariant</c> and <c>Spec.Decreases</c>: where they stand, what they read, and that they are no part of the contract.</summary>
[TestClass]
public sealed class LoopClauseTests
{
    private const string Head = "public static int M(int n, bool flag)";

    private static BindingResult Bind(string body, string head = Head)
        => ContractBinder.Bind(TestSources.Compile($$"""
            using System;
            using Selvage;
            namespace Shop;
            public class Row { public int Width; public Row Next; }
            public class Table
            {
                private int _size;
                [Verify] {{head}}
                {
                    {{body}}
                    return 0;
                }
            }
            """));

    private static BindingResult Bound(string body, string head = Head)
    {
        var result = Bind("Spec.Ensures((int r) => r == 0); " + body, head);
        Assert.IsEmpty(result.Diagnostics, TestSources.Show(result.Diagnostics));
        return result;
    }

    private static string[] Reads(IrLoop loop) => loop.Observations.Select(o => o.Place.Root + string.Concat(o.Place.Fields.Select(f => "." + f.Name)) + " " + o.Type).ToArray();

    [TestMethod]
    [DataRow("for (int i = 0; i < n; i++) { CLAUSES }", DisplayName = "for")]
    [DataRow("int i = 0; while (i < n) { CLAUSES i++; }", DisplayName = "while")]
    [DataRow("int i = 0; do { CLAUSES i++; } while (i < n);", DisplayName = "do")]
    public void ClausesOfEveryFormReadTheVariablesAtTheLoop(string loop)
    {
        var bound = Bound(loop.Replace("CLAUSES", "Spec.Invariant(() => i >= 0); Spec.Invariant(() => i <= n); Spec.Decreases(() => n - i);", StringComparison.Ordinal));
        var read = bound.Declared.Single().Loops.Single();
        CollectionAssert.AreEqual(new[] { "i" }, read.Locals.ToArray());
        CollectionAssert.AreEqual(new[] { IrLoop.Local + " Int32", "0 Int32" }, Reads(read));
        Assert.AreEqual(IrOp.And, read.Invariant.Op);
        Assert.AreEqual(IrType.Int64, read.Measure.Type);
        // issue 215
        TestSources.AssertAt(read.Place!, loop.Contains("for", StringComparison.Ordinal) ? "for" : loop.Contains("do", StringComparison.Ordinal) ? "do" : "while");
        Assert.HasCount(2, read.InvariantPlaces);
        TestSources.AssertAt(read.InvariantPlaces[0], "i >= 0");
        TestSources.AssertAt(read.InvariantPlaces[1], "i <= n");
        TestSources.AssertAt(read.MeasurePlace!, "n - i");
    }

    [TestMethod]
    public void ChangedParameterIsReadAtTheLoopAndOldIsWhatWasPassed()
    {
        var loop = Bound("while (n > 0) { Spec.Invariant(() => n <= Spec.Old(n) && !flag); Spec.Decreases(() => n); n--; }").Declared.Single().Loops.Single();
        CollectionAssert.AreEqual(new[] { IrLoop.Current + " Int32", "0 Int32", "1 Bool" }, Reads(loop));
        Assert.IsEmpty(loop.Locals);
    }

    [TestMethod]
    public void FieldsAreReadAndThisIsTheFirstArgument()
    {
        var loop = Bound("var i = 0; while (i < _size) { Spec.Invariant(() => i <= _size && i <= row.Width); Spec.Decreases(() => (long)_size - i); i++; n = i; }", "public int M(Row row, int n)")
            .Declared.Single().Loops.Single();
        CollectionAssert.AreEqual(new[] { IrLoop.Local + " Int32", "0._size Int32", "1.Width Int32" }, Reads(loop));
        var changed = Bound("while (n > 0) { Spec.Decreases(() => n); n--; }", "public int M(Row row, int n)").Declared.Single().Loops.Single();
        CollectionAssert.AreEqual(new[] { IrLoop.Current + 2 + " Int32" }, Reads(changed));
        Assert.AreEqual("true", changed.Invariant.Value);
    }

    [TestMethod]
    [DataRow("Spec.Invariant(() => n > 0); while (n > 0) { Spec.Decreases(() => n); n--; }", "SEL1012", "Spec.Invariant(() => n > 0)", DisplayName = "in front of the loop")]
    [DataRow("while (n > 0) { n--; Spec.Decreases(() => n); }", "SEL1012", "Spec.Decreases(() => n)", DisplayName = "after another statement")]
    [DataRow("foreach (var c in \"ab\") { Spec.Decreases(() => n); }", "SEL1012", "Spec.Decreases(() => n)", DisplayName = "in foreach")]
    [DataRow("Action f = () => { while (n > 0) { Spec.Decreases(() => n); n--; } };", "SEL1012", "Spec.Decreases(() => n)", DisplayName = "in a lambda")]
    [DataRow("while (n > 0) { Spec.Invariant(() => n > 0); n--; }", "SEL1005", "while", DisplayName = "without Decreases")]
    [DataRow("while (n > 0) { Spec.Decreases(() => n); Spec.Decreases(() => n); n--; }", "SEL1005", "while", DisplayName = "twice Decreases")]
    [DataRow("while (n > 0) { Spec.Decreases(() => n); n--; } for (int i = 0; i < 3; i++) { }", "SEL1005", "for", DisplayName = "another loop without clauses")]
    [DataRow("while (n > 0) { Spec.Decreases(() => n); n--; do { Spec.Decreases(() => 1); } while (flag); }", "SEL1005", "do", DisplayName = "a loop inside another one")]
    [DataRow("Func<long> m = () => 1; while (n > 0) { Spec.Decreases(m); n--; }", "SEL1005", "Spec.Decreases(m)", DisplayName = "no lambda")]
    [DataRow("var s = \"a\"; while (n > 0) { Spec.Invariant(() => s.Trim() == s); Spec.Decreases(() => n); n--; }", "SEL1002", "s.Trim()")]
    [DataRow("while (n > 0) { Spec.Invariant(() => Math.Abs(n) > 0); Spec.Decreases(() => n); n--; }", "SEL1002", "Math.Abs(n)")]
    public void ClauseThatHasNoMeaningIsReportedAtItsPlace(string body, string code, string at)
    {
        var diagnostics = Bind("Spec.Ensures((int r) => r == 0); " + body).Diagnostics;
        var diagnostic = diagnostics.First(d => d.Id == code);
        Assert.IsTrue(diagnostics.Any(d => d.Id == code && d.Location.SourceTree!.ToString().Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length) == at), TestSources.Show(diagnostics) + diagnostic);
    }

    [TestMethod]
    public void ObjectThatTheLoopReplacesIsNoPlace()
    {
        var diagnostic = Bind("Spec.Ensures((int r) => r == 0); while (n > 0) { Spec.Invariant(() => row.Width > 0); Spec.Decreases(() => n); n--; row = row.Next; }", "public static int M(Row row, int n)").Diagnostics.Single();
        Assert.AreEqual("SEL1001", diagnostic.Id);
    }

    /// <summary>Without the diagnostic the rule would be gone, and the other rules of the project would be proven as if it had never been there.</summary>
    [TestMethod]
    [DataRow("DateTime day", DisplayName = "a type of .NET")]
    [DataRow("Row[] rows", DisplayName = "an array of a class that is not sealed")]
    public void ASignatureOutsideTheProfileIsReportedAlsoNextToClausesAtLoops(string parameter) // issue 614
    {
        const string Body = "Spec.Ensures((int r) => r == 0); while (n > 0) { Spec.Invariant(() => n >= 0); Spec.Decreases(() => n); n--; }";
        var refused = Bind(Body, "public static int M(" + parameter + ", int n)");
        Assert.AreEqual("SEL1009", refused.Diagnostics.Single().Id);
        TestSources.AssertAt(refused.Diagnostics.Single().Location, "M");
        Assert.IsEmpty(refused.Rules);
        Assert.HasCount(1, Bound(Body.Replace("Spec.Ensures((int r) => r == 0); ", "", StringComparison.Ordinal), "public static int M(Row row, int n)").Rules);
    }

    [TestMethod]
    public void ClausesAtLoopsAreNoPartOfTheContract()
    {
        const string plain = "while (n > 0) { n--; }";
        var without = Bound(plain);
        var kept = Bound("while (n > 0) { Spec.Invariant(() => n >= 0); Spec.Decreases(() => n); n--; }");
        Assert.AreEqual(IrJsonWriter.WriteRule(without.Rules.Single().Rule), IrJsonWriter.WriteRule(kept.Rules.Single().Rule), "Another invariant needs no new approval.");
        Assert.IsEmpty(without.Declared.Single().Loops);
    }

    [TestMethod]
    public void ProofFileNamesArgumentsParametersAndSlots()
    {
        var bound = Bound("var i = 0; while (n > 0) { Spec.Invariant(() => i + n == Spec.Old(n)); Spec.Decreases(() => n); n--; i++; }");
        var rule = bound.Rules.Single().Rule;
        var contract = LeanEmitter.ProgramContract(rule, _ => "1", _ => "1", [(bound.Declared.Single().Loops.Single(), 9, [3])]);
        StringAssert.Contains(contract, "⟨9, [.value ⟨.arg 7, [], true⟩ Selvage.Ty.int32,\n    .value ⟨.arg 2, [], true⟩ Selvage.Ty.int32,\n    .value ⟨.arg 0, [], true⟩ Selvage.Ty.int32],\n");
        var hull = LeanEmitter.ProgramHull(rule, "", contract, 20, loops: true);
        StringAssert.Contains(hull, "theorem required : contract.Obligation Extracted.body := by\n  sel_outcomes 20 loops\n");
        Assert.DoesNotContain("def loops", LeanEmitter.ProgramContract(rule, _ => "1", _ => "1"));
    }
}
