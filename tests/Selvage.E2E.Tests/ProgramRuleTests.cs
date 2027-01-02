using System.Globalization;

namespace Selvage.E2E.Tests;

/// <summary>
/// Rules about objects from the source to the release decision (ADR-05): proven by the real prover, refuted with concrete objects, and rejected
/// when the evidence belongs to another program. The samples in samples/Programs show the constructs; here it is the pipeline around them.
/// </summary>
[TestClass]
public sealed class ProgramRuleTests
{
    private const string Right = "_total = checked(_total + amount); Last = new Entry(amount, Last);";

    /// <summary>The postconditions of Add are on lines 16 and 17, its body starts on line 19.</summary>
    private static string Source(string body = Right, string last = "Last != null && Last.Amount == amount && ReferenceEquals(Last.Before, Spec.Old(Last))") => $$"""
        using Selvage;

        namespace Book;

        public sealed record Entry(long Amount, Entry? Before);

        public sealed class Ledger
        {
            private long _total;
            public Entry? Last { get; private set; }

            [Verify]
            public void Add(long amount)
            {
                Spec.Requires(amount > 0L && amount < 1000L && _total >= 0L && _total < 1000L);
                Spec.Ensures(() => _total == checked(Spec.Old(_total) + amount));
                Spec.Ensures(() => {{last}});

                {{body}}
            }

            [Verify]
            public static long Of(Entry? entry)
            {
                Spec.Ensures((long r) => entry == null ? r == 0L : r == entry.Amount);
                return entry?.Amount ?? 0L;
            }
        }
        """;

    private static readonly Lazy<Task<ProvenProject>> Proven = new(async () =>
    {
        var fixture = Fixture.Create("Book", Source());
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        return run.ExitCode == 0 ? new ProvenProject(fixture, outDir, run) : throw new InvalidOperationException("The project about objects was not proven:\n" + run);
    });

    private static RuleResult Result(string outDir, string title) => E2E.ReadResult(outDir).Results.Single(r => r.Title == title);

    [TestMethod]
    public async Task RulesAboutObjectsAreProvenAndTheEvidenceIsAccepted()
    {
        var sample = await Proven.Value;
        var outDir = sample.CopyEvidence("check");

        var check = await sample.Fixture.RunAsync("check", outDir);

        Assert.AreEqual(0, check.ExitCode, check.ToString());
        var result = E2E.ReadResult(outDir);
        Assert.IsTrue(result.Released);
        Assert.HasCount(2, result.Results);
        Assert.IsTrue(result.Results.All(r => r.Status == ResultStatus.Proven));
        Assert.AreEqual("System.Void Book.Ledger::Add(System.Int64)", Result(outDir, "Add").Subject!.Signature);
        var hull = File.ReadAllText(Path.Combine(E2E.ProfileDirectory(outDir), Result(outDir, "Add").Rule, "hull.lean"));
        StringAssert.Contains(hull, "-- Book.Entry::.ctor", "The constructor is part of what is proven.");
    }

    [TestMethod]
    public async Task ReleaseRunAndApprovalAcceptRulesAboutObjects()
    {
        var sample = await Proven.Value;
        var required = Path.Combine(E2E.NewDirectory("required"), "selvage.required.json");

        var approved = await sample.Fixture.RunAsync("approve", sample.CopyEvidence("approve"), "--required", required);
        Assert.AreEqual(0, approved.ExitCode, approved.ToString());
        var accepted = await sample.Fixture.RunAsync("accept", sample.Fixture.NewOut("accept"), "--required", required);
        Assert.AreEqual(0, accepted.ExitCode, accepted.ToString());

        // The value before the call is part of what was approved.
        var changed = Fixture.Create("Book", Source(last: "Last != null && Last.Amount == amount && !ReferenceEquals(Last.Before, Last)"));
        var rejected = await changed.RunAsync("verify", changed.NewOut(), "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, rejected.ExitCode, rejected.ToString());
        StringAssert.Contains(rejected.All, Codes.ContractMismatch);
        StringAssert.Contains(rejected.All, "It is weaker: for the input (amount = ");
        StringAssert.Contains(rejected.All, "All objects the rule names exist and are different ones.");
    }

    [TestMethod]
    public async Task WrongMethodIsRefutedWithTheObjectsAndTheViolatedClause()
    {
        var fixture = Fixture.Create("Book", Source("_total = checked(_total + amount); Last = new Entry(amount, null);"));

        var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var line = run.Out.Split('\n').Single(l => l.Contains("SEL2001", StringComparison.Ordinal));
        StringAssert.Contains(line, "this = new, this._total = 1, this.Last = new");
        StringAssert.Contains(line, "amount = 1)");
        StringAssert.Contains(line, fixture.SourcePath + "(17,", "The violated postcondition, not the first one.");
    }

    [TestMethod]
    public async Task EvidenceOfAnotherProgramIsRejected()
    {
        // The called constructor is another one; the method itself has the same bytes. The proof file belongs to the program, so it does not fit.
        var sample = await Proven.Value;
        var outDir = sample.CopyEvidence("tables");
        var job = Path.Combine(E2E.ProfileDirectory(outDir), Result(outDir, "Add").Rule);
        var hull = File.ReadAllText(Path.Combine(job, "hull.lean"));
        var altered = hull.Replace("(some 0x71000003", "(some 0x71000002", StringComparison.Ordinal);
        Assert.AreNotEqual(hull, altered);
        var evidence = E2E.ReadJson(Path.Combine(job, "evidence.json"));
        evidence["hullSha256"] = Hashing.Sha256Hex(altered);
        File.WriteAllText(Path.Combine(job, "hull.lean"), altered);
        File.WriteAllText(Path.Combine(job, "evidence.json"), evidence.ToJsonString());

        var run = await sample.Fixture.RunAsync("check", outDir);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Error, Result(outDir, "Add").Status);
        Assert.AreEqual(Codes.StatementMismatch, Result(outDir, "Add").Code, Result(outDir, "Add").Reason);
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Of").Status, "The neighbouring rule keeps its evidence.");
    }

