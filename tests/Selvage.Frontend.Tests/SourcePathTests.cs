namespace Selvage.Frontend.Tests;

/// <summary>
/// The paths named for an open rule. For concrete inputs exactly one path has to be taken, and it has to be the one on which the
/// independent evaluation of the source text in <see cref="SourceTrace"/> leaves the method.
/// </summary>
[TestClass]
public sealed class SourcePathTests
{
    private const string Source = """
        using System;
        using Selvage;
        public enum Mode { Open, Closed }
        public static class Values
        {
            public static long Nested(long a, long b)
            {
                Spec.Requires(a > -100L);
                const long Limit = 3L;
                ;
                if (a > Limit && b != 0L)
                {
                    if (b > a) { return 1L; }
                }
                else if (a == 0L || b == 2L) return 2L;
                return 3L;
            }

            public static long Followed(long a, long b)
            {
                long c = a + 1L, d = c;
                a = b;
                if (a > d) return 1L;
                if (c == 2L) return 2L;
                return 3L;
            }

            public static long Statement(long a, long b)
            {
                switch (a)
                {
                    case 1L: return 1L;
                    case 2L:
                    case > 5L and < 9L when b > 0L: break;
                    case 3L or 4L:
                        if (b == 0L) break;
                        return 2L;
                    default:
                    case 7L: return 3L;
                    case <= -2L: return 4L;
                }
                return 5L;
            }

            public static long WithoutDefault(long a, long b)
            {
                switch (a)
                {
                    case 1L: return 1L;
                    case >= 5L: b = 0L; break;
                }
                if (b == 0L)
                    return 2L;
                return 3L;
            }

            public static long Expression(long a, long b)
                => a switch
                {
                    1L or 2L => 1L,
                    not (> 0L) => b > 0L
                        ? 2L
                        : 3L,
                    3L when b == 1L => 4L,
                    _ => (long)(b < 0L
                        ? 5
                        : 6),
                };

            public static long Enums(Mode mode, long b)
            {
                if (mode == Mode.Closed) return 1L;
                return b > 0L
                    ? 2L
                    : 3L;
            }

            public static long Partial(long a, long b) => a switch
            {
                1L => 1L,
                2L => b,
            };

            public static void Nothing(long a) { if (a > 0L) { return; } }

            public static long Throws(long a)
            {
                if (a > 0L) throw new ArgumentException();
                return a > -5L ? a : throw new ArgumentException();
            }

            public static long Loop(long a)
            {
                if (a > 0L) { for (var i = 0; i < 1; i++) { } }
                return a;
            }

            public static long Straight(long a) => a;

            public static long Unknown(long a, long b)
            {
                Action change = () => b = 2L;
                if (a > 0L)
                {
                    a++;
                    if (a > 5L) return 1L;
                }
                else if (a > -5L)
                {
                    b = 3L;
                    change();
                    if (b == 3L) return 2L;
                }
                else if (a > -10L)
                {
                    Increase(ref a);
                    if (a == 0L) return 3L;
                }
                else if (a > -20L)
                {
                    a += 2L;
                    if (a == 0L) return 4L;
                }
                return 5L;
            }

            public static long Halves(int? q) { if (q > 0.5m) return 1L; return 2L; }
            public static long Calls(long a)
            {
                if (Math.Abs(a) > 3L) return 1L;
                return 2L;
            }

            public static long UnknownLabel(object o, long a)
            {
                if (a > 0L)
                {
                    switch (a) { case var other when other > 3L: return 1L; }
                }
                else if (a > -5L)
                {
                    switch (o) { case null: return 2L; }
                }
                else
                {
                    switch (a) { case -7L when Math.Abs(a) > 3L: return 3L; }
                }
                return 4L;
            }

            private static void Increase(ref long value) => value++;
        }

        public sealed class Box
        {
            private long _count;
            public Mode Mode;
            public Box? Next { get; private set; }
            public long Total { get { _count++; return _count; } }

            public int Shared(Box? other)
            {
                if (other is null) { return 1; }
                if (other == this) { return 2; }
                if (other.Mode == Mode.Closed && other.Next != null) { return 3; }
                return 4;
            }

            public int Before(Box other)
            {
                var count = _count;
                var open = other._count > 0L;
                other._count = 7L;
                if (count == 1L) return 1;
                if (open) return 2;
                return 3;
            }

            public int Chosen(int[] a, int k)
            {
                if (a[k] == 1) return 1;
                System.Array.Clear(a, 0, 1);
                if (a[k] == 1) return 2;
                return 3;
            }

            public int Written(Box other)
            {
                if (_count == 1L) return 1;
                other._count = 7L;
                if (_count == 7L) return 2;
                return 3;
            }

            public int Called(Box other)
            {
                if (_count == 1L) return 1;
                other.Add();
                if (_count == 7L) return 2;
                return 3;
            }

            public int Read(Box other)
            {
                if (_count == 1L) return 1;
                var total = other.Total;
                if (_count == 7L) return 2;
                return 3;
            }

            public int Replaced(Box other)
            {
                if (_count == 1L) return 1;
                other = this;
                if (other._count == 7L) return 2;
                return 3;
            }

            private void Add() { _count++; }
        }
        """;

