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
            public sealed class Row { public int Width; public Row Next; }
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

    // issue 580
    [TestMethod]
    public void AReferenceInAVariableAndAnObjectThatTheLoopReplacesArePlaces()
    {
        var loop = Bound("""
            var all = rows; Row last = null; var sizes = new int[2]; var i = 0;
            while (i < all.Length) { Spec.Invariant(() => i <= all.Length && (last == null || last.Width > 0) && sizes[1] >= 0 && row.Width > Spec.Old(row.Width) && !ReferenceEquals(last, row)); Spec.Decreases(() => (long)all.Length - i); row = row.Next; last = all[i]; i++; }
            """, "public static int M(Row row, Row[] rows)").Declared.Single().Loops.Single();
        CollectionAssert.AreEqual(new[] { "i", "all", "last", "sizes" }, loop.Locals.ToArray());
        CollectionAssert.AreEqual(new[]
        {
            IrLoop.Local + " Int32", IrLoop.Local + 1 + "." + IrArray.Length.Name + " Int32", IrLoop.Local + 2 + " Bool", IrLoop.Local + 2 + ".Width Int32",
            IrLoop.Local + 3 + "." + IrArray.Entry(1).Name + " Int32", IrLoop.Current + ".Width Int32", "0.Width Int32", IrLoop.Local + 2 + " Bool",
        }, Reads(loop));
        Assert.IsFalse(loop.Observations[3].Place.Old, "The object as it is at the loop.");
        Assert.IsTrue(loop.Observations[6].Place.Old);
    }

    // issue 580
    [TestMethod]
    [DataRow("var built = new System.Text.StringBuilder(); while (n > 0) { Spec.Invariant(() => built != null); Spec.Decreases(() => n); n--; }", "SEL1001", "built", DisplayName = "an object of a class the model does not know")]
    [DataRow("var all = new int[3]; while (n > 0) { Spec.Invariant(() => all[n] > 0); Spec.Decreases(() => n); n--; }", "SEL1001", "all[n]", DisplayName = "an entry at an index that is no constant")]
    [DataRow("var all = new int[3]; while (n > 0) { Spec.Invariant(() => Spec.SameValues(all, all)); Spec.Decreases(() => n); n--; }", "SEL1001", "Spec.SameValues(all, all)", DisplayName = "a comparison of arrays in variables")]
    public void AVariableWithoutAMeaningIsReportedAtItsPlace(string body, string code, string at)
    {
        var diagnostic = Bind("Spec.Ensures((int r) => r == 0); " + body, "public static int M(int n)").Diagnostics.Single();
        Assert.AreEqual(code, diagnostic.Id);
        // A variable is declared before the clause names it.
        TestSources.AssertAt(diagnostic.Location, at, at == "built" ? 1 : 0);
    }

    /// <summary>Without the diagnostic the rule would be gone, and the other rules of the project would be proven as if it had never been there.</summary>
    [TestMethod]
    public void ASignatureOutsideTheProfileIsReportedAlsoNextToClausesAtLoops() // issue 580
    {
        var diagnostics = Bind("Spec.Ensures((int r) => r == 0); while (n > 0) { Spec.Decreases(() => n); n--; }", "public static int M(DateTime day, int n)").Diagnostics;
        Assert.AreEqual("SEL1009", diagnostics.Single().Id);
        TestSources.AssertAt(diagnostics.Single().Location, "M");
        Assert.IsEmpty(Bind("Spec.Ensures((int r) => r == 0); while (n > 0) { Spec.Decreases(() => n); n--; }", "public static int M(Row day, int n)").Diagnostics);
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