    [TestMethod]
    public async Task AnotherAssemblyThanTheProvenOneIsRejected()
    {
        var sample = await Proven.Value;
        var other = Fixture.Create("Book", Source("Last = new Entry(amount, Last); _total = checked(_total + amount);"));
        Assert.AreEqual(0, (await other.RunAsync("verify", other.NewOut())).ExitCode, "The other order is right as well.");
        var outDir = sample.CopyEvidence("swapped");

        var run = await sample.Fixture.RunAsync("check", outDir, "--assembly", "Book=" + other.AssemblyPath);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.SubjectMismatch, Result(outDir, "Add").Code, Result(outDir, "Add").Reason);
    }

    [TestMethod]
    public async Task ContractTextNamesClassesAndFields()
    {
        var sample = await Proven.Value;
        var emitted = await Cli.RunAsync("emit-lean", "--contracts", sample.Fixture.ProjectPath, "--rule", Result(sample.OutDir, "Add").Rule);

        Assert.AreEqual(0, emitted.ExitCode, emitted.ToString());
        StringAssert.Contains(emitted.Out, "«Book.Ledger::_total»");
        StringAssert.Contains(emitted.Out, "returns := none");
    }

    /// <summary>What the model does not claim of an object in a static field (ADR-30), although every run would confirm it.</summary>
    [TestMethod]
    public async Task ContentAndDifferenceOfObjectsInStaticFieldsStayOpen()
    {
        const string source = """
            using Selvage;

            namespace Kept;

            public class Node { public readonly int Level; public Node(int level) { Level = level; } public virtual int Kind() => 1; }

            public static class Tree
            {
                public static readonly int Limit = 5;
                public static readonly Node Root = new Node(1), Other = new Node(2);

                [Verify]
                public static int Known(int a) { Spec.Ensures((int r) => r == (a < 5 ? a : 5)); return Root == Root && a < Limit ? a : Limit; }

                [Verify]
                public static int Level(int a) { Spec.Ensures((int r) => r == 1); return Root.Level; }

                [Verify]
                public static bool Differ(int a) { Spec.Ensures((bool r) => r); return Root != Other; }
            }
            """;
        var fixture = Fixture.Create("Kept", source);
        var outDir = fixture.NewOut();

        var run = await fixture.RunAsync("verify", outDir);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Known").Status);
        foreach (var open in new[] { "Level", "Differ" })
        {
            Assert.AreEqual((ResultStatus.Unknown, Codes.ProofOpen), (Result(outDir, open).Status, Result(outDir, open).Code), open);
        }
    }

    /// <summary>
    /// Eight questions, three of them in a method of its own (ADR-38): without joining the paths of a comparison they are more than the prover follows. The
    /// same chain is the answer and the condition of an exception, and one of numbers stands in a loop. The missing text is refuted at the line that forgets it.
    /// </summary>
    [TestMethod]
    public async Task ChainOfComparedTextsIsFollowedAlsoThroughACalledMethod()
    {
        const string Asked = """name == "Requires" || name == "Ensures" || name == "Throws" || name == "State" || name == "Step" || name == "Invariant" || name == "Decreases" || name == "Modifies" """;
        var fixture = Fixture.Create("Book", $$"""
            using System;
            using Selvage;

            namespace Book;

            public static class Clauses
            {
                private static bool IsLoop(string? name) => name == "Invariant" || name == "Decreases" || name == "Modifies";

                private static bool Is(string? name) => name == "Requires" || name == "Ensures" || name == "Throws" || name == "State" || name == "Step" || IsLoop(name);

                [Verify]
                public static bool Answered(string? name)
                {
                    Spec.Ensures((bool r) => r == ({{Asked}}));
                    return name == "Requires" || name == "Ensures" || name == "Throws" || name == "State" || name == "Step" || IsLoop(name);
                }

                [Verify]
                public static int Thrown(string? name)
                {
                    Spec.Throws<ArgumentException>({{Asked}});
                    Spec.Ensures((int r) => r == 1);
                    if (Is(name)) throw new ArgumentException("a clause");
                    return 1;
                }

                private static bool IsFree(int day) => day == 6 || day == 7 || day == 13 || day == 14 || day == 20 || day == 21 || day == 27 || day == 28;

                [Verify]
                public static int Counted(int times)
                {
                    Spec.Requires(times >= 0 && times < 100);
                    Spec.Ensures((int r) => r >= 0 && r <= times);
                    int count = 0;
                    for (int i = 0; i < times; i++)
                    {
                        Spec.Invariant(() => i >= 0 && i <= times && count >= 0 && count <= i);
                        Spec.Decreases(() => times - i);
                        if (IsFree(i) || IsFree(times)) count++;
                    }

                    return count;
                }

                [Verify]
                public static bool Forgotten(string? name)
                {
                    Spec.Ensures((bool r) => r == ({{Asked}}));
                    return name == "Requires" || name == "Ensures" || name == "Throws" || name == "Step" || IsLoop(name);
                }
            }
            """);

        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var title in new[] { "Answered", "Thrown", "Counted" })
        {
            var result = Result(outDir, title);
            Assert.AreEqual(ResultStatus.Proven, result.Status, title + ": " + result.Reason);
        }

        Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "Forgotten").Status);
        var line = run.Out.Split('\n').Single(l => l.Contains("SEL2001", StringComparison.Ordinal));
        StringAssert.Contains(line, "name = \"State\"");
        StringAssert.Contains(line, fixture.SourcePath + "(50,");
    }

    /// <summary>
    /// Six questions about objects, each of which could be null (ADR-38): the proof goes on once after each and shows there that its reference is not null. An
    /// exception that the rule names, or that the method handles, is followed from the question that ends in it, and one that is not named keeps the rule from holding.
    /// </summary>
    [TestMethod]
    public async Task ChainOfQuestionsAboutObjectsIsFollowedWithTheNullReferenceOfEach()
    {
        const string Asked = "Is(b.F1, 1) || Is(b.F2, 2) || Is(b.F3, 3) || Is(b.F4, 4) || Is(b.F5, 5) || Is(b.F6, 6)";
        var fixture = Fixture.Create("Book", $$"""
            using System;
            using Selvage;

            namespace Book;

            public sealed class Item { public int Size; }

            public sealed class Box { public Item F1, F2, F3, F4, F5, F6; }

            public static class Boxes
            {
                private static bool Is(Item o, int k) => o.Size > k && o.Size < k + 5;

                private static bool Alike(Item o, Item p) => o.Size == p.Size || o.Size == 5;

                [Verify]
                public static bool Six(Box b)
                {
                    Spec.Requires(b != null && b.F1 != null && b.F2 != null && b.F3 != null && b.F4 != null && b.F5 != null && b.F6 != null);
                    Spec.Ensures((bool r) => !r || b.F1.Size > 0 || b.F2.Size > 0 || b.F3.Size > 0 || b.F4.Size > 0 || b.F5.Size > 0 || b.F6.Size > 0);
                    return {{Asked}};
                }

                [Verify]
                public static bool Raised(Item o, Item p)
                {
                    Spec.Throws<NullReferenceException>(o == null || p == null);
                    Spec.Ensures((bool r) => r || o.Size != p.Size);
                    return Alike(o, p) || Alike(p, o);
                }

                [Verify]
                public static bool Handled(Item o)
                {
                    Spec.Ensures((bool r) => r == (o != null && ((o.Size > 1 && o.Size < 6) || (o.Size > 5 && o.Size < 10))));
                    try { return Is(o, 1) || Is(o, 5); }
                    catch (NullReferenceException) { return false; }
                }

                [Verify]
                public static bool Unsaid(Item o)
                {
                    Spec.Ensures((bool r) => !r || o.Size > 0);
                    return Is(o, 1) || Is(o, 3);
                }
            }
            """);

        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var title in new[] { "Six", "Raised", "Handled" })
        {
            var result = Result(outDir, title);
            Assert.AreEqual(ResultStatus.Proven, result.Status, title + ": " + result.Reason);
        }

        Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "Unsaid").Status);
        StringAssert.Contains(run.Out.Split('\n').Single(l => l.Contains("SEL2001", StringComparison.Ordinal)), "o = null");
    }

    /// <summary>Rules about the start and the end of a string (ADR-60): what follows from an answer, texts of the rule that the code does not name, and what the model does not connect.</summary>
    [TestMethod]
    public async Task StartAndEndOfAStringAreProvenAndRefuted() // issue 116
    {
        var fixture = Fixture.Create("Book", """
            using System;
            using Selvage;

            namespace Book;

            public static class Codes
            {
                [Verify] public static bool Named(string? c) { Spec.Ensures((bool r) => !r || (c != null && c.Length >= 4)); Spec.Ensures((bool r) => c != "PKG-1" || r); Spec.Ensures((bool r) => c != "PK-17" || !r); return c != null && c.StartsWith("PKG-", StringComparison.Ordinal); }
                [Verify] public static bool Never(string c) { Spec.Requires(c != null); Spec.Ensures((bool r) => !r); return c!.StartsWith("ab", StringComparison.Ordinal) && c.StartsWith("ac", StringComparison.Ordinal); }
                [Verify] public static bool Whole(string c) { Spec.Requires(c != null && c.Length == 3); Spec.Ensures((bool r) => r == (c == "abc")); return c!.StartsWith("abc", StringComparison.Ordinal); }
                [Verify] public static bool WholeAtTheEnd(string c) { Spec.Requires(c != null && c.Length == 3); Spec.Ensures((bool r) => r == (c == "abc")); return c!.EndsWith("abc", StringComparison.Ordinal); }
                [Verify] public static bool Letters(string c) { Spec.Requires(c != null); Spec.Ensures((bool r) => !r || c.Length > 1); return c!.StartsWith('x') && c.EndsWith('y'); }
                [Verify] public static bool Missing(string c) { Spec.Throws<NullReferenceException>(c == null); return c!.EndsWith(".cs", StringComparison.Ordinal); }
                [Verify] public static bool Nothing(string c) { Spec.Requires(c != null); Spec.Ensures((bool r) => r); return c!.StartsWith("", StringComparison.Ordinal) && c.EndsWith("", StringComparison.Ordinal); }

                [Verify] public static bool Longer(string c) { Spec.Requires(c != null); Spec.Ensures((bool r) => !r || c.Length > 3); return c!.EndsWith(".cs", StringComparison.Ordinal); }
                [Verify] public static bool Between(string c) { Spec.Requires(c != null); Spec.Ensures((bool r) => r == (c == "x:")); return c!.EndsWith(':') && c.StartsWith("x", StringComparison.Ordinal); }

                [Verify] public static bool BothWays(string c) { Spec.Requires(c != null && c.Length == 2); Spec.Ensures((bool r) => !r); return c!.StartsWith("ab", StringComparison.Ordinal) && c.EndsWith('c'); }
                [Verify] public static bool NotConnected(string c) { Spec.Requires(c != null && c.Length == 3); Spec.Ensures((bool r) => !r); return c!.StartsWith("ab", StringComparison.Ordinal) && c.EndsWith("xc", StringComparison.Ordinal); }
                [Verify] public static bool Chosen(string c, string b) { Spec.Requires(c != null && b != null); Spec.Ensures((bool r) => r || !r); return c!.StartsWith(c.Length > 3 ? "a" : b!, StringComparison.Ordinal); }
                [Verify] public static bool AlsoChosen(string c, string b) { Spec.Requires(c != null && b != null); Spec.Ensures((bool r) => r || !r); return c!.StartsWith(c.Length > 3 ? b! : "a", StringComparison.Ordinal); }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles) => Array.ForEach(titles, t => Assert.AreEqual(status, Result(outDir, t).Status, t + ": " + Result(outDir, t).Reason));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Named", "Never", "Whole", "WholeAtTheEnd", "Letters", "Missing", "Nothing", "BothWays");
        Is(ResultStatus.Refuted, "Longer", "Between");
        // The second character is the last but one, which the model does not know. And with a text that is not the literal in front of the call the model stops.
        Is(ResultStatus.Unknown, "NotConnected", "Chosen");
        Is(ResultStatus.Unsupported, "AlsoChosen");
    }

    /// <summary>Lists in fields and behind an interface, and the exceptions of reading an entry (ADR-61).</summary>
    [TestMethod]
    public async Task ListsInFieldsAndBehindAnInterfaceAreProvenAndRefuted() // issue 117
    {
        var fixture = Fixture.Create("Book", """
            using System;
            using System.Collections.Generic;
            using Selvage;

            namespace Book;

            public sealed class Item { public int Price; }
            public sealed class Order { public List<int> Lines = []; public List<Item> Items = []; public IReadOnlyList<string> Names { get; init; } = []; }
            public static class Lists
            {
                [Verify] public static bool Any(Order o) { Spec.Requires(o != null && o.Lines != null); Spec.Ensures((bool r) => r == (o.Lines.Count > 0)); return o.Lines.Count > 0; }
                [Verify] public static bool Named(Order o) { Spec.Requires(o != null && o.Names != null); Spec.Ensures((bool r) => r == (o.Names.Count == 1 && o.Names[0] == "x")); return o.Names.Count == 1 && o.Names[0] == "x"; }
                [Verify] public static int Priced(Order o) { Spec.Requires(o != null && o.Items != null && o.Items.Count == 1 && o.Items[0] != null); Spec.Ensures((int r) => r == o.Items[0].Price); return o.Items is [var i] ? i.Price : 0; }
                [Verify] public static int First(IReadOnlyList<int> l) { Spec.Requires(l != null); Spec.Ensures((int r) => r == (l.Count > 0 ? l[0] : -1)); return l.Count > 0 ? l[0] : -1; }
                [Verify] public static int Counted(IReadOnlyCollection<int> l) { Spec.Throws<NullReferenceException>(l == null); Spec.Ensures((int r) => r >= 0 && r == l!.Count); return l.Count; }
                [Verify] public static int Second(List<int> l) { Spec.Requires(l != null); Spec.Throws<ArgumentOutOfRangeException>(l.Count < 2); Spec.Ensures((int r) => r == l[1]); return l[1]; }
                [Verify] public static int SecondOfArray(int[] a) { Spec.Throws<NullReferenceException>(a == null); Spec.Throws<IndexOutOfRangeException>(a != null && a.Length < 2); Spec.Ensures((int r) => r == a![1]); return a[1]; }
                [Verify] public static int Caught(List<int> l) { Spec.Requires(l != null); Spec.Ensures((int r) => r == (l.Count > 0 ? l[0] : 0)); try { return l[0]; } catch (ArgumentOutOfRangeException) { return 0; } }
                [Verify] public static bool Same(IReadOnlyList<int> a, IReadOnlyList<int> b)
                {
                    Spec.Requires(a != null && b != null);
                    Spec.Ensures((bool r) => r == Spec.SameValues(a, b));
                    if (a.Count != b.Count) return false;
                    for (var i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
                    return true;
                }

                [Verify] public static bool More(Order o) { Spec.Requires(o != null && o.Lines != null); Spec.Ensures((bool r) => r == (o.Lines.Count > 0)); return o.Lines.Count > 1; }
                [Verify] public static bool Other(IReadOnlyList<string> l) { Spec.Requires(l != null); Spec.Ensures((bool r) => r == (l.Count == 1 && l[0] == "x")); return l.Count == 1 && l[0] == "y"; }
                [Verify] public static int Unasked(List<int> l) { Spec.Requires(l != null); Spec.Ensures((int r) => r >= 0); return l[0] > 0 ? l[0] : 0; }

                [Verify] public static int WhichException(IReadOnlyList<int> l) { Spec.Requires(l != null); Spec.Throws<ArgumentOutOfRangeException>(l.Count < 2); Spec.Ensures((int r) => r == l[1]); return l[1]; }
                [Verify] public static int CaughtBehind(IReadOnlyList<int> l) { Spec.Requires(l != null); Spec.Ensures((int r) => r == (l.Count > 0 ? l[0] : 0)); try { return l[0]; } catch (ArgumentOutOfRangeException) { return 0; } }
                [Verify] public static int AlsoAnArray(int[] a, IReadOnlyList<int> b) { Spec.Requires(a != null && a.Length > 0 && b != null && b.Count > 0); Spec.Ensures((int r) => r == Spec.Old(b[0])); a[0] = 5; return b[0]; }
                [Verify] public static bool AlsoTheSame(int[] a, IReadOnlyList<int> b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => !r); return ReferenceEquals(a, b); }
                [Verify] public static int HandedOn(int[] a) { Spec.Requires(a != null && a.Length > 0); Spec.Ensures((int r) => r == a[0]); return Entry(a); }
                static int Entry(IReadOnlyList<int> l) => l[0];

                [Verify] public static int Writable(int x, Order o) { Spec.Requires(o != null); Spec.Ensures((int r) => r == x); IList<int> l = o.Lines; return l.Count > 0 ? x : x; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles) => Array.ForEach(titles, t => Assert.AreEqual(status, Result(outDir, t).Status, t + ": " + Result(outDir, t).Reason));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Any", "Named", "Priced", "First", "Counted", "Second", "SecondOfArray", "Caught", "Same");
        Is(ResultStatus.Refuted, "More", "Other", "Unasked");
        // Behind the interface the exception has no name, and an array there is not known to be the one the caller also passes as an array.
        Is(ResultStatus.Unknown, "WhichException", "CaughtBehind", "AlsoAnArray", "AlsoTheSame", "HandedOn");
        Is(ResultStatus.Unsupported, "Writable");
    }

    /// <summary>The text of an int and of an enum, in the code and in the rule (ADR-64).</summary>
    [TestMethod]
    public async Task NumbersAndNamesAsTextsAreProvenAndRefuted() // issue 115
    {
        var fixture = Fixture.Create("Written", """
            using System;
            using System.Globalization;
            using Selvage;

            namespace Written;

            public enum Status { Open, Paid = 5, Late = -3 }
            [Flags] public enum Rights { None, Read, Write }
            public enum Twice { One = 1, Eins = 1 }
            public enum Wide : long { A }
            public sealed class Order { public Status Status; public int Number; }
            public static class T
            {
                [Verify] public static string Number(int n) { Spec.Ensures((string r) => r == n.ToString(CultureInfo.InvariantCulture)); return n.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string Name(Status s) { Spec.Ensures((string r) => r == s.ToString()); return s.ToString(); }
                [Verify] public static string Chosen(Status s) { Spec.Ensures((string r) => s != Status.Paid || r == "Paid"); return s.ToString(); }
                [Verify] public static string Line(Order o) { Spec.Requires(o != null); Spec.Ensures((string r) => r == "Order " + o.Number.ToString(CultureInfo.InvariantCulture) + ": " + o.Status.ToString()); return "Order " + o.Number.ToString(CultureInfo.InvariantCulture) + ": " + o.Status; }
                [Verify] public static bool Same(int n, int m) { Spec.Ensures((bool r) => r == (n == m)); return n.ToString(CultureInfo.InvariantCulture) == m.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static bool Is(int n) { Spec.Ensures((bool r) => r == (n == 42)); return n.ToString(CultureInfo.InvariantCulture) == "42"; }
                [Verify] public static bool Never(int n) { Spec.Ensures((bool r) => !r); return n.ToString(CultureInfo.InvariantCulture) == "042"; }
                [Verify] public static string Kept(string code) { Spec.Requires(code == "7"); Spec.Ensures((string r) => r == code); return 7.ToString(CultureInfo.InvariantCulture); }

                [Verify] public static string NumberWrong(int n) { Spec.Ensures((string r) => r == n.ToString(CultureInfo.InvariantCulture)); return (n == 12 ? 13 : n).ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string AlwaysNamed(Status s) { Spec.Ensures((string r) => r == "Open" || r == "Paid" || r == "Late"); return s.ToString(); }

                [Verify] public static string Flags(Rights s) { Spec.Ensures((string r) => r != null); return s.ToString(); }
                [Verify] public static string Doubled(Twice s) { Spec.Ensures((string r) => r != null); return s.ToString(); }
                [Verify] public static string InLong(Wide s) { Spec.Ensures((string r) => r != null); return s.ToString(); }
                [Verify] public static string Foreign(int n) { Spec.Ensures((string r) => r != null); return ((DayOfWeek)n).ToString(); }
                [Verify] public static string Local(int n) { Spec.Ensures((string r) => r != null); return n.ToString(); }
                [Verify] public static string Format(int n) { Spec.Ensures((string r) => r != null); return n.ToString("N2", CultureInfo.InvariantCulture); }
                [Verify] public static string Current(int n) { Spec.Ensures((string r) => r != null); return n.ToString(CultureInfo.CurrentCulture); }
                [Verify] public static string Hole(int n) { Spec.Ensures((string r) => r != null); return $"{n}"; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles) => Array.ForEach(titles, t => Assert.AreEqual(status, Result(outDir, t).Status, t + ": " + Result(outDir, t).Reason));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Number", "Name", "Chosen", "Line", "Same", "Is", "Never", "Kept");
        Is(ResultStatus.Refuted, "NumberWrong", "AlwaysNamed");
        Is(ResultStatus.Unsupported, "Flags", "Doubled", "InLong", "Foreign", "Local", "Format", "Current", "Hole");
        Assert.Contains("n = 12", Result(outDir, "NumberWrong").Reason);
        Assert.Contains("[Flags]", Result(outDir, "Flags").Reason);
        Assert.Contains("One and Eins have the same value", Result(outDir, "Doubled").Reason);
        Assert.Contains("an enum of uint, long or ulong", Result(outDir, "InLong").Reason);
        Assert.Contains("only ToString() of an enum of the assembly", Result(outDir, "Foreign").Reason);
        foreach (var other in new[] { "Local", "Format" })
        {
            Assert.Contains("only ToString(CultureInfo.InvariantCulture) of an int or a long", Result(outDir, other).Reason);
        }

        Assert.Contains("on a variable or a field", Result(outDir, "Current").Reason);
    }

    /// <summary>The text of a long, in the code and in the rule, and beside the text of an int (ADR-71).</summary>
    [TestMethod]
    public async Task LongsAsTextsAreProvenAndRefuted() // issue 574
    {
        var fixture = Fixture.Create("WrittenLong", """
            using System;
            using System.Collections.Generic;
            using System.Globalization;
            using Selvage;

            namespace WrittenLong;

            public sealed class Order { public long Id; public int Part; }
            public static class T
            {
                [Verify] public static string Number(long n) { Spec.Ensures((string r) => r == n.ToString(CultureInfo.InvariantCulture)); return n.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string Line(Order o) { Spec.Requires(o != null); Spec.Ensures((string r) => r == "Order " + o.Id.ToString(CultureInfo.InvariantCulture) + "/" + o.Part.ToString(CultureInfo.InvariantCulture)); return "Order " + o.Id.ToString(CultureInfo.InvariantCulture) + "/" + o.Part.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static bool Same(long n, long m) { Spec.Ensures((bool r) => r == (n == m)); return n.ToString(CultureInfo.InvariantCulture) == m.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static bool SameAsInt(long n, int m) { Spec.Ensures((bool r) => r == (n == m)); return n.ToString(CultureInfo.InvariantCulture) == m.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static bool Is(long n) { Spec.Ensures((bool r) => r == (n == 4294967338)); return n.ToString(CultureInfo.InvariantCulture) == "4294967338"; }
                [Verify] public static bool Least(long n) { Spec.Ensures((bool r) => r == (n == long.MinValue)); return n.ToString(CultureInfo.InvariantCulture) == "-9223372036854775808"; }
                [Verify] public static bool Never(long n) { Spec.Ensures((bool r) => !r); return n.ToString(CultureInfo.InvariantCulture) == "9223372036854775808"; }
                [Verify] public static string Kept(string code) { Spec.Requires(code == "9223372036854775807"); Spec.Ensures((string r) => r == code); var most = long.MaxValue; return most.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string Widened(int n) { Spec.Ensures((string r) => r == n.ToString(CultureInfo.InvariantCulture)); long w = n; return w.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static bool Known(HashSet<string> ids, long n) { Spec.Requires(ids != null); Spec.Ensures((bool r) => r || !r); return ids.Contains(n.ToString(CultureInfo.InvariantCulture)); }

                [Verify] public static string NumberWrong(long n) { Spec.Ensures((string r) => r == n.ToString(CultureInfo.InvariantCulture)); return (n == 12 ? 13 : n).ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string NarrowWrong(long n) { Spec.Ensures((string r) => r == n.ToString(CultureInfo.InvariantCulture)); var i = unchecked((int)n); return i.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static bool IsWrong(long n) { Spec.Ensures((bool r) => !r); return n.ToString(CultureInfo.InvariantCulture) == "4294967338"; }

                [Verify] public static string Local(long n) { Spec.Ensures((string r) => r != null); return n.ToString(); }
                [Verify] public static string Format(long n) { Spec.Ensures((string r) => r != null); return n.ToString("N2", CultureInfo.InvariantCulture); }
                [Verify] public static string Current(long n) { Spec.Ensures((string r) => r != null); return n.ToString(CultureInfo.CurrentCulture); }
                [Verify] public static string Unsigned(ulong n) { Spec.Ensures((string r) => r != null); return n.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string Small(uint n) { Spec.Ensures((string r) => r != null); return n.ToString(CultureInfo.InvariantCulture); }
                [Verify] public static string Hole(long n) { Spec.Ensures((string r) => r != null); return $"{n}"; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles) => Array.ForEach(titles, t => Assert.AreEqual(status, Result(outDir, t).Status, t + ": " + Result(outDir, t).Reason));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Number", "Line", "Same", "SameAsInt", "Is", "Least", "Never", "Kept", "Widened", "Known");
        Is(ResultStatus.Refuted, "NumberWrong", "NarrowWrong", "IsWrong");
        Is(ResultStatus.Unsupported, "Local", "Format", "Current", "Unsigned", "Small", "Hole");
        Assert.Contains("n = 12", Result(outDir, "NumberWrong").Reason);
        Assert.Contains("Input (4294967338)", Result(outDir, "IsWrong").Reason);
        Assert.Contains("n = ", Result(outDir, "NarrowWrong").Reason);
        foreach (var other in new[] { "Local", "Format", "Unsigned", "Small" })
        {
            Assert.Contains("only ToString(CultureInfo.InvariantCulture) of an int or a long", Result(outDir, other).Reason);
        }

        Assert.Contains("on a variable or a field", Result(outDir, "Current").Reason);
    }

    /// <summary><c>Any</c> and <c>All</c> over an array and a list, in the code and in the rule (ADR-63).</summary>
    [TestMethod]
    public async Task ConditionsForAllEntriesAreProvenAndRefuted() // issue 118
    {
        var fixture = Fixture.Create("Every", """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Every;

            public enum Tone { Low, High }
            public sealed class Line { public int Units; public string? Name; }
            public static class T
            {
                [Verify] public static bool Positive(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x > 0); }
                [Verify] public static bool Debt(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x < 0)); return xs.Any(x => x < 0); }
                [Verify] public static bool Full(List<Line> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x != null && x.Units > 0)); return xs.All(x => x is not null && x.Units >= 1); }
                [Verify] public static bool Named(Line[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Name != null)); return xs.Any(x => x?.Name is not null); }
                [Verify] public static bool Turned(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == !xs.Any(x => x < 0)); return xs.All(x => x >= 0); }
                [Verify] public static int Fee(List<Tone> xs, int fee) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == (xs.Any(x => x == Tone.High) ? fee : 0)); return xs.Any(x => x == Tone.High) ? fee : 0; }
                [Verify] public static bool Given(int[] xs) { Spec.Requires(xs != null && xs.All(x => x > 0)); Spec.Ensures((bool r) => r); return xs.All(x => x > 0); }

                [Verify] public static bool PositiveWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x > 0)); return xs.All(x => x >= 0); }
                [Verify] public static bool DebtWrong(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x < 0)); return xs.All(x => x < 0); }
                [Verify] public static bool FullWrong(List<Line> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x != null && x.Units > 0)); return xs.All(x => x!.Units > 0); }
                [Verify] public static bool NoList(int[] xs) { Spec.Ensures((bool r) => r || !r); return xs.All(x => x > 0); }

                [Verify] public static bool Outer(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r || !r); return xs.All(x => x > k); }
                [Verify] public static bool Big(List<Line> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Name == "big")); return xs.Any(x => x != null && x.Name == "big"); }

                [Verify] public static bool Empty(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r || !r); return xs.Any(); }
                [Verify] public static int First(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => true); return xs.FirstOrDefault(x => x > 0); }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles) => Array.ForEach(titles, t => Assert.AreEqual(status, Result(outDir, t).Status, t + ": " + Result(outDir, t).Reason));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Positive", "Debt", "Full", "Named", "Turned", "Fee", "Given");
        Is(ResultStatus.Refuted, "PositiveWrong", "DebtWrong", "FullWrong", "NoList");
        // No clause has the condition of the code, and a string literal in the condition is a new object for the model.
        Is(ResultStatus.Unknown, "Outer", "Big");
        // Nobody says that Any and FirstOrDefault did something wrong (ADR-74).
        Is(ResultStatus.Proven, "Empty", "First");
    }

    /// <summary>Any and Count of an array or a list, and searches through one: Count, First and FirstOrDefault with a condition (ADR-74). Every wrong rule stands beside the right one.</summary>
    [TestMethod]
    public async Task SearchesAreProvenAndRefuted() // issue 568
    {
        var fixture = Fixture.Create("Sought", """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Sought;

            public sealed class Line { public int Units; }
            public static class T
            {
                // Without a condition: the length.
                [Verify] public static bool Some(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any()); return xs.Any(); }
                [Verify] public static int Size(List<string> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count()); return xs.Count(); }
                [Verify] public static bool Filled(IReadOnlyList<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Count > 0); return xs.Any(); }
                [Verify] public static bool SomeWrong(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any()); return xs.Count() > 1; }

                // The number: what the rule says, its bounds, and a condition that names a parameter.
                [Verify] public static int Positive(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); return xs.Count(x => x > 0); }
                [Verify] public static int Turned(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); return xs.Count(x => !(x <= 0)); }
                [Verify] public static int Part(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0 && r <= xs.Count && (r == xs.Count) == xs.All(x => x > 0)); return xs.Count(x => x > 0); }
                [Verify] public static int AtLeast(IReadOnlyList<int> xs, int least) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x >= least) && (r > 0) == xs.Any(x => x >= least)); return xs.Count(x => x >= least); }
                [Verify] public static int Rest(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); return xs.Length - xs.Count(x => x <= 0); }
                [Verify] public static int Full(List<Line> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x != null && x.Units > 0)); return xs.Count(x => x != null && x.Units >= 1); }
                [Verify] public static int PositiveWrong(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); return xs.Count(x => x >= 0); }
                [Verify] public static int PartWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r < xs.Count || xs.Count == 0); return xs.Count(x => x > 0); }
                [Verify] public static int AtLeastWrong(int[] xs, int least) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x >= least)); return xs.Count(x => x > least); }

                // The first entry that meets a condition. Without one it is an exception or the default value.
                [Verify] public static int First(int[] xs) { Spec.Requires(xs != null && xs.Any(x => x > 0)); Spec.Ensures((int r) => r > 0 && xs.Any(x => x == r)); return xs.First(x => x > 0); }
                [Verify] public static Line FirstLine(List<Line> xs) { Spec.Requires(xs != null && xs.Any(x => x != null && x.Units > 5)); Spec.Ensures((Line r) => r != null && r.Units > 5); return xs.First(x => x != null && x.Units > 5); }
                [Verify] public static int OrZero(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => xs.Any(x => x > 0) ? r > 0 : r == 0); return xs.FirstOrDefault(x => x > 0); }
                [Verify] public static Line? OrNull(Line[] xs, int least) { Spec.Requires(xs != null); Spec.Ensures((Line? r) => r == null || r.Units >= least); return xs.FirstOrDefault(x => x != null && x.Units >= least); }
                [Verify] public static int Known(int[] xs) { Spec.Requires(xs != null && xs.All(x => x < 10)); Spec.Ensures((int r) => r < 10); return xs.FirstOrDefault(x => x > 3); }
                [Verify] public static int NoMatch(int[] xs) { Spec.Requires(xs != null && xs.Length > 0); Spec.Ensures((int r) => r > 0); return xs.First(x => x > 0); }
                [Verify] public static int FirstWrong(int[] xs) { Spec.Requires(xs != null && xs.Any(x => x > 0)); Spec.Ensures((int r) => r > 1); return xs.First(x => x > 0); }
                [Verify] public static int OrZeroWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r > 0); return xs.FirstOrDefault(x => x > 0); }
                [Verify] public static int NoList(int[] xs) { Spec.Ensures((int r) => r >= 0); return xs.Count(x => x > 0); }
                [Verify] public static int NoCondition(int[] xs, bool b) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0); Func<int, bool> f = b ? x => x > 0 : null!; return xs.Count(f); }

                // Right, and no proof is found: an array of the method itself, a second First, and an exception the rule names.
                [Verify] public static int Made(int a) { Spec.Ensures((int r) => r == (a > 0 ? 2 : 1)); return new[] { a, 5, -1 }.Count(x => x > 0); }
                [Verify] public static int Twice(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == 0); return xs.FirstOrDefault(x => x > 0) - xs.FirstOrDefault(x => x >= 1); }
                [Verify] public static int Declared(int[] xs) { Spec.Requires(xs != null); Spec.Throws<InvalidOperationException>(!xs.Any(x => x > 0)); Spec.Ensures((int r) => r > 0); return xs.First(x => x > 0); }

                // Outside the profile.
                [Verify] public static int Only(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => true); return xs.First(); }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles)
            => Assert.AreEqual("", string.Join("\n", titles.Select(t => Result(outDir, t)).Where(r => r.Status != status).Select(r => $"{r.Title}: {r.Status}, {r.Reason}")));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Some", "Size", "Filled", "Positive", "Turned", "Part", "AtLeast", "Rest", "Full", "First", "FirstLine", "OrZero", "OrNull", "Known");
        string[] wrong = ["SomeWrong", "PositiveWrong", "PartWrong", "AtLeastWrong", "FirstWrong", "OrZeroWrong"];
        Is(ResultStatus.Refuted, wrong);
        var source = await File.ReadAllLinesAsync(fixture.SourcePath);
        foreach (var name in wrong)
        {
            var found = Result(outDir, name).Counterexample!;
            Assert.AreEqual(Array.FindIndex(source, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1, found.Violated!.Line, name);
            Assert.Contains("xs", string.Join(", ", found.Args), name);
        }

        // An exception violates no clause; it is reported at the method.
        string[] throwing = ["NoMatch", "NoList", "NoCondition"];
        Is(ResultStatus.Refuted, throwing);
        foreach (var name in throwing)
        {
            Assert.Contains($"({Array.FindIndex(source, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1},", run.ToString().Split('\n').Single(l => l.Contains("SEL2001", StringComparison.Ordinal) && l.Contains(name, StringComparison.Ordinal)));
        }

        Assert.Contains("InvalidOperationException", Result(outDir, "NoMatch").Counterexample!.Actual);
        Assert.Contains("ArgumentNullException", Result(outDir, "NoList").Counterexample!.Actual);
        Assert.Contains("ArgumentNullException", Result(outDir, "NoCondition").Counterexample!.Actual);
        Is(ResultStatus.Unknown, "Made", "Twice", "Declared");
        Is(ResultStatus.Unsupported, "Only");
    }

    /// <summary>Several conditions in one rule, and conditions that name the call (ADR-73). Every wrong rule stands beside the right one.</summary>
    [TestMethod]
    public async Task ConditionsThatNameTheCallAreProvenAndRefuted() // issue 567
    {
        var fixture = Fixture.Create("Within", """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Selvage;

            namespace Within;

            public sealed class Line { public int Units; }
            public sealed class Limits { public int Max; }
            public sealed class Person { public string? Name; }
            public sealed class Shop
            {
                public int Least;
                [Verify] public bool Enough(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x >= Least)); return xs.All(x => x >= Least); }
                [Verify] public bool EnoughWrong(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x >= Least)); return xs.All(x => x > Least); }
            }
            public static class T
            {
                // Two different conditions in one rule.
                [Verify] public static bool Inside(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (xs.All(x => x > 0) && xs.All(x => x < 100))); return xs.All(x => x > 0) && xs.All(x => x < 100); }
                [Verify] public static bool Mixed(int[] xs, int[] ys) { Spec.Requires(xs != null && ys != null); Spec.Ensures((bool r) => r == (xs.Any(x => x < 0) || ys.All(y => y == 1))); return xs.Any(x => x < 0) || ys.All(y => y == 1); }
                [Verify] public static bool Follows(int[] xs) { Spec.Requires(xs != null && xs.All(x => x > 5)); Spec.Ensures((bool r) => r && xs.All(x => x > 3)); return true; }
                [Verify] public static bool InsideWrong(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (xs.All(x => x > 0) && xs.All(x => x < 100))); return xs.All(x => x > 0) && xs.All(x => x <= 100); }
                [Verify] public static bool FollowsWrong(int[] xs) { Spec.Requires(xs != null && xs.All(x => x > 3)); Spec.Ensures((bool r) => r && xs.All(x => x > 4)); return true; }

                // A condition that names a parameter, a field and the result.
                [Verify] public static bool Below(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x < k)); return xs.All(x => x < k); }
                [Verify] public static bool Lines(List<Line> xs, Limits limits) { Spec.Requires(xs != null && limits != null); Spec.Ensures((bool r) => r == xs.All(x => x != null && x.Units <= limits.Max)); return xs.All(x => x != null && x.Units <= limits.Max); }
                [Verify] public static int Bound(int[] xs, int k) { Spec.Requires(xs != null && xs.All(x => x <= k) && k < 1000); Spec.Ensures((int r) => xs.All(x => x < r)); return k + 1; }
                [Verify] public static bool BelowWrong(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x < k)); return xs.All(x => x <= k); }
                [Verify] public static int BoundWrong(int[] xs, int k) { Spec.Requires(xs != null && xs.All(x => x <= k) && k < 1000); Spec.Ensures((int r) => xs.All(x => x < r)); return k; }
                [Verify] public static bool LinesWrong(List<Line> xs, Limits limits) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == !xs.All(x => x != null && limits != null && x.Units <= limits.Max)); return !xs.All(x => x != null && x.Units <= limits.Max); }

                // The same with loops.
                [Verify] public static bool Loop(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x < k)); foreach (var x in xs) { if (x >= k) return false; } return true; }
                [Verify] public static bool Both(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (xs.All(x => x < k) && xs.All(x => x > 0))); for (var i = 0; i < xs.Length; i++) { if (xs[i] >= k || xs[i] <= 0) return false; } return true; }
                [Verify] public static bool LoopWrong(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x < k)); foreach (var x in xs) { if (x > k) return false; } return true; }

                // Without a proof that is found: the largest entry is known only from a loop that says so.
                [Verify] public static int Largest(int[] xs) { Spec.Requires(xs != null && xs.Length > 0); Spec.Ensures((int r) => xs.All(x => x <= r)); var m = xs[0]; for (var i = 1; i < xs.Length; i++) { if (xs[i] > m) m = xs[i]; } return m; }

                // What the method asks stands in the rule, and what follows from it beside it. Without the first, nothing connects the two.
                [Verify] public static int Chosen(int[] xs, int k) { Spec.Requires(xs != null && k >= 0); Spec.Ensures((int r) => r == (xs.All(x => x < k) ? k : -1) && (r == -1 || xs.All(x => x < r))); return xs.All(x => x < k) ? k : -1; }
                [Verify] public static bool Weaker(int[] xs, int k) { Spec.Requires(xs != null && k < 100); Spec.Ensures((bool r) => !r || xs.All(x => x < k + 1)); return xs.All(x => x <= k); }

                // Beside another comparison, and with an object that may be missing.
                [Verify] public static bool WithSame(int[] xs, int[] ys, int k) { Spec.Requires(xs != null && ys != null); Spec.Ensures((bool r) => r == (Spec.SameValues(xs, ys) && xs.All(x => x < k))); return Enumerable.SequenceEqual(xs, ys, EqualityComparer<int>.Create((a, b) => a == b)) && xs.All(x => x < k); }
                [Verify] public static bool Missing(int[] xs, Limits limits) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (limits != null && xs.Any(x => x > limits.Max))); return limits != null && xs.Any(x => x > limits.Max); }

                // Texts in a condition: a parameter, a literal, and literals that are numbers (ADR-71).
                [Verify] public static bool Named(List<Person> xs, string name) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Name == name)); return xs.Any(x => x != null && x.Name == name); }
                [Verify] public static bool Texts(Person[] xs) { Spec.Requires(xs != null && xs.All(x => x != null && x.Name == "17")); Spec.Ensures((bool r) => r && xs.All(x => x != null && x.Name != "-17" && x.Name != "north")); return true; }
                [Verify] public static bool NamedWrong(List<Person> xs, string name) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any(x => x != null && x.Name == name)); return xs.Any(x => x != null && x.Name != name); }
                [Verify] public static bool TextsWrong(Person[] xs) { Spec.Requires(xs != null && xs.All(x => x != null && x.Name != "north")); Spec.Ensures((bool r) => r && xs.All(x => x != null && x.Name != "17")); return true; }

                // The proof follows no exceptions and no invariant beside a comparison.
                [Verify] public static bool Throwing(int[] xs, int k) { Spec.Requires(xs != null); Spec.Throws<ArgumentException>(k < 0); Spec.Ensures((bool r) => r == xs.All(x => x < k)); if (k < 0) throw new ArgumentException(); return xs.All(x => x < k); }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles)
            => Assert.AreEqual("", string.Join("\n", titles.Select(t => Result(outDir, t)).Where(r => r.Status != status).Select(r => $"{r.Title}: {r.Status}, {r.Reason}")));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Enough", "Inside", "Mixed", "Follows", "Below", "Lines", "Bound", "Loop", "Both", "Chosen", "WithSame", "Missing", "Named", "Texts");
        Is(ResultStatus.Refuted, "EnoughWrong", "InsideWrong", "FollowsWrong", "BelowWrong", "BoundWrong", "LinesWrong", "LoopWrong", "NamedWrong", "TextsWrong");
        var source = await File.ReadAllLinesAsync(fixture.SourcePath);
        foreach (var name in new[] { "EnoughWrong", "InsideWrong", "FollowsWrong", "BelowWrong", "BoundWrong", "LoopWrong", "NamedWrong", "TextsWrong" })
        {
            var found = Result(outDir, name).Counterexample!;
            Assert.AreEqual(Array.FindIndex(source, l => l.Contains(" " + name + "(", StringComparison.Ordinal)) + 1, found.Violated!.Line, name);
            Assert.Contains("xs[0] = ", string.Join(", ", found.Args), name);
        }

        Assert.Contains("this.Least = ", string.Join(", ", Result(outDir, "EnoughWrong").Counterexample!.Args));
        Assert.Contains("limits = null", string.Join(", ", Result(outDir, "LinesWrong").Counterexample!.Args));
        Assert.Contains("NullReferenceException", Result(outDir, "LinesWrong").Counterexample!.Actual);
        Assert.Contains("xs[0] = 4", string.Join(", ", Result(outDir, "FollowsWrong").Counterexample!.Args));
        Assert.Contains("xs[0].Name = \"17\"", string.Join(", ", Result(outDir, "TextsWrong").Counterexample!.Args));
        Is(ResultStatus.Unknown, "Largest", "Weaker", "Throwing");
    }

    /// <summary>Questions to a set, a list and a dictionary for a key, in the code and in the rule (ADR-62).</summary>
    [TestMethod]
    public async Task QuestionsForAKeyAreProvenAndRefuted() // issue 117
    {
        var fixture = Fixture.Create("Keys", """
            using System;
            using System.Collections.Generic;
            using Selvage;

            namespace Keys;

            public enum Role { Guest, User, Admin }
            public sealed class Office
            {
                private readonly Dictionary<string, int> _known = [];
                private readonly HashSet<Role> _roles = [];
                [Verify] public int Of(string name) { Spec.Requires(_known != null && name != null); Spec.Ensures((int r) => _known.ContainsKey(name) ? r == _known[name] : r == -1); return _known.TryGetValue(name, out var v) ? v : -1; }
                [Verify] public bool May(Role role) { Spec.Requires(_roles != null); Spec.Ensures((bool r) => r == (_roles.Contains(role) || _roles.Contains(Role.Admin))); return _roles.Contains(Role.Admin) || _roles.Contains(role); }
                [Verify] public int OfWrong(string name) { Spec.Requires(_known != null && name != null); Spec.Ensures((int r) => _known.ContainsKey(name) ? r == _known[name] : r == -1); return _known.TryGetValue(name, out var v) ? v : 0; }
            }
            public sealed class Box { public HashSet<int> Set = []; }
            public static class Keyed
            {
                [Verify] public static long Item(IReadOnlyDictionary<int, long> map, int key) { Spec.Requires(map != null && map.ContainsKey(key)); Spec.Ensures((long r) => r == map[key]); return map[key]; }
                [Verify] public static bool Free(IReadOnlySet<string> taken, string name) { Spec.Requires(taken != null && name != null); Spec.Ensures((bool r) => r == (name != "admin" && !taken.Contains(name))); return name != "admin" && !taken.Contains(name); }
                [Verify] public static bool InList(List<int> list, int key) { Spec.Requires(list != null && list.Contains(3)); Spec.Ensures((bool r) => r == (key == 3 || list.Contains(key))); return key == 3 || list.Contains(key); }
                [Verify] public static bool NoKey(Dictionary<string, string> d, string? key) { Spec.Requires(d != null); Spec.Throws<ArgumentNullException>(key == null); Spec.Ensures((bool r) => r == d.ContainsKey(key!)); return d.ContainsKey(key!); }
                [Verify] public static int Kept(HashSet<int> set, int key) { Spec.Requires(set != null && set.Contains(5)); Spec.Ensures((int r) => set.Contains(r)); return set.Contains(key) ? key : 5; }
                [Verify] public static bool Before(Box b, HashSet<int> s) { Spec.Requires(b != null && b.Set != null && s != null); Spec.Ensures((bool r) => b.Set.Contains(4) == r); b.Set = s; return s.Contains(4); }
                [Verify] public static int Members(HashSet<int> set, int n)
                {
                    Spec.Requires(set != null && n >= 0 && n <= 100);
                    Spec.Ensures((int r) => r >= 0 && r <= n);
                    var count = 0;
                    for (var i = 0; i < n; i++)
                    {
                        Spec.Invariant(() => i >= 0 && i <= n && count >= 0 && count <= i);
                        Spec.Decreases(() => n - i);
                        if (set.Contains(i)) count++;
                    }

                    return count;
                }

                // issue 565
                [Verify] public static int OrZero(Dictionary<int, int> map, int key) { Spec.Requires(map != null); Spec.Ensures((int r) => map.ContainsKey(key) ? r == map[key] : r == 0); return map.GetValueOrDefault(key); }
                [Verify] public static long OrOther(IReadOnlyDictionary<string, long> map, string key) { Spec.Requires(map != null && key != null); Spec.Ensures((long r) => map.ContainsKey(key) ? r == map[key] : r == 7); return map.GetValueOrDefault(key, 7); }
                [Verify] public static long OrOtherWrong(IReadOnlyDictionary<string, long> map, string key) { Spec.Requires(map != null && key != null); Spec.Ensures((long r) => map.ContainsKey(key) ? r == map[key] : r == 7); return map.GetValueOrDefault(key); }
                [Verify] public static int NoMap(Dictionary<int, int>? map, int key) { Spec.Throws<ArgumentNullException>(map == null); Spec.Ensures((int r) => true); return map!.GetValueOrDefault(key); }

                [Verify] public static bool FreeWrong(IReadOnlySet<string> taken, string name) { Spec.Requires(taken != null && name != null); Spec.Ensures((bool r) => r == (name != "admin" && !taken.Contains(name))); return !taken.Contains(name); }
                [Verify] public static int Missing(Dictionary<int, int> map, int key) { Spec.Requires(map != null); Spec.Ensures((int r) => true); return map[key]; }
                [Verify] public static bool BeforeWrong(Box b, HashSet<int> s) { Spec.Requires(b != null && b.Set != null && s != null); Spec.Ensures((bool r) => r == Spec.Old(b.Set.Contains(4))); b.Set = s; return s.Contains(4); }
                [Verify] public static bool TextsWrong(List<string> list, string key) { Spec.Requires(list != null && key != null); Spec.Ensures((bool r) => r == list.Contains(key)); return list.Count > 0; }

                [Verify] public static bool Null(HashSet<string> set) { Spec.Requires(set != null); Spec.Ensures((bool r) => r || !r); return set.Contains(null!); }
                [Verify] public static bool Entry(List<int> list) { Spec.Requires(list != null && list.Count == 1); Spec.Ensures((bool r) => r); return list.Contains(list[0]); }

                [Verify] public static bool Add(HashSet<int> set) { Spec.Requires(set != null); Spec.Ensures((bool r) => true); return set.Add(1); }
                [Verify] public static string Text(Dictionary<int, string> map, int key) { Spec.Requires(map != null && map.ContainsKey(key)); Spec.Ensures((string r) => true); return map[key]; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        void Is(ResultStatus status, params string[] titles) => Array.ForEach(titles, t => Assert.AreEqual(status, Result(outDir, t).Status, t + ": " + Result(outDir, t).Reason));

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Is(ResultStatus.Proven, "Of", "May", "Item", "Free", "InList", "NoKey", "Kept", "Before", "Members", "OrZero", "OrOther", "NoMap");
        Is(ResultStatus.Refuted, "OfWrong", "FreeWrong", "Missing", "BeforeWrong", "TextsWrong", "OrOtherWrong");
        // What a set says about null is not described, and neither is that a list has its own entries.
        Is(ResultStatus.Unknown, "Null", "Entry");
        Is(ResultStatus.Unsupported, "Add", "Text");
    }

    // issue 467
    /// <summary>A rule can ask whether any set or dictionary is there, also one whose keys the model has no numbers for.</summary>
    [TestMethod]
    public async Task WhetherASetOrADictionaryIsThereIsProvenAndRefuted()
    {
        var fixture = Fixture.Create("Registers", """
            using System;
            using System.Collections.Generic;
            using Selvage;

            namespace Registers;

            public sealed class Register(Dictionary<Guid, int>? ids, HashSet<string>? names)
            {
                private readonly Dictionary<Guid, int>? _ids = ids;
                private readonly HashSet<string>? _names = names;
                [Verify] public bool HasIds() { Spec.Ensures((bool r) => r == (_ids != null)); return _ids != null; }
                [Verify] public bool HasNames() { Spec.Ensures((bool r) => r == (_names != null)); return _names != null; }
                [Verify] public bool HasIdsWrong() { Spec.Ensures((bool r) => r == (_ids == null)); return _ids != null; }
                [Verify] public bool HasNamesWrong() { Spec.Ensures((bool r) => r); return _names != null; }
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "HasIds").Status, run.ToString());
        Assert.AreEqual(ResultStatus.Proven, Result(outDir, "HasNames").Status, run.ToString());
        Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "HasIdsWrong").Status, run.ToString());
        Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "HasNamesWrong").Status, run.ToString());
        StringAssert.Contains(run.Out, "this._ids = ");
        StringAssert.Contains(run.Out, "this._names = null");
    }

    /// <summary>
    /// Twelve branches one after the other (ADR-59), each in one of the shapes that <c>ProgramPaths</c> counts as one path: a proof that followed them would have 4096. What the sides
    /// store decides about the rule, so a side that stores the wrong value is refuted, and so is a bound that is one too low.
    /// </summary>
    // issue 172
    [TestMethod]
    public async Task SidesOfABranchThatOnlyComputeMeetAgain()
    {
        static string Steps(string step) => string.Concat(Enumerable.Range(1, 12).Select(k => string.Format(CultureInfo.InvariantCulture, step, k, 1 << (k - 1)) + " "));
        const string Points = """
            if (a > 0) r += 1;
            if (b > 0) r += 2;
            if (a > 10) r += 4;
            if (b > 10) r += 8;
            if (a > 20) r += 16;
            if (b > 20) r += {0};
            if (a > 30) r += 64;
            return r;
            """;
        var fixture = Fixture.Create("Book", $$"""
            using Selvage;

            namespace Book;

            public static class Points
            {
                [Verify]
                public static int Seven(int a, int b)
                {
                    Spec.Ensures((int r) => r >= 0 && r <= 127);
                    var r = 0;
                    {{Points.Replace("{0}", "32", StringComparison.Ordinal)}}
                }

                [Verify]
                public static int Low(int a, int b)
                {
                    Spec.Ensures((int r) => r >= 0 && r <= 126);
                    var r = 0;
                    {{Points.Replace("{0}", "32", StringComparison.Ordinal)}}
                }

                [Verify]
                public static int Wrong(int a, int b)
                {
                    Spec.Ensures((int r) => r >= 0 && r <= 127);
                    var r = 0;
                    {{Points.Replace("{0}", "33", StringComparison.Ordinal)}}
                }

                [Verify]
                public static int NoElse(int a, int b)
                {
                    Spec.Ensures((int r) => r >= 0 && r <= 4095);
                    var r = 0;
                    {{Steps("if ((a + b) % ({0} + 1) == 0) r += {1};")}}
                    return r;
                }

                [Verify]
                public static int TwoSides(int a, int b)
                {
                    Spec.Requires(a >= 0 && a <= 50);
                    Spec.Ensures((int r) => r >= 0 && r <= 50);
                    var r = 0;
                    {{Steps("if (b > {0}) r = a; else r = {0};")}}
                    return r;
                }

                [Verify]
                public static long Chosen(int a, long b)
                {
                    Spec.Ensures((long r) => r >= 12 && r <= 24);
                    var r = 0L;
                    {{Steps("r += b > {0} ? 2 : 1;")}}
                    return r;
                }

                [Verify]
                public static int Unsigned(uint a, int b)
                {
                    Spec.Ensures((int r) => r >= 0 && r <= 4095);
                    var r = 0;
                    {{Steps("if (a > {0}u) r += {1};")}}
                    return r;
                }

                [Verify]
                public static int Exact(int a, int b)
                {
                    Spec.Ensures((int r) => r == {{string.Join(" + ", Enumerable.Range(1, 12).Select(k => $"(b > {k} ? {k} : 0)"))}});
                    var r = 0;
                    {{Steps("if (b > {0}) r += {0};")}}
                    return r;
                }

                [Verify]
                public static int Index(bool a, bool b)
                {
                    Spec.Ensures((int r) => r == (a ? 4 : 7));
                    var all = new int[3];
                    all[0] = 4;
                    all[2] = 7;
                    var at = a ? 0 : 2;
                    return all[at];
                }
            }
            """);

        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var title in new[] { "Seven", "NoElse", "TwoSides", "Chosen", "Unsigned", "Exact", "Index" })
        {
            var result = Result(outDir, title);
            Assert.AreEqual(ResultStatus.Proven, result.Status, title + ": " + result.Reason);
        }

        Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "Low").Status);
        Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "Wrong").Status);
        Assert.IsTrue(run.Out.Split('\n').Where(l => l.Contains("SEL2001", StringComparison.Ordinal)).All(l => l.Contains("a = ", StringComparison.Ordinal) && l.Contains("b = ", StringComparison.Ordinal)), run.Out);
    }

    /// <summary>What is said once at the class: proven without a repetition in the methods, and of no use to anybody once one method breaks it.</summary>
    [TestMethod]
    public async Task TheRuleOfAClassHoldsOnlyIfEveryWriterKeepsIt() // issue 354
    {
        static Fixture Of(string name, string more = "", string check = "balance < 0") => Fixture.Create(name, $$"""
            using System;
            using Selvage;

            namespace Bank;

            public sealed class Account
            {
                private long _balance;
                private readonly string _owner;
                private int? _limit;

                private void Holds()
                {
                    Spec.Always(_balance >= 0L);
                    Spec.Always(_owner != null && (!_limit.HasValue || _limit.Value > 0));
                }

                [Verify]
                public Account(string owner, long balance)
                {
                    Spec.Throws<ArgumentNullException>(owner == null);
                    Spec.Throws<ArgumentOutOfRangeException>(owner != null && balance < 0);
                    if (owner == null) throw new ArgumentNullException(nameof(owner));
                    if ({{check}}) throw new ArgumentOutOfRangeException(nameof(balance));
                    _owner = owner;
                    _balance = balance;
                }

                public Account(string owner) : this(owner ?? "", 0) { }

                public int Limit { init => _limit = value > 0 ? value : null; }

                [Verify]
                public void Withdraw(long amount)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(amount < 0 || amount > _balance);
                    Spec.Ensures(() => _balance == Spec.Old(_balance) - amount);
                    if (amount < 0 || amount > _balance) throw new ArgumentOutOfRangeException(nameof(amount));
                    _balance -= amount;
                }

                [Verify]
                public long Available(long most)
                {
                    Spec.Requires(most >= 0);
                    Spec.Ensures((long r) => r >= 0);
                    return Math.Min(most, _balance);
                }

                [Verify]
                private long Hidden() { Spec.Ensures((long r) => r >= {{(more == "" ? "long.MinValue" : "0")}}); return _balance; }

                {{more}}
            }

            public static class Other { [Verify] public static int Same(int n) { Spec.Ensures((int r) => r == n); return n; } }
            """);

        const string First = "Account (constructor)";
        var good = Of("AlwaysGood");
        var outDir = good.NewOut();
        var run = await good.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Fulfilled, run.ExitCode, run.ToString());
        Assert.HasCount(7, E2E.ReadResult(outDir).Results);

        // The constructor lets a debt through. It is refuted where it stands, and what relied on the class is open, but nothing else.
        var bad = Of("AlwaysBad", check: "balance < -5");
        outDir = bad.NewOut();
        run = await bad.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        var results = E2E.ReadResult(outDir).Results;
        var broken = results.Single(r => r.Status == ResultStatus.Refuted);
        Assert.AreEqual(First, broken.Title);
        CollectionAssert.AreEqual(new[] { "Hidden", "Same" }, results.Where(r => r.Status == ResultStatus.Proven).Select(r => r.Title).Order(StringComparer.Ordinal).ToArray());
        Assert.IsTrue(results.Where(r => r.Title is "Withdraw" or "Available" or "set_Limit").All(r => (r.Status, r.Code) == (ResultStatus.Unknown, Codes.ClassRuleOpen)));
        Assert.Contains("balance = -", run.Out);

        // A writer outside the model, one that refuses after the write, and a private method, whose rule does not start from the class.
        foreach (var (name, more, writer) in new[]
        {
            ("AlwaysOutside", "public void Tell() { Console.WriteLine(_owner); _balance = 1; }", (ResultStatus?)ResultStatus.Unsupported),
            ("AlwaysLate", "[Verify] public void Tell(long v) { Spec.Throws<InvalidOperationException>(v < 0); _balance = v; if (v < 0) throw new InvalidOperationException(); }", ResultStatus.Unknown),
        })
        {
            var fixture = Of(name, more);
            outDir = fixture.NewOut();
            run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
            Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
            Assert.AreEqual(writer, Result(outDir, "Tell").Status, Result(outDir, "Tell").Reason);
            Assert.AreEqual((ResultStatus.Unknown, Codes.ClassRuleOpen), (Result(outDir, "Available").Status, Result(outDir, "Available").Code), Result(outDir, "Available").Reason);
            Assert.AreEqual(ResultStatus.Refuted, Result(outDir, "Hidden").Status);
            Assert.AreEqual(ResultStatus.Proven, Result(outDir, "Same").Status);
            Assert.IsFalse(E2E.ReadResult(outDir).Released);
        }
    }
}