    private static readonly IrField Count = new("Box", "_count"), Mode = new("Box", "Mode"), Next = new("Box", "<Next>k__BackingField");

    private static IrObject Box(int id, long count = 0, int mode = 0, IrObject? next = null)
        => new(id, "Box") { Fields = { [Count] = IrValue.Of(count), [Mode] = IrValue.Of(mode), [Next] = next } };

    private static (SourceTrace Trace, IrRule Rule) Method(string type, string name)
    {
        var compilation = TestSources.Compile(Source);
        var method = TestSources.Method(compilation, type, name);
        var slots = method.Parameters.Any(p => p.Type.SpecialType == SpecialType.System_Object);
        var target = slots ? new IrTarget("A", type, name, false, [IrSlot.Class("System.Object"), IrSlot.Of(IrType.Int64)], IrSlot.Of(IrType.Int64)) : ContractBinder.TargetOf(method)!;
        return (SourceTrace.For(method, compilation)!, new IrRule("I01", target, null, IrExpr.Bool(true), target.IsScalar ? null : []));
    }

    /// <summary>The ends of the tree of paths: those that leave the method, and those that are not followed further.</summary>
    private static List<SourcePath> Ends(SourcePath path) => path.Branches() is { Count: > 0 } branches ? branches.SelectMany(Ends).ToList() : [path];

    private static bool Takes(SourcePath path, IrRule rule, IReadOnlyList<object?> arguments)
    {
        var part = path.Restrict(rule, rule.Ensures);
        Assert.IsEmpty(IrTypeChecker.Check(part));
        return part.Requires is null || IrEvaluator.Evaluate(part.Requires, IrCall.Entered(arguments).Read(part), null).IsTrue;
    }

    private static string Text(SourcePath path) => string.Join("; ", path.Steps.Select(s => $"{s.Place.Text} {s.Outcome}")) + (path.End is { } end ? " -> " + end.Text : "");

    [TestMethod]
    [DataRow("Nested", 0)]
    [DataRow("Followed", 0)]
    [DataRow("Statement", 0)]
    [DataRow("WithoutDefault", 1, DisplayName = "WithoutDefault: b is 0 after the second case")]
    [DataRow("Expression", 0)]
    [DataRow("Enums", 0)]
    public void EveryInputTakesExactlyThePathOnWhichItLeavesTheMethod(string name, int impossible)
    {
        var (trace, rule) = Method("Values", name);
        var ends = Ends(trace.Paths(rule));
        var reached = new HashSet<SourcePath>();
        for (var a = -4; a <= 10; a++)
        {
            for (var b = -3; b <= 12; b++)
            {
                object?[] arguments = [rule.Target.Parameters[0] == IrType.Int32 ? IrValue.Of(a) : IrValue.Of((long)a), IrValue.Of((long)b)];
                var path = ends.Single(p => Takes(p, rule, arguments));
                reached.Add(path);
                var value = trace.Leaves(arguments, true)!;
                Assert.IsNotNull(path.End, $"({a}, {b}): {Text(path)}");
                Assert.IsTrue(path.End.Line >= value.Line && value.Text.Contains(path.End.Text, StringComparison.Ordinal), $"({a}, {b}): {Text(path)}, but the method leaves at {value.Text}");
            }
        }

        Assert.HasCount(ends.Count - impossible, reached, "Every other path is one that some input takes.");
    }

