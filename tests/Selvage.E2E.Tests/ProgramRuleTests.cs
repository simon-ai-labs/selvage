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
        var altered = hull.Replace("(some 0x02", "(some 0x12", StringComparison.Ordinal);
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

    /// <summary>Rules about the start and the end of a string (ADR-48): what follows from an answer, texts of the rule that the code does not name, and what the model does not connect.</summary>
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

    /// <summary>Lists in fields and behind an interface, and the exceptions of reading an entry (ADR-49).</summary>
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

    /// <summary>
    /// Twelve branches one after the other (ADR-47), each in one of the shapes that <c>ProgramPaths</c> counts as one path: a proof that followed them would have 4096. What the sides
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
}