    [TestMethod]
    public void PathsOfAMethodOnObjectsReadTheFieldsBeforeTheCall()
    {
        var self = Box(1);
        foreach (var (name, other, expected) in new (string, IrObject?, string)[]
                 {
                     ("Shared", null, "1"), ("Shared", self, "2"), ("Shared", Box(2, mode: 1, next: self), "3"), ("Shared", Box(2, mode: 1), "4"), ("Shared", Box(2), "4"),
                     ("Before", Box(2, count: 1), "2"), ("Before", Box(2), "3"),
                 })
        {
            var (trace, rule) = Method("Box", name);
            Assert.AreEqual(expected, Ends(trace.Paths(rule)).Single(p => Takes(p, rule, [self, other])).End!.Text);
        }
    }

    [TestMethod]
    public void ObservationsOfTheRuleKeepTheirPositions()
    {
        var (trace, empty) = Method("Box", "Shared");
        var isNull = IrObservation.IsNull(new IrPlace(1, [], true));
        var count = IrObservation.Value(new IrPlace(0, [Count], true), IrType.Int64);
        var requires = IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Param(0, IrType.Int64), IrExpr.Int64(0));
        var rule = new IrRule("I01", empty.Target, requires, IrExpr.Bool(true), [count, isNull]);

        var part = trace.Paths(rule).Branches()[0].Restrict(rule, IrExpr.Bool(false));

        CollectionAssert.AreEqual(new[] { count, isNull }, part.Observed.ToArray());
        Assert.AreSame(requires, part.Requires!.Children[0], "The precondition of the rule stays part of it.");
        Assert.AreEqual(1, part.Requires.Children[1].Index);
        Assert.AreEqual("false", part.Ensures.Value);
        Assert.AreSame(requires, trace.Paths(rule).Restrict(rule, rule.Ensures).Requires, "Before the first decision nothing is added.");
    }

    [TestMethod]
    public void PathNamesItsDecisionsAndItsEnd()
    {
        static string[] Paths(string name)
        {
            var (trace, rule) = Method("Values", name);
            return Ends(trace.Paths(rule)).Select(Text).ToArray();
        }

        CollectionAssert.AreEqual(new[] { "a > 0L is true -> return;", "a > 0L is false" }, Paths("Nothing"));
        CollectionAssert.AreEqual(new[] { "a > 0L is true -> throw new ArgumentException();", "a > 0L is false; a > -5L is true -> a", "a > 0L is false; a > -5L is false -> throw new ArgumentException()" }, Paths("Throws"));
        CollectionAssert.AreEqual(new[] { "1L is matched -> 1L", "2L is matched -> b", "a matches no case" }, Paths("Partial"));
        CollectionAssert.AreEqual(new[] { " -> a" }, Paths("Straight"));
        CollectionAssert.Contains(Paths("WithoutDefault"), "a matches no case; b == 0L is true -> 2L");
        CollectionAssert.Contains(Paths("Statement"), "default: is matched -> 3L");
    }

    /// <summary>What cannot be followed ends the path. It is never described with a value the code has since changed.</summary>
    [TestMethod]
    [DataRow("Values", "Loop", "a > 0L is true|a > 0L is false -> a")]
    [DataRow("Values", "Calls", "")]
    [DataRow("Values", "Halves", "", DisplayName = "issue 469: an int? beside a decimal")]
    [DataRow("Values", "Unknown", "a > 0L is true|a > 0L is false; a > -5L is true|a > 0L is false; a > -5L is false; a > -10L is true|a > 0L is false; a > -5L is false; a > -10L is false; a > -20L is true|a > 0L is false; a > -5L is false; a > -10L is false; a > -20L is false -> 5L")]
    [DataRow("Values", "UnknownLabel", "a > 0L is true|a > 0L is false; a > -5L is true|a > 0L is false; a > -5L is false")]
    [DataRow("Box", "Chosen", "a[k] == 1 is true -> 1|a[k] == 1 is false", DisplayName = "issue 580: an entry is not read after it changed")]
    [DataRow("Box", "Written", "_count == 1L is true -> 1|_count == 1L is false")]
    [DataRow("Box", "Called", "_count == 1L is true -> 1|_count == 1L is false")]
    [DataRow("Box", "Read", "_count == 1L is true -> 1|_count == 1L is false")]
    [DataRow("Box", "Replaced", "_count == 1L is true -> 1|_count == 1L is false")]
    public void PathEndsWhereTheCodeCannotBeFollowed(string type, string name, string expected)
    {
        var (trace, rule) = Method(type, name);
        Assert.AreEqual(expected, string.Join("|", Ends(trace.Paths(rule)).Select(Text)));
    }
}
