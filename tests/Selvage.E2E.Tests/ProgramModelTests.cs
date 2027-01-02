using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Selvage.Cli.Identity;
using Selvage.Frontend.Binding;

namespace Selvage.E2E.Tests;

/// <summary>
/// The model of programs (ADR-05) against the .NET runtime. Methods with local variables, switches, objects, calls, virtual calls and
/// lambdas are compiled with and without optimization. The runtime and Lean run each of them on the same inputs; every result and every
/// exception must agree. This is the check of what no proof covers: the semantics and the tables the extractor writes.
/// </summary>
[TestClass]
public sealed class ProgramModelTests
{
    private const string Classes = """
        using System;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Wide : long { A, B = 5000000000 }
        public class Cell
        {
            public int A; public long B; public bool C; public Tone T; public Wide W; public Cell Next;
            public Cell() { A = 1; }
            public Cell(int a, Cell next) { A = a; Next = next; }
            public int Twice { get; set; }
            public virtual int Kind() => 10;
            public virtual int Mixed(int x) => unchecked(Kind() + x);
            public int Sum() => checked(A + (Next == null ? 0 : Next.A));
            public Cell Add(int d) { A = checked(A + d); return this; }
        }
        public class Sub : Cell
        {
            public int Extra = 4;
            public Sub() : base(3, null) { }
            public override int Kind() => 20;
            public new int Sum() => 99;
        }
        public sealed class Last : Sub
        {
            public override int Kind() => checked(base.Kind() + Extra);
            public override int Mixed(int x) => unchecked(x - Kind());
        }
        public class Hides : Sub { public new virtual int Kind() => 77; }
        public sealed class Deep : Hides { public override int Kind() => 88; }
        public sealed record Coin(long Cents) { public Coin Half() => this with { Cents = unchecked(Cents - 5L) }; }
        public abstract class Shape { public abstract long Area(int n); public long Double(int n) => checked(Area(n) + Area(n)); }
        public sealed class Square : Shape { public override long Area(int n) => checked((long)n + n); }
        public sealed class Bar(long width) : Shape { public override long Area(int n) => checked(width - n); }
        public delegate int Pick(int a, bool b);
        public sealed class Slot { public string Text; public int? N; public Tone? T; public long? Wide { get; set; } public byte? Small; public bool? Flag; }
        public readonly record struct Money(long Cents, bool Net, Tone Tone) { public Money Plus(Money o) => new(checked(Cents + o.Cents), Net && o.Net, Tone); public bool Less(Money o) => Cents < o.Cents; public static Money Of(long c) => new(c, true, Tone.Mid); public Money Twice() => Plus(new Money(Cents, Net, Tone.Low)); }
        public readonly record struct Label(string Name, int Rank) { public bool Is(string name) => Name == name; public Label Up() => new(Name, unchecked(Rank + 1)); }
        public class Res : IDisposable { public Cell Log; public int Id; public Res(Cell log, int id) { if (id < 0) throw new ArgumentException("id"); Log = log; Id = id; } public virtual void Dispose() { Log.A = unchecked(Log.A * 10 + Id); if (Id == 100) throw new InvalidOperationException(); } }
        public sealed class Quiet : Res { public Quiet(Cell log) : base(log, 1) { } public override void Dispose() { Log.B = 5; } }
        public class Oops : OverflowException { }
        public sealed class Fault(string text) : Exception(text); public class Wrong(string text, Exception inner) : InvalidOperationException(text, inner); public sealed class Counted : Wrong { public int Code; public Counted(int a) : base("counted", null) { Code = checked(a + 1); } }
        public sealed class Pole : Shape { public static readonly Pole North = new Pole(); public static readonly Shape South = new Pole(); public override long Area(int n) => checked(n * 3L); }
        public static class Table
        {
            public static readonly int Limit = 5; public static readonly Cell Root = new Sub(); public static readonly Cell Other = new Cell(1, Root); public static readonly object Gate = new object(), Thing = new Sub();
            public static readonly System.Collections.Generic.Dictionary<string, Func<int, int>> Rules = new(StringComparer.Ordinal) { ["a"] = x => x + 1, ["a"] = x => int.Parse("1"), [""] = null };
            public static readonly System.Collections.Generic.Dictionary<Tone, Cell> Cells = new() { [Tone.High] = new Cell(Limit, Other), [Tone.High] = null }; public static readonly System.Collections.Generic.HashSet<string> Names = new(StringComparer.Ordinal);
            public static readonly System.Collections.Generic.List<Cell> Row = new(); public static readonly System.Threading.Lock Lock = new(); public static readonly Func<int, int> Less = x => x - 1; public static readonly long After = -6;
        }
        public readonly struct Half { public readonly int A; public readonly int B; public Half(int a) { A = 1; B = checked(a + a); } }
        public struct Open { public int A; public int? N; public Open(int a) { A = a; N = a > 3 ? a : null; } public int Sum() => unchecked(A + (N ?? 1)); }
        """;

    private const string Methods = """
            static int Plus(int a, int b) => checked(a + b);
            static int Pair(int a, bool b) => b ? a : unchecked(-a);
            public static long Locals(long a, long b) { var t = a; t += b; var u = unchecked(t - 1); a = u; return checked(a + t); }
            public static int Jump(int a) { switch (a) { case 0: return 5; case 1: case 2: return 6; case 3: a = 9; break; case 4: return -1; default: return a; } return unchecked(a + a); }
            public static int Sparse(int a) => a switch { int.MinValue => 1, -1 => 2, 100 => 3, > 1000 => 4, >= 5 and < 9 => 5, _ => 6 };
            public static bool Range(long a) => a is > -5 and <= 100 or long.MaxValue;
            public static int Narrow(long a) => unchecked((int)a);
            public static int NarrowChecked(long a) => checked((int)a);
            public static long Negate(long a) => unchecked(-a);
            public static int NegateChecked(int a) => checked(-a);
            public static long Times(int a, int b) => checked((long)a * b);
            public static int Fields(int a, bool b) { var c = new Cell { A = a, C = b, B = 7 }; c.Next = c; c.Next.A = unchecked(c.A + 1); return c.C ? c.A : (int)c.Next.B; }
            public static int Fresh() { var c = new Cell(); return c.A + (c.C ? 1 : 0) + (int)c.B + (c.Next == null ? 100 : 0) + (int)c.T; }
            public static int Null(bool b) { Cell c = b ? new Cell() : null; return c.A; }
            public static int NullCall(bool b) { Cell c = b ? new Cell() : null; return c.Sum(); }
            public static void Store(bool b, int a) { Cell c = b ? new Cell() : null; c.A = a; }
            public static int Coalesce(bool b) { Cell c = b ? new Cell(8, null) : null; return c?.A ?? -8; }
            public static bool Same(bool b) { var c = new Cell(); var d = b ? c : new Cell(); return c == d; }
            public static int Virtual(int a) { Cell c = a switch { 0 => new Cell(), 1 => new Sub(), 2 => new Last(), 3 => new Hides(), _ => new Deep() }; return checked(c.Kind() * 1000 + c.Mixed(a) + c.Sum()); }
            public static int Hidden(bool b) { Hides h = b ? new Deep() : new Hides(); return h.Kind() - ((Cell)h).Kind(); }
            public static long Shapes(int a, bool b) { Shape s = b ? new Square() : new Bar(50L); return s.Double(a); }
            public static int Finally(int a) { int x = 1; try { x = checked(a + 1); } finally { x = unchecked(x * 3); } return x; }
            public static int FinallyTwice(int a, int b) { int x = 0; try { x = checked(a * 2); } finally { x = x - 1; } try { if (b > 3) throw new System.ArgumentException(); x = checked(x + b); } finally { x = -x; } return x; }
            static int Cleans(int a) { int x = 0; try { x = 7 / a; } finally { x = x << 1; } return x; }
            public static int FinallyCalled(int a) => unchecked(Cleans(a) + 1);
            static readonly int Seven = 7; static readonly long Minus = -5; static readonly ulong Huge = 18446744073709551615; static readonly bool Yes = true; static readonly Tone Low = Tone.High; static readonly byte Small = 200; static readonly string Two = "two";
            public static long NextToObjects(int a) => a > Table.Limit ? Table.After : a;
            public static bool KeptNever(int a) => Table.Root == null || Table.Other == null || Table.Gate == null || Table.Rules == null || Table.Cells == null || Table.Names == null || Table.Row == null || Table.Lock == null;
            static Cell Kept(int a) => a > 3 ? Table.Root : a > 1 ? null : new Cell();
            public static bool KeptSame(int a) => Kept(a) == Kept(a);
            public static bool KeptIsNull(int a) => Kept(a) is null;
            public static bool KeptIsRoot(int a) => Kept(a) == Table.Root;
            public static bool KeptIsFresh(int a) => Table.Root == new Cell();
            public static bool KeptClass(int a) => Table.Root is Sub && Table.Thing is Cell && Pole.South is Pole;
            public static int KeptWritten(int a) { Table.Root.A = a; Table.Other.A = 9; return Table.Root == Table.Other ? 1 : Table.Root.A; }
            public static long KeptVirtual(int a) => checked(Pole.North.Double(a) + Pole.North.Area(a));
            public static int KeptLock(int a) { lock (Table.Gate) { a = unchecked(a + 1); } return a; }
            public static int FixedInt(int a) => unchecked(a + Seven + Small);
            public static long FixedLong(long a) => Yes ? unchecked(a * Minus) : 0L;
            public static bool FixedHuge(long a) => unchecked((ulong)a) < Huge;
            public static int FixedEnum(int a) => (int)Low + a % 3;
            public static bool FixedText(int a) => Word(a) == Two;
            static string Word(int a) { if (a == 0) return null; if (a == 1) return ""; if (a == 2) return "two"; if (a > 2) return "more"; return "less"; }
            public static bool TextEqual(int a, int b) => Word(a) == Word(b);
            public static bool TextDiffers(int a, int b) => Word(a) != Word(b);
            public static bool TextEquals(int a, int b) => string.Equals(Word(a), Word(b));
            public static bool TextOrdinal(int a, int b) => string.Equals(Word(a), Word(b), System.StringComparison.Ordinal);
            public static bool TextOwnOrdinal(int a, int b) => Word(a).Equals(Word(b), System.StringComparison.Ordinal);
            public static bool TextOwn(int a, int b) => Word(a).Equals(Word(b));
            public static bool TextEmpty(int a) => string.IsNullOrEmpty(Word(a));
            static string Long(int a) => a switch { 0 => null, 1 => "", 2 => "low", 3 => "high", 4 => "lazy", 5 => "never", 6 => "often", 7 => "today", 8 => "\uffff\u0000", -1 => "now", -2 => "noon", _ => "nothing of these" };
            public static int TextLength(int a) => Long(a).Length;
            public static int TextFirst(int a) => Long(a)[0];
            public static int TextThird(int a) => unchecked(Long(a)[2] * 3 + Long(a)[1]);
            public static bool TextStarts(int a) => Long(a).StartsWith("no", System.StringComparison.Ordinal);
            public static bool TextEnds(int a) => Long(a).EndsWith("en", System.StringComparison.Ordinal);
            public static int TextWhole(int a) => (Long(a).StartsWith("never", System.StringComparison.Ordinal) ? 1 : 0) + (Long(a).EndsWith("today", System.StringComparison.Ordinal) ? 2 : 0) + (Long(a).StartsWith("", System.StringComparison.Ordinal) ? 4 : 0) + (Long(a).EndsWith("", System.StringComparison.Ordinal) ? 8 : 0);
            public static bool TextStartsWithLetter(int a) => Long(a).StartsWith('n');
            public static bool TextEndsWithLetter(int a, int b) => Long(a).EndsWith(unchecked((char)b)) || Long(a).EndsWith('w') || Long(a).EndsWith('\0');
            public static bool TextLengths(int a, int b) => Long(a)?.Length == Long(b)?.Length;
            public static bool TextOfLong(int a, int b) => Long(a) == Long(b);
            public static bool TextNull(int a) => Word(a) == null;
            public static bool TextNotNull(int a) => Word(a) is not null;
            public static int TextSwitch(int a) => Word(a) switch { "two" => 2, "more" => 1, null => 0, _ => 9 };
            public static bool TextDefault(int a) => (Word(a) ?? "more") == "more";
            public static int TextField(int a) { var s = new Slot { Text = Word(a) }; if (s.Text == "two") s.Text = "2"; return s.Text == "2" ? 1 : s.Text == null ? 2 : 3; }
            public static int TextThrown(int a) { if (Word(a) == "less") throw new System.ArgumentException("less", nameof(a)); return 1; }
            static int? Maybe(int a, bool b) => b ? a : null;
            public static int MaybeOr(int a, bool b) => Maybe(a, b) ?? 7;
            public static long MaybeOrWide(long a, bool b) { long? x = b ? a : null; return x ?? 7L; }
            public static int MaybeOther(int a, bool b) { var c = a > 3 ? 3 : a; return unchecked((Maybe(a, b) ?? c) + 2 * (Maybe(a, !b) ?? a)); }
            public static int MaybeDefault(int a, bool b) { var x = Maybe(a, b); var y = unchecked(a + 1); return x.GetValueOrDefault(y); }
            private sealed class Holder { public int? N; }
            public static int MaybeField(int a, bool b) { var k = new Holder(); k.N = Maybe(a, b); return k.N ?? a; }
            public static int MaybeZero(int a, bool b) => Maybe(a, b).GetValueOrDefault();
            public static int MaybeValue(int a, bool b) => Maybe(a, b).Value;
            public static bool MaybeAsked(int a, bool b) { var x = Maybe(a, b); if (x.HasValue) x = null; else x = 3; return x.HasValue; }
            public static int MaybeSum(int a, bool b) { var x = Maybe(a, b); x = unchecked(x + 1); return x ?? -8; }
            public static int MaybeChecked(int a, bool b) => checked(Maybe(a, b) * 2) ?? 1;
            public static bool MaybeLess(int a, bool b) => Maybe(a, b) < 5;
            public static bool MaybeEqual(int a, bool b) => Maybe(a, b) == Maybe(3, a > 0);
            public static int MaybePattern(int a, bool b) => Maybe(a, b) switch { null => 1, > 10 => 2, int x => x };
            public static int MaybeFields(int a, bool b) { var s = new Slot { N = a, T = b ? Tone.High : null, Small = 200, Flag = b }; if (b) s.N = null; s.Wide = unchecked(s.N * 2L); return unchecked((s.N ?? 4) + (int)(s.T ?? Tone.Mid) + (int)(s.Wide ?? 9L) + s.Small.Value + (s.Flag == true ? 1000 : 0)); }
            public static int MaybeOfNull(bool b) { Slot s = b ? new Slot() : null; return s.N.HasValue ? 1 : 2; }
            static int Clear(int? x) { x = null; return x ?? 6; }
            public static int MaybeArgument(int a) => Clear(a);
            public static long MoneyMade(long a, bool b) { var m = new Money(a, b, Tone.High); return m.Net ? m.Cents : unchecked(m.Cents - (long)m.Tone); }
            public static long MoneySum(long a, bool b) { var m = Money.Of(a); var n = new Money(m.Cents, b, m.Tone); return m.Plus(n.Plus(m)).Cents; }
            public static bool MoneyLess(long a, long b) => Money.Of(a).Less(new Money(b, false, Tone.Low).Twice());
            public static long MoneyZero(long a, bool b) { Money m = default; if (b) m = Money.Of(a); return m.Net ? m.Cents : (long)m.Tone; }
            static Money Renewed(Money m, bool b) { if (b) m = new Money(unchecked(m.Cents + 1), m.Net, m.Tone); else m = default; return m; }
            public static long MoneyArgument(long a, bool b) { var m = Money.Of(a); var n = Renewed(m, b); return unchecked(m.Cents - n.Cents); }
            public static long MoneyLambda(long a, int b) { Func<Money, long> f = m => checked(m.Cents + b); return f(Money.Of(a)); }
            public static int OpenSum(int a) { var o = new Open(a); var p = o; o = new Open(unchecked(a + 1)); return unchecked(o.Sum() - p.Sum()); }
            public static int LabelText(int a, bool b) { var l = new Label(b ? "x" : "y", a).Up(); Label none = default; return l.Is("x") ? l.Rank : none.Is(l.Name) ? 1 : 2; }
            public static int LabelFinally(int a, bool b) { var l = new Label("x", a); var n = 0; try { n = l.Up().Rank; } finally { n = unchecked(n + 1); } return b ? n : l.Rank; }
            public static int HalfCaught(int a) { try { var s = new Half(a); return s.A; } catch (OverflowException) { return -1; } }
            public static int HalfInPlace(int a) { try { var s = new Half(a); return unchecked(s.A + s.B); } catch (OverflowException) { return -1; } }
            public static int HalfBefore(int a) { Half s = default; try { s = new Half(a); return s.A; } catch (OverflowException) { return unchecked(s.A - 1); } }
            public static int HalfArgument(int a) { return Renewed(new Half(3), a); }
            static int Renewed(Half s, int a) { try { s = new Half(unchecked(s.B + a)); } catch (OverflowException) { return unchecked(s.B + 1); } s = new Half(unchecked(s.B + 2)); return unchecked(s.A + s.B); }
            public static int HalfLoop(int a) { int n = 0; for (int i = 0; i < 4; i++) { try { var s = new Half(unchecked(a + i)); n = unchecked(n + s.A + s.B); } catch (OverflowException) { n = unchecked(n - 1); } } return n; }
            public static int OpenZero(bool b) { var o = b ? new Open(9) : new Open(); return o.N.HasValue ? o.Sum() : o.A; }
            public static int Chain(int a) => new Cell(2, new Cell(5, null)).Add(a).Add(1).Sum();
            public static long Property(int a) { var c = new Cell { Twice = a }; c.Twice += 3; return c.Twice; }
            public static long Record(long a) { var c = new Coin(a); var d = c.Half(); return d.Cents == c.Cents ? 1 : unchecked(c.Cents - d.Cents); }
            public static int Static(int a, int b) => Plus(Plus(a, b), b);
            public static int Tones(Tone t, bool b) { var c = new Cell { T = b ? t : Tone.High, W = Wide.B }; return c.T == Tone.High && c.W == Wide.B ? (int)c.T : 0; }
            public static int Capture(int a, int b) { Func<int, int> f = x => checked(x + b); b = unchecked(b + 1); return f(a); }
            public static int Counter(int a) { var n = a; Action up = () => n = checked(n + 1); up(); up(); return n; }
            public static int Plain(int a) { Func<int, int> f = x => unchecked(x + x); return f(f(a)); }
            public static int Choice(int a, bool b) { Func<int, int> f = b ? x => unchecked(x + 1) : x => unchecked(x - 1); return f(a); }
            public static int Group(int a, bool b) { Func<int, int, int> f = Plus; Pick p = Pair; return p(f(a, 1), b); }
            public static int Method(int a) { var c = new Cell(3, null); Func<int> f = c.Sum; c.A = a; return f(); }
            public static int NoDelegate(bool b) { Func<int> f = b ? () => 4 : null; return f(); }
            static Cell Made(int a) => a switch { 0 => new Cell(), 1 => new Sub(), 2 => new Last(), 3 => new Hides(), 4 => new Deep(), _ => null };
            public static int Classes(int a) { var c = Made(a); return (c is Cell ? 1 : 0) + (c is Sub ? 2 : 0) + (c is Last ? 4 : 0) + (c is Hides ? 8 : 0) + (c is Deep ? 16 : 0); }
            public static int Matched(int a) => Made(a) switch { null => -1, Last { Extra: 4 } l => l.Extra, Hides h and not Deep => h.Kind(), Sub s when s.A > 2 => s.A, var other => other.Twice };
            public static int As(int a) { var s = Made(a) as Sub; return s == null ? -1 : s.Extra; }
            public static int Cast(int a) { var c = Made(a); return c is Sub ? ((Sub)c).Extra : ((Cell)null)?.A ?? -1; }
            static int Div(int a, int b) => checked(a / b + int.MaxValue - 5);
            public static int CatchAll(int a, int b) { int x = 1; try { x = 2; x = Div(a, b); } catch { x = unchecked(x + 40); } return x; }
            public static int CatchSome(int a, int b) { int x = 1; try { x = 2; x = Div(a, b); } catch (DivideByZeroException) { return x + 100; } catch (OverflowException) { x += 200; } return x; }
            public static int CatchBase(int a, int b) { try { return Div(a, b); } catch (ArithmeticException) { return -1; } }
            public static int CatchOther(int a, int b) { try { return Div(a, b); } catch (ArgumentException) { return -1; } catch (Oops) { return -2; } catch (SystemException) { return -3; } }
            public static int CatchThrown(int a) { try { if (a > 3) throw new ArgumentOutOfRangeException(nameof(a)); if (a < 0) throw new InvalidOperationException("less"); return a; } catch (ArgumentException) { return 50; } catch (Exception) { return 60; } }
            public static int ThrownWithText(int a) { var s = new Slot { Text = Word(a), N = a > 1 ? a : null }; return s.N ?? throw new InvalidOperationException(s.Text); }
            public static int ThrownWithMore(int a) { try { if (a < 3) throw new ArgumentOutOfRangeException(Word(a), a == 0 ? null : new Cell(), "less"); if (a > 100) throw new ArgumentException(Long(a), nameof(a)); return a; } catch (ArgumentOutOfRangeException) { return -2; } }
            public static int ThrownBehindText(int a) { if (a > 1) throw new ArgumentException("more", Word(a)); return a; }
            public static int ThrownBehindNull(int a) { var c = new Cell(a, a > 3 ? new Cell() : null); if (a < 100) throw new ArgumentException(Word(c.Next.A)); return a; }
            public static int CatchHeap(int a) { var c = new Cell(a, null); try { c.Add(5); c.B = 7; c.Add(int.MaxValue); c.B = 8; } catch (OverflowException) { return unchecked(c.A + (int)c.B); } return c.A; }
            public static int CatchNull(int a) { Cell c = a > 3 ? null : new Cell(a, null); try { return c.A; } catch (NullReferenceException) { return -7; } }
            public static int CatchNested(int a, int b) { int x = 0; try { try { x = Div(a, b); } catch (OverflowException) { x = 5; throw; } finally { x = unchecked(x * 3 + 1); } } catch (ArithmeticException) { x = unchecked(x + 1000); } return x; }
            public static int CatchThenThrow(int a) { int x = 0; try { try { x = checked(a + 1); } catch (OverflowException) { x = 9; throw new InvalidOperationException(); } } catch (InvalidOperationException) { x++; } return x; }
            public static int CatchLoop(int a) { int n = 0; for (int i = 0; i < 4; i++) { try { if (i == 2) continue; if (i == a) break; n = checked(n + a); } catch (OverflowException) { n = -1; } finally { n = unchecked(n + 10); } } return n; }
            public static int WhenType(int a, int b) { try { return Div(a, b); } catch (Exception e) when (e is DivideByZeroException or FormatException) { return -1; } }
            public static int WhenValue(int a, int b) { try { return Div(a, b); } catch (ArithmeticException) when (a > 2) { return -1; } }
            public static int WhenAny(int a, int b) { try { return Div(a, b); } catch when (b == 0 && a != 3) { return -1; } }
            public static int WhenNot(int a, int b, bool c) { try { return Div(a, b); } catch (Exception e) when (e is not (ArgumentException or OverflowException) && c) { return -1; } }
            public static int WhenOrder(int a, int b) { try { return Div(a, b); } catch (Exception) when (a == 3) { return -1; } catch (ArithmeticException e) when (a > 5 || e is OverflowException) { return -2; } catch (OverflowException) { return -3; } catch (Exception) when (a < 0) { return -4; } }
            public static int WhenThrown(int a) { try { if (a > 3) throw new ArgumentOutOfRangeException(nameof(a)); if (a < 0) throw new InvalidOperationException("less"); if (a == 2) throw new FormatException(); return a; } catch (ArgumentException e) when (e is ArgumentNullException || a == 7) { return 50; } catch (Exception) when (a != 100 && a > 1) { return 60; } }
            public static int WhenOwn(int a, int b) { try { return Div(a, b); } catch (Exception e) when (e is Oops) { return -1; } catch (SystemException e) when (e is ArithmeticException == a > 5) { return -2; } }
            public static int WhenRaises(int a, int b) { try { return Div(a, b); } catch (OverflowException) when (checked(a + b) > 5) { return -1; } catch (Exception) when (100 / b < 9) { return -2; } catch (DivideByZeroException) when (unchecked((byte)a) == 0) { return -3; } }
            static int Raises(int a, int b) { if (a < 0) throw new FormatException(); return checked(a + b); }
            public static int WhenRaisesOther(int a, int b) { try { return Raises(a, b); } catch (Exception) when (100 / (b - 7) > 3 || checked(b + 5) < 0) { return -1; } catch (OverflowException) when (a / (b - 7) == 2) { return -2; } }
            public static int WhenRaisesCaught(int a, int b) { try { return WhenRaisesOther(a, b); } catch (FormatException) { return -3; } catch (DivideByZeroException) { return -4; } catch (OverflowException) { return -5; } }
            public static int WhenRaisesNested(int a, int b) { int x = 1; try { try { x = Raises(a, b); } catch (FormatException) when (1 / (b - 7) == 3) { x = 5; } finally { x = unchecked(x * 3); } } catch (DivideByZeroException) { return -6; } catch (Exception e) when (e is FormatException && checked(a - 5) < 0) { return x; } return x; }
            public static int WhenSwitch(int a, int b) { try { return Div(a, b); } catch (Exception) when (a switch { 0 => true, 1 => false, 2 => b > 0, 3 => true, _ => a > 100 }) { return -1; } }
            public static int WhenRange(int a, long b) { try { return checked((int)b + a); } catch (Exception e) when (a is > -2 and < 50 or int.MinValue) { return -1; } }
            public static int WhenLocal(int a, int b) { int x = 1; try { x = 2; Div(a, b); x = 3; Div(b, a); x = 4; Div(a, 0); return 0; } catch (Exception) when (x >= 3) { return x; } }
            public static int WhenFinally(int a, int b) { int x = 1, y = 0; try { x = 2; try { x = a; return Div(a, b); } finally { y = unchecked(x * 3); } } catch (ArithmeticException) when (x > 1) { return unchecked(x + y); } finally { y++; } }
            public static int WhenFinallyThrows(int a, int b) { int x = 1; try { try { x = Div(a, b); } finally { x = 5; if (a > 2) throw new ArgumentException("late"); } } catch (Exception e) when (e is ArgumentException) { return -1; } catch (Exception e) when (e is OverflowException) { return -2; } return x; }
            static int Late(int a, int b) { try { return Div(a, b); } finally { if (a > 2) throw new ArgumentException("late"); } }
            public static int WhenCalled(int a, int b) { int n = 0; try { n = 1; return Late(a, b); } catch (Exception e) when (n == 1 && e is ArgumentException) { return -1; } catch when (a < 0) { return -2; } }
            public static int WhenNested(int a, int b) { int x = 0; try { try { x = Div(a, b); } catch (OverflowException) when (a > 5) { x = 5; throw; } catch (DivideByZeroException) when (a > 0) { x = 6; throw new InvalidOperationException(); } finally { x = unchecked(x * 3 + 1); } } catch (Exception e) when (e is ArithmeticException && b < 100) { x = unchecked(x + 1000); } catch (InvalidOperationException) when (a < 7) { x = unchecked(x + 2000); } return x; }
            public static int WhenHandlerThrows(int a, int b) { try { try { return Div(a, b); } catch (Exception) when (a > 0) { return Div(b, a); } } catch (OverflowException) when (a < 7) { return -9; } }
            public static int WhenInHandler(int a, int b) { int x = 0; try { x = Div(a, b); } catch (ArithmeticException) { try { x = Div(b, a); } catch (Exception) when (a > 1 || b == 0) { x = -1; } } return x; }
            public static int WhenRetried(int a) { int n = 0; for (int i = 0; i < 4; i++) { try { n = checked(n + a); } catch (OverflowException) when (i < 3) { n = i; } } return n; }
            public static int WhenHeap(int a, bool b) { var c = new Cell(a, null); try { c.Add(5); c.B = 7; c.Add(int.MaxValue); } catch (Exception e) when (e is OverflowException && b) { return unchecked(c.A + (int)c.B); } return c.A; }
            public static int WhenNull(int a, bool b) { Cell c = a > 3 ? null : new Cell(a, null); string s = b ? "x" : null; try { return c.Add(int.MaxValue).A; } catch (Exception) when (c == null && s != null) { return -1; } catch (NullReferenceException) when (s is null) { return -2; } }
            public static int FinallyReturn(int a) { var c = new Cell(a, null); int r = FinallyReturn(c); return unchecked(r + c.A); }
            static int FinallyReturn(Cell c) { try { if (c.A > 5) return c.A; c.A = 3; } finally { c.A = unchecked(c.A + 1); } return 9; }
            public static int FinallyThrows(int a) { int x = 0; try { x = checked(a + 1); } finally { x = 7 / a; } return x; }
            public static int FinallyReplaces(int a) { int x = 0; try { try { x = checked(a + 1); } finally { if (a > 1000) throw new ArgumentException("late"); } } catch (ArgumentException) { return -1; } catch (OverflowException) { return -2; } return x; }
            public static int FinallyNested(int a) { int x = 1; try { try { x = checked(a * 2); } finally { x = unchecked(x + 1); } } finally { x = unchecked(x * 5); } return x; }
            public static int FinallyAlways(int a) { var c = new Cell(a, null); try { try { throw new ArgumentException(); } finally { c.A = unchecked(c.A + 1); } } catch (ArgumentException) { return c.A; } }
            public static int Uses(int a) { var c = new Cell(1, null); using (var r = new Res(c, 2)) { c.A = checked(c.A + a); } return c.A; }
            public static int UsesCaught(int a) { var c = new Cell(1, null); try { using var r = new Res(c, a); using var s = new Quiet(c); c.A = checked(c.A + a); } catch (OverflowException) { c.C = true; } catch (InvalidOperationException) { return -5; } return unchecked(c.A + (int)c.B + (c.C ? 1000 : 0)); }
            public static int UsesNull(int a) { var c = new Cell(1, null); using (Res r = a > 3 ? null : new Res(c, a)) { c.A = 4; } return c.A; }
            public static int Locks(int a) { var c = new Cell(a, null); lock (c) { c.A = checked(c.A + 1); } return c.A; }
            public static int LocksCaught(int a) { var c = new Cell(a, null); try { lock (c) { lock (c.Next ?? c) { c.B = 3; c.A = checked(c.A + 1); } } } catch (OverflowException) { return (int)c.B; } return c.A; }
            public static int LocksNull(int a) { Cell c = a > 3 ? null : new Cell(a, null); lock (c) { return c.A; } }
            static bool Known(string s) => s == null || s == "two";
            public static bool TextOrNull(bool b) => Known(b ? "x" : null);
            public static bool NullOrText(bool b) => Known(b ? null : "two");
            public static int LabelOrNull(int a, bool b) { var l = new Label(b ? "x" : null, a).Up(); return l.Is(null) ? 1 : l.Rank; }
            public static int Throws(int a) { if (a < 0) throw new ArgumentException("negative"); return a; }
            public static int ThrowsOwn(int a) { if (a > 3) throw new Fault("own"); if (a < 0) throw new InvalidOperationException("less", null); return a; }
            public static int CatchOwnAsAny(int a) { try { if (a > 3) throw new Fault("own"); if (a < 0) throw new Wrong("less", null); return a; } catch (Exception) { return 60; } }
            public static int OwnOverflows(int a) { if (a > 3) throw new Counted(a); return a; }
            public static int OwnOverflowsCaught(int a) { try { if (a > 3) throw new Counted(a); return a; } catch (Exception) when (a > 1001) { return -1; } }
        """;

    /// <summary>Methods from a small grammar; the same ones in every run.</summary>
    private const string ManyTexts = """
            public static int TextOfMany(int a) => Long(a) switch { "" => -1, "low" => 1, "high" => 2, "lazy" => 3, "never" => 4, "often" => 5, "today" => 6, "now" => 7, "noon" => 8, "\uffff\u0000" => 9, null => 10, _ => 0 };
        """;

    private static string Generated(int count)
    {
        var random = new Random(20261222);
        string Of(params string[] choices) => choices[random.Next(choices.Length)];
        string Number(int depth) => depth == 0
            ? Of("a", "b", "i", "c.A", "d.A", "c.Next.A", "0", "1", "-1", "7", "int.MaxValue", "c.Twice")
            : random.Next(8) switch
            {
                // The choice keeps the compiler from folding a sum of constants, which it rejects if it overflows.
                0 => $"checked({Number(depth - 1)} + (q ? {Number(depth - 1)} : {Number(0)}))",
                1 => $"unchecked({Number(depth - 1)} - {Number(depth - 1)})",
                2 => $"({Truth(depth - 1)} ? {Number(depth - 1)} : {Number(depth - 1)})",
                3 => $"f({Number(depth - 1)})",
                4 => $"{Of("c", "d")}.{Of("Kind()", "Sum()", $"Mixed({Number(depth - 1)})")}",
                5 => $"unchecked((int)({Of("l", "c.B")} + {Number(depth - 1)}))",
                6 => $"({Number(depth - 1)} switch {{ 0 => {Number(depth - 1)}, 1 => 3, 2 => {Number(0)}, 3 => 8, _ => {Number(depth - 1)} }})",
                _ => Number(0),
            };
        string Truth(int depth) => depth == 0
            ? Of("q", "c.C", "a < b", "c == d", "c.Next == null", "l > 3L")
            : Of($"({Number(depth - 1)} {Of("<", "<=", ">", ">=", "==", "!=")} {Number(depth - 1)})", $"!({Truth(depth - 1)})", $"({Truth(depth - 1)} && {Truth(depth - 1)})", $"({Truth(depth - 1)} || {Truth(depth - 1)})");
        string Statement(int depth) => random.Next(9) switch
        {
            0 => $"i = {Number(2)};",
            1 => $"{Of("c", "d")}.A = {Number(2)};",
            2 => $"l = checked(l + {Number(1)});",
            3 => $"c.B = l; c.C = {Truth(1)};",
            4 => $"{Of("c.Next = d;", "d.Next = c;", "c.Next = null;", "d = c;", "c = new Last();", "d = new Cell(i, c);")}",
            5 => $"{Of("c", "d")}.Add({Number(1)});",
            6 when depth > 0 => $"if ({Truth(1)}) {{ {Statement(depth - 1)} }} else {{ {Statement(depth - 1)} }}",
            7 when depth > 0 => $"switch ({Number(1)}) {{ case 0: {Statement(depth - 1)} break; case 1: {Statement(depth - 1)} break; case 2: return {Number(1)}; default: {Statement(depth - 1)} break; }}",
            _ => $"f = x => {Of("unchecked(x + i)", "unchecked(x - a)", "c.A", "x")};",
        };
        var text = new StringBuilder();
        for (var n = 0; n < count; n++)
        {
            text.Append(CultureInfo.InvariantCulture, $"public static int G{n}(int a, int b, bool q) {{ var i = 2; long l = b; Cell c = {Of("new Cell()", "new Sub()", "new Last()")}; Cell d = {Of("c", "new Cell(b, c)", "new Deep()")}; Func<int, int> f = x => unchecked(x + b); ");
            text.AppendJoin(' ', Enumerable.Range(0, 4).Select(_ => Statement(2))).Append(CultureInfo.InvariantCulture, $" return {Number(3)}; }}\n");
        }

        return text.ToString();
    }

    private static byte[] Compile(string source, OptimizationLevel optimization) => Emit(CompilationFor(source, optimization));

    private static CSharpCompilation CompilationFor(string source, OptimizationLevel optimization)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "System.Collections.dll" or "System.Linq.dll" or "System.Threading.dll" or "System.Runtime.Numerics.dll" or "System.Collections.Immutable.dll" or "netstandard.dll").Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("Model" + optimization, [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization));
    }

    private static byte[] Emit(CSharpCompilation compilation)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return image.ToArray();
    }

    private static IEnumerable<object[]> Inputs(MethodInfo method)
    {
        object[] Values(Type type) => type == typeof(bool) ? [false, true]
            : type == typeof(int) ? [0, 1, 2, 3, 4, 7, -1, 100, 1001, int.MaxValue, int.MinValue]
            : type == typeof(long) ? [0L, 1L, -5L, 100L, int.MaxValue + 1L, long.MaxValue, long.MinValue]
            : [.. new[] { 0, 5, -3, 4711 }.Select(v => Enum.ToObject(type, v))];
        var all = method.GetParameters().Select(p => Values(p.ParameterType)).Aggregate((IEnumerable<object[]>)[[]], (rows, values) => rows.SelectMany(r => values.Select(v => (object[])[.. r, v]))).ToList();
        // At most about twenty, spread over all combinations.
        return all.Where((_, i) => i % (all.Count / 20 + 1) == 0);
    }

    private static string Lean(object value) => value switch
    {
        bool b => b ? ".num (.i32 1)" : ".num (.i32 0)",
        BigInteger n => $".big ({n.ToString(CultureInfo.InvariantCulture)})",
        decimal d => $".big ({Units(d).ToString(CultureInfo.InvariantCulture)})",
        long l => $".num (.i64 (BitVec.ofInt 64 ({l.ToString(CultureInfo.InvariantCulture)})))",
        _ => $".num (.i32 (BitVec.ofInt 32 ({Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)})))",
    };

    /// <summary>How many units of 10^-28 the number is, from the parts .NET keeps of it (ADR-48).</summary>
    private static BigInteger Units(decimal value)
    {
        var parts = decimal.GetBits(value);
        var number = new BigInteger((uint)parts[2]) << 64 | new BigInteger((uint)parts[1]) << 32 | (uint)parts[0];
        return number * BigInteger.Pow(10, 28 - (parts[3] >> 16 & 0xFF)) * (parts[3] < 0 ? -1 : 1);
    }

    private static string Run(MethodInfo method, object[] arguments)
    {
        try
        {
            return method.Invoke(null, arguments) switch
            {
                null => "void",
                bool b => b ? "1" : "0",
                decimal d => Units(d).ToString(CultureInfo.InvariantCulture),
                var number => Convert.ToString(number, CultureInfo.InvariantCulture)!,
            };
        }
        catch (TargetInvocationException e)
        {
            return Threw(e.InnerException!);
        }
    }

    /// <summary>The name the model has for the exception. One of the runtime that speaks against the code itself keeps its own name, which the model never says.</summary>
    private static string Threw(Exception exception) => "threw " + exception switch
    {
        // The model does not say which class of the assembly it is (ADR-26).
        _ when exception.GetType().Name is "Fault" or "Wrong" or "Counted" => "other",
        OverflowException => "overflow",
        NullReferenceException => "nullReference",
        DivideByZeroException => "divideByZero",
        ArgumentNullException => "argumentNull",
        ArgumentOutOfRangeException => "argumentOutOfRange",
        ArgumentException => "argument",
        InvalidOperationException => "invalidOperation",
        NotSupportedException => "notSupported",
        NotImplementedException => "notImplemented",
        ArithmeticException => "arithmetic",
        FormatException => "format",
        IndexOutOfRangeException => "indexOutOfRange",
        InvalidProgramException or MemberAccessException or TypeLoadException or BadImageFormatException or System.Security.VerificationException => exception.GetType().Name,
        _ => "other",
    };

    /// <summary>Runs the program of the image and writes the outcome as <see cref="Run"/> does.</summary>
    private const string Prelude = """
        import Selvage.Program
        open Selvage Selvage.Program

        def Selvage.Program.Exn.label (e : Exn) : String := ((toString (repr e)).splitOn ".").getLast!

        /-- The static fields before the first use of a lambda: no delegate yet, the one object of its class, those of readonly fields, and what `Array.Empty` returns. -/
        def startWorld (i : Image) (heap : List Obj := []) : World := i.statics.foldl (fun w s => match s.2 with
          | .instance c => match i.cls c with
            | some k => ⟨w.heap ++ [i.blank k], fun t => if t = s.1 then .ref (some w.heap.length) else w.statics t, .base⟩
            -- An object of which nothing is known.
            | none => ⟨w.heap ++ [.inst none [] fun _ => .ref none], fun t => if t = s.1 then .ref (some w.heap.length) else w.statics t, .base⟩
          | .emptyArray k => ⟨w.heap ++ [.array k []], fun t => if t = s.1 then .ref (some w.heap.length) else w.statics t, .base⟩
          | _ => w) ⟨heap, fun _ => .ref none, .base⟩

        def outcome (p : Program) (args : List Value) : String := match enter p p.image.entry args with
          | none => "no entry"
          | some f => match run p 2000 f (startWorld p.image) with
            | .returned none _ => "void"
            | .returned (some (.num (.i32 b))) _ => toString b.toInt
            | .returned (some (.num (.i64 b))) _ => toString b.toInt
            | .returned (some (.big n)) _ => toString n
            | .returned _ _ => "reference"
            | .threw e _ => s!"threw {e.label}"
            | .stuck => "stuck"
            | .outOfFuel => "out of fuel"

        def report (name : String) (i : Image) (inputs : List (List Value)) : IO Unit := match load i with
          | none => IO.println s!"{name}: does not decode"
          | some p => do
            if !p.valid then IO.println s!"{name}: invalid"
            for args in inputs do IO.println s!"{name}: {outcome p args}"

        """;

    // issue 351
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task FloatingSlotsAgreeWithCompiledMethods(OptimizationLevel optimization)
    {
        var compilation = CompilationFor("""
            using Selvage;
            public sealed class Box
            {
                public float S;
                public double D;
                [Verify]
                public static float ClampSingle(float x)
                {
                    Spec.Requires(!float.IsNaN(x));
                    Spec.Ensures((float r) => r >= 0f && r <= 1f);
                    if (x < 0f) return 0f;
                    if (x > 1f) return 1f;
                    return x;
                }
                [Verify]
                public static double ClampDouble(double x)
                {
                    Spec.Requires(!double.IsNaN(x));
                    Spec.Ensures((double r) => r >= 0d && r <= 1d);
                    if (x < 0d) return 0d;
                    if (x > 1d) return 1d;
                    return x;
                }
                public static float StoreSingle(float x) { var box = new Box(); box.S = -x; return box.S; }
                public static double StoreDouble(double x) { var box = new Box(); box.D = -x; return box.D; }
            }
            """, optimization).AddReferences(MetadataReference.CreateFromFile(E2E.ContractsDll));
        var bound = ContractBinder.Bind(compilation, floatingPoint: true);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));
        var image = Emit(compilation);
        var box = Assembly.Load(image).GetType("Box")!;
        var lean = new StringBuilder("""
            import Selvage.Program.Floats
            import Selvage.Program.Tactic
            open Selvage.Program

            def checkSlots (i : Image) (inputs : List Value) : IO Unit := do
              let some p := load i | throw (IO.userError "decode")
              unless p.valid do throw (IO.userError "invalid paths")
              for v in inputs do
                let some f := enter p i.entry [v] | throw (IO.userError "entry type")
                match run p 100 f ⟨[], fun _ => .ref none, .base⟩ with
                | .returned (some (.single b)) _ => IO.println (if (Float32.Model.ofBits b).isNaN then "NaN" else toString b)
                | .returned (some (.double b)) _ => IO.println (if (Float.Model.ofBits b).isNaN then "NaN" else toString b)
                | _ => throw (IO.userError "result type")

            """);
        var clamps = new List<(IrRule Rule, ProgramExtraction Extraction)>();
        var expected = new List<string>();
        Compare("Single", new float[] { float.NaN, float.NegativeInfinity, -1, -float.Epsilon, -0f, 0, float.Epsilon, 0.5f, 1, 2, float.PositiveInfinity },
            x => BitConverter.SingleToUInt32Bits(x));
        Compare("Double", new double[] { double.NaN, double.NegativeInfinity, -1, -double.Epsilon, -0d, 0, double.Epsilon, 0.5, 1, 2, double.PositiveInfinity },
            BitConverter.DoubleToUInt64Bits);
        await AgreeAsync(lean.ToString(), expected);

        foreach (var (rule, extraction) in clamps)
        {
            await CheckClampAsync(rule, extraction, image, true);
            var unguarded = new IrRule(rule.Id, rule.Target, null, rule.Ensures, rule.Observations);
            await CheckClampAsync(unguarded, extraction, image, false);
        }

        void Compare<T>(string name, T[] inputs, Func<T, ulong> bits) where T : IFloatingPointIeee754<T>
        {
            foreach (var prefix in new[] { "Clamp", "Store" })
            {
                var method = box.GetMethod(prefix + name)!;
                var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], floatingPoint: true);
                Assert.IsNotNull(extraction.Image, extraction.Unsupported);
                var shape = Enum.Parse<ProgramShape>(name);
                var entry = extraction.Image.Methods[0];
                Assert.AreEqual(shape, entry.Parameters.Single().Shape);
                Assert.AreEqual(shape, entry.Returns!.Value.Shape);
                if (prefix == "Store")
                {
                    Assert.AreEqual(shape, extraction.Image.Fields.Single().Kind.Shape);
                }
                else if (optimization == OptimizationLevel.Debug)
                {
                    Assert.Contains(l => l.Shape == shape, entry.Locals);
                }

                var run = method.CreateDelegate<Func<T, T>>();
                var args = inputs.Select(x => "." + name.ToLowerInvariant() + " " + bits(x).ToString(CultureInfo.InvariantCulture));
                lean.AppendLine($"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval checkSlots Extracted.body [{string.Join(", ", args)}]");
                if (prefix == "Clamp")
                {
                    clamps.Add((bound.Rules.Single(b => b.TargetSymbol.Name == method.Name).Rule, extraction));
                    lean.AppendLine(ClampProof(name));
                }
                lean.AppendLine($"end {method.Name}");
                expected.AddRange(inputs.Select(run.Invoke).Select(x => T.IsNaN(x) ? "NaN" : bits(x).ToString(CultureInfo.InvariantCulture)));
            }
        }
    }

    // issue 351
    private static async Task CheckClampAsync(IrRule rule, ProgramExtraction extraction, byte[] image, bool expected)
    {
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        var source = new CodeRule { Id = rule.Id, IsContract = true, Assembly = rule.Target.Assembly, Signature = rule.Target.Signature };
        var plan = ProofPlan.For(rule, source, image, extraction.MethodToken, new Dictionary<string, EnumFact>(), null);
        Assert.IsNotNull(plan.Hull, plan.Unsupported ?? plan.Uncovered);
        var check = await ToolTests.CheckAsync(rule.Id, plan.Hull);
        Assert.AreEqual(expected, check.Report.Verified, check.Raw);
        if (expected)
        {
            Assert.IsTrue(check.Report.Satisfiable, check.Raw);
            Assert.IsTrue(check.Report.Axioms.All(a => a is "propext" or "Classical.choice" or "Quot.sound"), check.Raw);
        }
    }

    // issue 351
    private static string ClampProof(string name)
    {
        var single = name == "Single";
        var slot = name.ToLowerInvariant();
        var model = single ? "Float32.Model" : "Float.Model";
        var word = single ? "UInt32" : "UInt64";
        var one = single ? "0x3f800000" : "0x3ff0000000000000";
        var nan = single ? "0x7fc00000" : "0x7ff8000000000000";
        var zeroBytes = single ? "0, 0, 0, 0" : "0, 0, 0, 0, 0, 0, 0, 0";
        var oneBytes = single ? "0, 0, 128, 63" : "0, 0, 0, 0, 0, 0, 240, 63";
        return $$"""
            theorem bounds (x : {{word}}) (w : World) (hx : ({{model}}.ofBits x).isNaN = false) :
                ∃ p f, load Extracted.body = some p ∧ p.valid ∧
                  enter p p.image.entry [.{{slot}} x] = some f ∧
                  Returns p (fun v u => u = w ∧ match v with
                    | some (.{{slot}} y) => ({{model}}.ofBits 0).le ({{model}}.ofBits y) ∧
                      ({{model}}.ofBits y).le ({{model}}.ofBits {{one}})
                    | _ => False) f w := by
              refine ⟨_, _, rfl, by decide +kernel, rfl, ?_⟩
              have order : ({{model}}.ofBits 0).le ({{model}}.ofBits {{one}}) := by decide +kernel
              sel_float_run
              all_goals simp only [
                show (Selvage.Cil.uLE [{{zeroBytes}}]).to{{word}} = 0 from rfl,
                show (Selvage.Cil.uLE [{{oneBytes}}]).to{{word}} = {{one}} from rfl] at *
              all_goals sel_float

            theorem leaks (w : World) :
                ∃ p f, load Extracted.body = some p ∧ p.valid ∧
                  enter p p.image.entry [.{{slot}} {{nan}}] = some f ∧
                  Returns p (fun v u => u = w ∧ match v with
                    | some (.{{slot}} y) => ({{model}}.ofBits y).isNaN ∧ ¬ ({{model}}.ofBits 0).le ({{model}}.ofBits y)
                    | _ => False) f w := by
              refine ⟨_, _, rfl, by decide +kernel, rfl, ?_⟩
              sel_float_run
              exact ⟨rfl, by decide +kernel⟩
            """;
    }

    // issue 351
    [TestMethod]
    public async Task FloatingPointComparisonsAgreeWithTheRuntime()
    {
        var lean = new StringBuilder("""
            import Selvage.Program.Floats
            import Selvage.Program.ConformanceFloatExamples
            open Selvage.Program

            def check (name : String) (bytes tail : List Nat) (values : List Float.Model.UnpackedFloat)
                (loads : List (List Nat)) : IO Unit := do
              let some (instr, _, []) := decodeOne 0 bytes | throw (IO.userError name)
              unless values.length == loads.length do throw (IO.userError name)
              for a in values, left in loads do
                let mut row := ""
                for b in values, right in loads do
                  let some result := Floats.comparisonResult a b instr | throw (IO.userError name)
                  let some flag := FloatExamples.stackFlag (left ++ right ++ bytes ++ tail)
                    | throw (IO.userError s!"{name} rejected by the stack model")
                  unless flag == result.toNat do throw (IO.userError s!"{name} disagrees with the stack model")
                  row := row ++ if result then "1" else "0"
                IO.println (name ++ " " ++ row)

            """);
        var expected = new List<string>();
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("FloatChecks"), AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule("Comparisons");
        Compare("Float32", new float[] { float.NaN, BitConverter.UInt32BitsToSingle(0x7f800001), float.NegativeInfinity,
            float.MinValue, -1, -float.Epsilon, -0f, 0f, float.Epsilon, 1, float.MaxValue, float.PositiveInfinity },
            v => BitConverter.SingleToUInt32Bits(v));
        Compare("Float", new double[] { double.NaN, BitConverter.UInt64BitsToDouble(0x7ff0000000000001), double.NegativeInfinity,
            double.MinValue, -1, -double.Epsilon, -0d, 0d, double.Epsilon, 1, double.MaxValue, double.PositiveInfinity },
            BitConverter.DoubleToUInt64Bits);
        await AgreeAsync(lean.ToString(), expected, selfTests: "Selvage.Program.ConformanceFloatExamples");

        void Compare<T>(string format, T[] values, Func<T, ulong> bits) where T : IFloatingPointIeee754<T>
        {
            // issue 351. Check the actual IL for the constants used below before unpacking them.
            var loads = module.DefineType(format + ".Constants");
            for (var i = 0; i < values.Length; i++)
            {
                var load = loads.DefineMethod("Load" + i, MethodAttributes.Public | MethodAttributes.Static, typeof(T), Type.EmptyTypes);
                var il = load.GetILGenerator();
                if (values[i] is float single)
                {
                    il.Emit(OpCodes.Ldc_R4, single);
                }
                else
                {
                    il.Emit(OpCodes.Ldc_R8, (double)(object)values[i]);
                }

                il.Emit(OpCodes.Ret);
            }

            var constants = loads.CreateType()!;
            var instructions = new List<string>();
            var operation = typeof(T) == typeof(float) ? "ldcR4" : "ldcR8";
            for (var i = 0; i < values.Length; i++)
            {
                var bytes = constants.GetMethod("Load" + i)!.GetMethodBody()!.GetILAsByteArray()!;
                var body = ProgramDecoder.Decode([(byte)((bytes.Length << 2) | 2), .. bytes], false);
                Assert.IsNull(body.Reason);
                var first = body.Code!.Instructions[0];
                Assert.AreEqual(typeof(T) == typeof(float) ? ProgramOp.LdcR4 : ProgramOp.LdcR8, first.Op);
                Assert.AreEqual(bits(values[i]), unchecked((ulong)first.Operand));
                Assert.AreEqual(bytes.Length - 1, first.Next);
                instructions.Add("[" + string.Join(", ", bytes[..first.Next]) + "]");
                lean.AppendLine($"example : decodeOne 0 [{string.Join(", ", bytes)}] = some (.{operation} {bits(values[i])}, {first.Next}, [0x2a]) := by decide +kernel");
            }

            lean.AppendLine($"def loads{format} : List (List Nat) := [{string.Join(", ", instructions)}]");
            var literals = string.Join(", ", values.Select(v => "0x" + bits(v).ToString("X", CultureInfo.InvariantCulture)));
            lean.AppendLine($"def values{format} := [{literals}].map {format}.Model.ofBits");
            lean.AppendLine($"def inputs{format} := values{format}.map (·.unpack)");
            // NaN payloads are unobservable. For every other input compare the bits, including the sign of zero.
            lean.AppendLine($"#eval values{format}.forM fun x => IO.println (if x.isNaN then \"NaN\" else toString x.neg.toBits.toNat)");
            expected.AddRange(values.Select(v => T.IsNaN(v) ? "NaN" : bits(-v).ToString(CultureInfo.InvariantCulture)));
            foreach (var op in new[]
            {
                OpCodes.Ceq, OpCodes.Cgt, OpCodes.Cgt_Un, OpCodes.Clt, OpCodes.Clt_Un,
                OpCodes.Beq, OpCodes.Bne_Un, OpCodes.Bgt, OpCodes.Bge, OpCodes.Blt, OpCodes.Ble,
                OpCodes.Bgt_Un, OpCodes.Bge_Un, OpCodes.Blt_Un, OpCodes.Ble_Un,
                OpCodes.Beq_S, OpCodes.Bne_Un_S, OpCodes.Bgt_S, OpCodes.Bge_S, OpCodes.Blt_S, OpCodes.Ble_S,
                OpCodes.Bgt_Un_S, OpCodes.Bge_Un_S, OpCodes.Blt_Un_S, OpCodes.Ble_Un_S,
            })
            {
                // Emit the opcode itself. C# can choose a different branch and invert its result.
                var name = format + "." + op.Name;
                var type = module.DefineType(name);
                var method = type.DefineMethod("Compare", MethodAttributes.Public | MethodAttributes.Static, typeof(bool), [typeof(T), typeof(T)]);
                var il = method.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                if (op.FlowControl == FlowControl.Cond_Branch)
                {
                    var taken = il.DefineLabel();
                    il.Emit(op, taken);
                    il.Emit(OpCodes.Ldc_I4_0);
                    il.Emit(OpCodes.Ret);
                    il.MarkLabel(taken);
                    il.Emit(OpCodes.Ldc_I4_1);
                }
                else
                {
                    il.Emit(op);
                }

                il.Emit(OpCodes.Ret);
                var compiled = type.CreateType()!.GetMethod("Compare")!;
                var run = compiled.CreateDelegate<Func<T, T, bool>>();
                // Strip the two loads and the return sequence, retaining the actual branch displacement.
                var body = compiled.GetMethodBody()!.GetILAsByteArray()!;
                var bytes = body[2..^(op.FlowControl == FlowControl.Cond_Branch ? 4 : 1)];
                expected.AddRange(values.Select(a => name + " " + string.Concat(values.Select(b => run(a, b) ? "1" : "0"))));
                var tail = body[(2 + bytes.Length)..];
                lean.AppendLine($"#eval check \"{name}\" [{string.Join(", ", bytes)}] [{string.Join(", ", tail)}] inputs{format} loads{format}");
            }
        }
    }

    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ProgramsEndInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        // Without optimization C# sorts many texts by a hash, which reads every character and stays outside (ADR-28).
        var many = optimization == OptimizationLevel.Release ? ManyTexts : "";
        var image = Compile($"{Classes}\npublic static class T\n{{\n{Methods}\n{many}\n{Generated(40)}}}\n", optimization);
        var methods = Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in methods)
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], texts: IrText.Number, throws: true);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var inputs = Inputs(method).ToList();
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval report \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]"))}]\nend {method.Name}\n\n");
            expected.AddRange(inputs.Select(i => $"{method.Name}: {Run(method, i)}"));
        }

        await AgreeAsync(lean.ToString(), expected);
        Assert.Contains(l => l.Contains(": threw ", StringComparison.Ordinal), expected);
        Assert.Contains(l => l.StartsWith('G') && !l.Contains(": threw ", StringComparison.Ordinal), expected);
        // The filter raises a DivideByZeroException, and the FormatException it was asked about goes on.
        Assert.Contains("WhenRaisesOther: threw format", expected);
        Assert.Contains("WhenRaisesCaught: -3", expected);
    }

    /// <summary>
    /// The IL tests of ILVerify. Lean refuses every program in which the path check in C# finds an invalid path, so that nothing rests on that one, and accepts the
    /// others. Those run on the runtime and in the model, with null and zero as arguments and a new object as <c>this</c>.
    /// A method with a loop does not run: some of them never end.
    /// </summary>
    [TestMethod]
    public async Task IlTestsOfIlVerifyEndInTheModelAsOnTheRuntime()
    {
        var lean = new StringBuilder(Prelude).Append("""
            def endOf (name : String) (i : Image) (runtime : String) : IO Unit := match load i with
              | none => IO.println s!"{name}: does not decode"
              | some p => if !p.valid then IO.println s!"{name}: invalid" else if runtime == "loop" || runtime == "not loadable" then IO.println s!"{name}: {runtime}" else match i.method i.entry with
                | none => IO.println s!"{name}: no method"
                | some m =>
                  let w := startWorld i
                  let args := m.params.map Kind.zero
                  let (args, heap) := match m.isStatic, i.cls m.owner with
                    | false, some c => (Value.ref (some w.heap.length) :: args.tail, w.heap ++ [i.blank c])
                    | _, _ => (args, w.heap)
                  let model := match enter p i.entry args with
                    | none => "stuck"
                    | some f => match run p 2000 f { w with heap := heap } with
                      | .returned none _ => "void"
                      | .returned (some (.num (.i32 b))) _ => toString b.toInt
                      | .returned (some (.num (.i64 b))) _ => toString b.toInt
                      | .returned (some (.ref none)) _ => "null"
                      | .returned _ _ => "reference"
                      | .threw e _ => s!"threw {e.label}"
                      | .stuck => "stuck"
                      | .outOfFuel => "stuck"
                  -- Nothing is proven about a run that gets stuck, so it contradicts no runtime.
                  IO.println s!"{name}: {if model == "stuck" then runtime else model}"


            """);
        var expected = new List<string>();
        foreach (var subject in IlVerification.Read(E2E.RepoRoot))
        {
            var extraction = ProgramExtractor.Extract(subject.Assembly, subject.Token, [], texts: IrText.Number);
            var refused = extraction.Unsupported?.Contains("has an invalid path", StringComparison.Ordinal) == true;
            if (extraction.Image is null && !refused)
            {
                continue;
            }

            var space = "I" + expected.Count.ToString(CultureInfo.InvariantCulture);
            var end = refused ? "invalid" : extraction.Uncovered is not null ? "loop" : EndOnTheRuntime(subject);
            expected.Add($"{subject}: {end}");
            var program = extraction with { Image = extraction.Image ?? extraction.Rejected, Refusal = null };
            lean.Append(CultureInfo.InvariantCulture, $"namespace {space}\n{ProgramText.Section(program, space)}\n#eval endOf \"{subject}\" Extracted.body \"{end}\"\nend {space}\n\n");
        }

        await AgreeAsync(lean.ToString(), expected);
        Assert.Contains(l => l.EndsWith(": invalid", StringComparison.Ordinal), expected);
        Assert.Contains(l => l.EndsWith(": void", StringComparison.Ordinal), expected);
        // A type that .NET does not load, such as one with an instance method called .cctor, is refused before (issue 324).
        Assert.IsEmpty(expected.Where(l => l.EndsWith(": not loadable", StringComparison.Ordinal)));
    }

    private const int IlSeed = 20261230;

    /// <summary>Enough that each of the errors of issues 138 to 141 shows without the fixed programs.</summary>
    private const int IlCount = 100;

    /// <summary>Accepted programs that get stuck in the model, with the reason. Nothing is proven about such a run.</summary>
    private static readonly Dictionary<string, string> StuckIl = new(StringComparer.Ordinal);

    /// <summary>
    /// Generated IL about dispatch, fields, constants, structs and protected regions that is legal and that Roslyn does not write: refused, or the same end in the model as on the runtime.
    /// Every call gets a freshly loaded assembly whose static fields another method has written to; otherwise a static field holds 0, as a new object does.
    /// </summary>
    // issue 150
    [TestMethod]
    public async Task GeneratedIlEndsInTheModelAsOnTheRuntime()
    {
        (int A, int B)[] inputs = [(0, 0), (1, 2), (4, -1), (5, int.MaxValue), (int.MaxValue, 1), (int.MinValue, -1), (-7, 3)];
        var lean = new StringBuilder(Prelude);
        var runtime = new List<(IlPrograms.IlProgram Program, (int A, int B) Input, string End)>();
        foreach (var program in IlPrograms.Fixed().Concat(Enumerable.Range(0, IlCount).Select(n => IlPrograms.Generated(IlSeed, n))))
        {
            var extraction = ProgramExtractor.Extract(program.Image, program.Token, [], throws: true);
            if (extraction.Image is null)
            {
                continue;
            }

            lean.Append(CultureInfo.InvariantCulture, $"namespace {program.Name}\n{ProgramText.Section(extraction, program.Name)}\n#eval report \"{program.Name}\" Extracted.body [{string.Join(", ", inputs.Select(i => $"[{Lean(i.A)}, {Lean(i.B)}]"))}]\nend {program.Name}\n\n");
            runtime.AddRange(inputs.Select(i => (program, i, EndAfterPoke(program, i.A, i.B))));
        }

        var model = await OutputAsync(lean.ToString());
        // A program that Lean refuses has another line in front of its results, and there is none: the check of all paths in C# has seen it before.
        Assert.IsEmpty(model.Where(l => l.EndsWith("invalid", StringComparison.Ordinal) || l.EndsWith("decode", StringComparison.Ordinal)));
        Assert.HasCount(runtime.Count, model);

        var wrong = new List<string>();
        var stuck = new HashSet<string>(StringComparer.Ordinal);
        var (agreed, thrown) = (new HashSet<IlPrograms.Shape>(), new HashSet<IlPrograms.Shape>());
        foreach (var ((program, input, end), line) in runtime.Zip(model))
        {
            var said = line[(program.Name.Length + 2)..];
            if (said == "stuck")
            {
                stuck.Add(program.Name);
            }
            else if (said != end)
            {
                wrong.Add($"seed {IlSeed}, {program.Name} (a = {input.A}, b = {input.B}): runtime {end}, model {said}; {program.Text}");
            }
            else
            {
                (end.StartsWith("threw", StringComparison.Ordinal) ? thrown : agreed).UnionWith(program.Shapes);
            }
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(20)));
        CollectionAssert.AreEquivalent(StuckIl.Keys.ToArray(), stuck.ToArray(), string.Join(", ", stuck));
        // An extractor that refuses everything would pass so far. A static field that is not readonly is always refused: the model has no place that all calls share.
        CollectionAssert.AreEquivalent(Enum.GetValues<IlPrograms.Shape>().Except([IlPrograms.Shape.StaticField]).ToArray(), agreed.ToArray(), string.Join(", ", agreed));
        // To read a constant throws nothing.
        CollectionAssert.IsSubsetOf(Enum.GetValues<IlPrograms.Shape>().Except([IlPrograms.Shape.StaticField, IlPrograms.Shape.Constant]).ToArray(), thrown.ToArray(), string.Join(", ", thrown));
    }

    private static string EndAfterPoke(IlPrograms.IlProgram program, int a, int b)
    {
        var type = TestImage.Load(program.Image).GetType("T")!;
        type.GetMethod("Poke")!.Invoke(null, null);
        return Run(type.GetMethod("M")!, [a, b]);
    }

    private static string EndOnTheRuntime(IlCase subject)
    {
        try
        {
            var method = TestImage.Load(subject.Assembly).ManifestModule.ResolveMethod(subject.Token)!;
            var self = method.IsStatic ? null : RuntimeHelpers.GetUninitializedObject(method.DeclaringType!);
            return method.Invoke(self, method.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray()) switch
            {
                null => method is MethodInfo { ReturnType: var type } && type != typeof(void) ? "null" : "void",
                bool b => b ? "1" : "0",
                IConvertible number and not string => Convert.ToInt64(number, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                _ => "reference",
            };
        }
        catch (TargetInvocationException e)
        {
            return Threw(e.InnerException!);
        }
        catch (TypeLoadException)
        {
            return "not loadable";
        }
    }

    /// <param name="selfTests">A module of self-tests that the text imports. It is no part of the library, so it is built here (issue 176).</param>
    private static async Task AgreeAsync(string lean, List<string> expected, string? selfTests = null)
    {
        var actual = await OutputAsync(lean, selfTests);
        CollectionAssert.AreEqual(expected, actual, string.Join("\n", expected.Zip(actual).Where(p => p.First != p.Second).Take(20).Select(p => $"runtime {p.First}, model {p.Second}")));
    }

    /// <summary>The lines that Lean prints for this file.</summary>
    private static async Task<string[]> OutputAsync(string lean, string? selfTests = null)
    {
        var file = Path.Combine(E2E.NewDirectory("model"), "Programs.lean");
        await File.WriteAllTextAsync(file, lean);
        var run = await Cli.InToolEnvironmentAsync(async () =>
        {
            var library = await new LeanRunner("lake", TimeSpan.FromMinutes(10)).BuildLibraryAsync(E2E.ProofRoot);
            Assert.AreEqual(ToolOutcome.Ok, library.Outcome, library.Diagnostic);
            if (selfTests is not null)
            {
                var built = await ProcessRunner.RunAsync("lake", ["build", selfTests], E2E.ProofRoot, TimeSpan.FromMinutes(10));
                Assert.AreEqual(0, built.ExitCode, built.StandardOutput + built.StandardError);
            }

            return await ProcessRunner.RunAsync("lake", ["env", "lean", file], E2E.ProofRoot, TimeSpan.FromMinutes(10));
        });
        Assert.AreEqual(0, run.ExitCode, run.StandardOutput + run.StandardError);
        return run.StandardOutput.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    // Wrapping a ReverseIterator makes the calls visible and forces the enumerator path even for two empty arrays.
    private sealed class Traced(IEnumerable<int> source, string side, List<string> log, string? fault) : IEnumerable<int>
    {
        private void Call(string method)
        {
            log.Add(method + side);
            if (method + side == fault)
            {
                throw new InvalidOperationException("Injected " + fault);
            }
        }

        public IEnumerator<int> GetEnumerator()
        {
            Call("open");
            return new Cursor(source.GetEnumerator(), Call);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Cursor(IEnumerator<int> inner, Action<string> call) : IEnumerator<int>
        {
            public int Current
            {
                get
                {
                    call("read");
                    return inner.Current;
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                call("move");
                return inner.MoveNext();
            }

            public void Reset() => throw new NotSupportedException();

            public void Dispose()
            {
                inner.Dispose();
                call("close");
            }
        }
    }

    [TestMethod]
    public async Task EnumeratorCallsAndFinallyAgreeWithLinq()
    {
        var lean = new StringBuilder(Prelude).Append("""
            open Selvage.Program.Finite
            def tracePair (xs ys : List Nat) (fault : Option Event) : IO Unit := do
              let (b, log) := Finite.run xs.reverse ys.reverse fault
              let answer := match b with | none => "throw" | some value => toString value
              IO.println (answer ++ " " ++ String.intercalate " " (log.map fun e => ((reprStr e).splitOn ".").getLast!))

            """);
        List<string> expected = [];
        (int[], int[])[] pairs = [([], []), ([1], []), ([], [1]), ([1, 2], [1, 2]), ([1, 2], [1, 3]), ([1, 2], [3, 2]),
            ([1, 2], [2]), ([2], [1, 2])];
        foreach (var (a, b) in pairs)
        {
            foreach (var fault in new string?[] { null, "openL", "openR", "moveL", "moveR", "readL", "readR", "closeL", "closeR" })
            {
                List<string> log = [];
                var left = new Traced(Enumerable.Reverse(a), "L", log, fault);
                var right = new Traced(Enumerable.Reverse(b), "R", log, fault);
                for (var pass = 0; pass < 2; pass++)
                {
                    log.Clear();
                    string result;
                    try
                    {
                        result = left.SequenceEqual(right) ? "true" : "false";
                    }
                    catch (InvalidOperationException ex) when (ex.Message == "Injected " + fault)
                    {
                        result = "throw";
                    }

                    expected.Add(result + " " + string.Join(" ", log));
                    var failure = fault is null ? "none" : $"(some .{fault})";
                    lean.Append(CultureInfo.InvariantCulture, $"\n#eval tracePair [{string.Join(",", a)}] [{string.Join(",", b)}] {failure}\n");
                }
            }
        }

        await AgreeAsync(lean.ToString(), expected);
    }

    /// <summary>Methods that join their parameters, with the texts each one makes on the way from the left.</summary>
    private const string JoinMethods = """
        public static string Two(string a, string b) => a + b;
        public static string Called(string a, string b) => string.Concat(a, b);
        public static string Three(string a, string b, string c) => a + b + c;
        public static string Four(string a, string b, string c, string d) => string.Concat(a, b, c, d);
        public static string Right(string a, string b, string c) => string.Concat(a, string.Concat(b, c));
        public static string Holes(string a, string b) => $"{a}: {b}";
        public static string Around(string a) => ": " + a + ": ";
        public static string Empty(string a) => string.Concat(a, null, "");
        public static string Alone(string a) => $"{a}";
        public static int Length(string a, string b) => (a + b).Length;
        public static int First(string a, string b) => (a + b)[0];
        public static int Second(string a, string b) => (a + b)[1];
        public static int Starts(string a, string b) => (a + b).StartsWith("x\ud83d", System.StringComparison.Ordinal) ? 1 : 0;
        public static int StartsX(string a, string b) => (a + b).StartsWith('x') ? 1 : 0;
        public static int Ends(string a, string b) => (a + b).EndsWith("\ude00x", System.StringComparison.Ordinal) ? 1 : 0;
        public static int EndsX(string a, string b) => (a + b).EndsWith('x') ? 1 : 0;
        public static int EndsWhole(string a, string b) => (a + b).EndsWith("xx", System.StringComparison.Ordinal) ? 1 : 0;
        public static int Same(string a, string b, string c) => a + b == b + c ? 1 : 0;
        public static string Five(string a, string b, string c) => a + b + c + a + b;
        public static string Path(string a, string b, string c) => a + ": " + b + ": " + c;
        public static string Changed(string a, string b) { var parts = new[] { a, b }; var text = string.Concat(parts); parts[0] = "x"; parts[1] = null; return text; }
        public static string Array(string a) => string.Concat(new[] { a });
        public static string Nothing(string a) => string.Concat(new string[0]);
        public static string Missing(string a) => string.Concat(new string[300 - 297]);
        public static int Measured(string a, string b) => (a + b + a + b + a).Length;
        public static string Long(string a, string b, string c) => $"{a}: {b}: {c}";
        public static string Coalesced(string a, string b, string c) => $"{a}: {b ?? "x"}: {c}";
        public static string Decided(string a, string b, string c) => $"{a}: {(c == null ? "x" : c)}: {b}";
        public static string Nested(string a, string b) => $"{a}: {$"{b}: {a}: {b}"}: {a}";
        public static string Resumed(string a, string b, string c) { try { return $"{a}: {b}: {c ?? throw new System.ArgumentException("x")}"; } catch (System.ArgumentException) { return $"{b}: {a}: {b}"; } }
        public static string Passes(string a, string b, string c) { string text = null; for (int i = 0; i < 2; i++) text = $"{a}: {(i == 0 ? b : c)}: {a}"; return text; }
        public static int Sizes(string a, string b, string c) => $"{a}: {b}: {c}".Length * 1000 + $"{c}: {b}: {a}: ".Length;
        public static int Start(string a, string b, string c) => $"{a}: {b}: {c}"[0];
        public static string Picked(string a, string b)
        {
            var h = new System.Runtime.CompilerServices.DefaultInterpolatedStringHandler(0, 1);
            var g = new System.Runtime.CompilerServices.DefaultInterpolatedStringHandler(65535, 65535);
            (a == null ? ref h : ref g).AppendFormatted(b);
            return h.ToStringAndClear() + ": " + g.ToStringAndClear();
        }
        """;

    /// <summary>
    /// Joined texts (ADR-31), for all combinations of null, the empty text, one character and a surrogate pair as two to five parts. The model knows the number of a joined
    /// text only from the functions of its world. With those of the texts that occur, as a start of a proof has them, the text has to be the one of the runtime. The length and the
    /// first character do not depend on them, so they have to be right with the functions that say nothing.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task JoinedTextsAreThoseOfTheRuntime(OptimizationLevel optimization)
    {
        var image = Compile($"public static class T\n{{\n{JoinMethods}\n}}\n", optimization);
        string?[] parts = [null, "", "x", "\ud83d\ude00"];
        string?[][] Combinations(int count) => count == 0 ? [[]] : [.. Combinations(count - 1).SelectMany(c => parts.Select(p => (string?[])[.. c, p]))];
        var made = Combinations(4).Select(c => string.Concat(c)).SelectMany(t => new[] { t, t + ": ", ": " + t }).Concat(Combinations(2).SelectMany(c => new[] { c[0] + ": " + c[1], ": " + c[0] + ": " }))
            .Concat(Combinations(5).Select(c => string.Concat(c))).Concat(Combinations(3).SelectMany(c => new[] { c[0] + ": " + c[1] + ": ", c[0] + ": " + c[1] + ": " + c[2] }))
            .Concat(Combinations(2).Select(c => (Before: c[0] + ": ", Inner: $"{c[1]}: {c[0]}: {c[1]}", c)).SelectMany(n => new[] { n.Before + n.Inner, n.Before + n.Inner + ": ", n.Before + n.Inner + ": " + n.c[0] }));
        var known = ProgramText.Texts(made.Distinct(StringComparer.Ordinal).Select(t => KeyValuePair.Create(IrText.Number(t), t)));
        var lean = new StringBuilder(Prelude).Append(CultureInfo.InvariantCulture, $$"""
            def known : List (Nat × List Nat) := {{known}}

            /-- The arguments are the positions of their texts in the list, or null. -/
            def joined (name : String) (i : Image) (inputs : List (List (Option Nat))) : IO Unit := match load i, i.text, i.textFields with
              | some p, some c, some (number, length) => do
                if !p.valid then IO.println s!"{name}: invalid"
                let heap := known.map fun (n, u) => Obj.inst (some c) [c] fun f => if f = length then .num (.i32 (.ofNat 32 u.length)) else if f = number then .big n else .code 0
                for args in inputs do
                  let ends (texts : Texts) (shown : Int × BitVec 32 → String) : String := match enter p i.entry (args.map .ref) with
                    | none => "no entry"
                    | some f => match run p 2000 f ⟨heap, fun _ => .ref none, texts⟩ with
                      | .returned (some (.num (.i32 b))) _ => toString b.toInt
                      | .returned (some (.ref none)) _ => "null"
                      | .returned (some v) w => ((i.textOf w.heap v).map shown).getD "no text"
                      | .threw e _ => s!"threw {e.label}"
                      | _ => "stuck"
                  IO.println s!"{name}: {ends (.of known) fun t => toString ((named known t).getD [0, 0, 0])}"
                  -- A character behind the first one, and whether two texts are the same, is what the functions say.
                  if !["Second", "Same", "Starts", "Ends", "EndsX", "EndsWhole"].contains name then
                    IO.println s!"{name}: {ends .base fun t => s!"{t.2.toNat} {if t.2 = 0 then 0 else t.1 / firstPlace}"}"
              | _, _, _ => IO.println s!"{name}: does not decode"


            """);
        var order = made.Distinct(StringComparer.Ordinal).OrderBy(IrText.Number).ToList();
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], texts: IrText.Number);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            Assert.AreEqual(method.Name != "Alone", extraction.Image.Externals.Any(e => e.Kind is ExternalKind.Join or ExternalKind.JoinAll or ExternalKind.Builder), method.Name);
            var inputs = Combinations(method.GetParameters().Length);
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval joined \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs.Select(i => "[" + string.Join(", ", i.Select(t => t is null ? "none" : $"some {order.IndexOf(t)}")) + "]"))}]\nend {method.Name}\n\n");
            foreach (var input in inputs)
            {
                object? result;
                try
                {
                    result = method.Invoke(null, input);
                }
                catch (TargetInvocationException e)
                {
                    result = e.InnerException;
                }

                var whole = result switch
                {
                    string text => "[" + string.Join(", ", text.Select(c => (int)c)) + "]",
                    Exception exception => Threw(exception),
                    _ => Convert.ToString(result, CultureInfo.InvariantCulture),
                };
                expected.Add($"{method.Name}: {whole}");
                if (method.Name is not ("Second" or "Same" or "Starts" or "Ends" or "EndsX" or "EndsWhole"))
                {
                    expected.Add($"{method.Name}: {(result is string joinedText ? $"{joinedText.Length} {(joinedText.Length == 0 ? 0 : (int)joinedText[0])}" : whole)}");
                }
            }
        }

        await AgreeAsync(lean.ToString(), expected);
        Assert.Contains("Four: [120, 55357, 56832, 120]", expected);
        Assert.Contains("Five: [120, 55357, 56832, 120, 55357, 56832]", expected);
        Assert.Contains("Second: threw indexOutOfRange", expected);
        Assert.Contains("Long: [120, 58, 32, 55357, 56832, 58, 32, 120]", expected);
    }

    private const string ArrayMethods = """
        using System.Linq; using System.Collections.Generic;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Wide : long { A, B = 5000000000 }
        public sealed class Item { public int V; }
        public static class T
        {
            static bool Alike(Item a, Item b) => a == null ? b == null : b != null && a.V == b.V;
            public static bool Recent(int[] a, int[] b, int i) => Enumerable.SequenceEqual(Enumerable.Reverse(a), Enumerable.Reverse(b));
            public static bool Compared(Item[] a, Item[] b, int i) => Enumerable.SequenceEqual(a, b, EqualityComparer<Item>.Create(Alike));
            public static int At(int[] a, int[] b, int i) => a[i];
            public static long AtLong(long[] a, long[] b, int i) => a[i];
            public static int AtEnum(Tone[] a, Tone[] b, int i) => (int)a[i];
            public static long AtWide(Wide[] a, Wide[] b, int i) => (long)a[i];
            public static int AtItem(Item[] a, Item[] b, int i) => a[i] == null ? -7 : a[i].V;
            public static int Dereference(Item[] a, Item[] b, int i) => a[i].V;
            public static int Length(Item[] a, Item[] b, int i) => checked(a.Length + i);
            public static bool Missing(int[] a, int[] b, int i) => a == null || b != null;
            public static bool Identical(long[] a, long[] b, int i) => a == b;
            public static long Sum(long[] a, long[] b, int i) { var s = 0L; for (var n = i; n < a.Length; n++) s = checked(s + a[n]); return s; }
            public static int Last(int[] a, int[] b, int i) { if (i < 0) return a[i]; while (i < a.Length) i++; return a[i - 1]; }
            public static bool Numbers(int[] a, int[] b, int i) { if (a.Length != b.Length) return false; for (var n = 0; n < a.Length; n++) if (a[n] != b[n]) return false; return true; }
            public static bool Items(Item[] a, Item[] b, int i) { if (a == null) return b == null; if (b == null || a.Length != b.Length) return false; for (var n = 0; n < a.Length; n++) if (!Alike(a[n], b[n])) return false; return true; }
            // Loops that keep references in local variables, read one entry too many, or write to what the method has made (issue 580).
            public static int Dearest(Item[] a, Item[] b, int i) { Item best = null; for (var n = 0; n < a.Length; n++) { var x = a[n]; if (x != null && (best == null || x.V > best.V)) best = x; } return best == null ? i : best.V; }
            public static bool Held(long[] a, long[] b, int i) { var all = i > 0 ? a : b; var n = 0; while (n < all.Length) { if (all[n] > 0) return true; n++; } return false; }
            public static long Beyond(long[] a, long[] b, int i) { var s = 0L; for (var n = 0; n <= a.Length; n++) s = unchecked(s + a[n]); return s; }
            public static int Gathered(Item[] a, Item[] b, int i) { var sum = new Item(); var signs = new int[2]; for (var n = 0; n < a.Length; n++) { if (a[n] == null) signs[0] = signs[0] + 1; else { sum.V = unchecked(sum.V + a[n].V); signs[1] = n; } } return unchecked(sum.V * 100 + signs[0] * 10 + signs[1]); }
        }
        """;

    /// <summary>Arrays of every kind of entry (ADR-10): null, empty, with missing entries, the same one twice, and an index before, in and beyond them.</summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ArraysBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var expected = await ItemsAgreeAsync(ArrayMethods, optimization, ProgramShape.Array);
        foreach (var ends in new[] { ": threw nullReference", ": threw indexOutOfRange", ": 1", ": 0", ": -7", ": 2147483647" })
        {
            Assert.Contains(l => l.EndsWith(ends, StringComparison.Ordinal), expected);
        }
    }

    private const string NewArrayMethods = """
        using System; using System.Linq; using System.Collections.Generic;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Small : byte { None, Some = 200 }
        public enum Wide : long { A, B = 5000000000 }
        public class Cell { public int A; public Cell[] Below; public string[] Names; public virtual int Kind() => 10; }
        public class Sub : Cell { public override int Kind() => 20; }
        public sealed class Last : Sub { }
        public static class T
        {
            static int Fault(int a) => throw new InvalidOperationException();
            static bool Alike(int a, int b) => a == b;
            static int[] Row(int a, int b) => new[] { a, b };
            static int[] AfterStore(int[] x, int[] y) { x[0] = 1; return y; }
            public static long OfSbyte(long v) { var x = new sbyte[3]; x[1] = unchecked((sbyte)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfByte(long v) { var x = new byte[3]; x[1] = unchecked((byte)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfShort(long v) { var x = new short[3]; x[1] = unchecked((short)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfUshort(long v) { var x = new ushort[3]; x[1] = unchecked((ushort)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfChar(long v) { var x = new char[3]; x[1] = unchecked((char)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfInt(long v) { var x = new int[3]; x[1] = unchecked((int)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfUint(long v) { var x = new uint[3]; x[1] = unchecked((uint)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfLong(long v) { var x = new long[3]; x[1] = unchecked((long)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfUlong(long v) { var x = new ulong[3]; x[1] = unchecked((ulong)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfTone(long v) { var x = new Tone[3]; x[1] = unchecked((Tone)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfSmall(long v) { var x = new Small[3]; x[1] = unchecked((Small)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static long OfWide(long v) { var x = new Wide[3]; x[1] = unchecked((Wide)v); x[2] = x[1]; return unchecked((long)x[1] * 3 + (long)x[2] + (long)x[0]); }
            public static bool OfBool(bool a, bool b) { var x = new[] { a, false, b }; x[1] = !a; return x[0] ? x[2] : x[1] != b; }
            public static int Zeros(int a) { var x = new[] { 0, a, 2 }; return unchecked(x[0] * 100 + x[1] * 10 + x[2]); }
            public static int Length(int a) => unchecked(new int[3].Length + a + new long[0].Length);
            public static int Negative(bool a) => new int[a ? 2 : -1].Length;
            public static int Store(int i, int v) { var x = new int[3]; x[i] = v; return unchecked(x[0] + 10 * x[1] + 100 * x[2]); }
            public static int Load(int i) { var x = new[] { 4, 5 }; return x[i]; }
            public static int NullStore(int v) { int[] x = null; x[v] = v; return 1; }
            public static int NullLength(int v) { Cell[] x = null; return x.Length; }
            public static int SecondThrows(int a, int b) { var x = new[] { a, checked(a + b) }; return x[1]; }
            public static int ValueBeforeIndex(int i) { var x = new int[2]; x[i] = Fault(i); return x[0]; }
            public static int ValueBeforeNull(int i) { int[] x = null; x[i] = Fault(i); return 1; }
            public static int Written(int a) { var x = new int[2]; try { x[0] = a; x[a] = 3; x[1] = checked(a + 5); } catch (IndexOutOfRangeException) { return unchecked(x[0] + 1); } return x[1]; }
            public static int Virtual(bool a) { var x = new Cell[2]; x[0] = new Sub(); x[1] = a ? x[0] : new Cell(); return x[1].Kind(); }
            public static int Missing(int i) { var x = new Cell[2]; x[1] = new Last(); x[0] = null; return x[i] == null ? 1 : x[i] is Last ? 2 : 3; }
            public static bool Alias(bool a) { var x = new Cell[1]; var y = a ? x : new Cell[1]; y[0] = new Cell(); return x[0] == null; }
            public static int Nested(int a) { var c = new Cell { Below = new[] { new Cell { A = a }, null } }; c.Below[1] = c; return unchecked(c.Below[1].Below[0].A + c.Below.Length); }
            public static int Called(int a, int b) { var x = Row(a, b); var y = Row(b, a); x[0] = 7; return unchecked(x[0] + x[1] - y[0]); }
            public static bool Texts(bool a) { var x = new[] { a ? "a" : null, "b" }; return x[0] == "a" ? x[1] == "b" : x[0] == null; }
            public static bool TextStored(bool a) { var c = new Cell { Names = new string[2] }; c.Names[a ? 1 : 0] = "n"; return c.Names[1] == "n" && c.Names[0] == null; }
            static bool Same(object x, object y) => x == y;
            public static bool TextsAreOne(bool a) { var x = new[] { "a" }; var y = a ? x : new[] { "a" }; return ReferenceEquals(x, y); }
            public static bool TextsHandedOn(bool a) { var x = new[] { "a" }; return Same(x, a ? x : new[] { "a" }); }
            public static bool SameEmpty(bool a) => (object)Array.Empty<int>() == (object)(a ? Array.Empty<int>() : new int[0]);
            public static bool OtherEmpty(bool a) => (object)Array.Empty<int>() == (object)Array.Empty<long>();
            public static int EmptyText(bool a) { var x = a ? Array.Empty<string>() : new string[1]; return x == null ? -1 : x.Length; }
            public static int EmptyLoad(int i) => Array.Empty<long>().Length + (Array.Empty<long>()[i] > 3 ? 1 : 0);
            // Reverse copies the entries when it is read, not when it is called: the store comes after the first call. No variable takes what it returns (ADR-13).
            public static bool LazyReverse(int a) { var x = new[] { a, 2 }; var y = new[] { 1, 2 }; return Enumerable.SequenceEqual(Enumerable.Reverse(x), Enumerable.Reverse(AfterStore(x, y))); }
            public static bool Compared(bool a, int b) => Enumerable.SequenceEqual(new[] { b, a ? 2 : 3 }, new[] { b, 2 }, EqualityComparer<int>.Create(Alike));
            // The comparer sees references: .NET shares the literal, and the model says nothing.
            public static bool TextsCompared(bool a) => Enumerable.SequenceEqual(new[] { "a" }, new[] { "a" }, EqualityComparer<object>.Create((x, y) => ReferenceEquals(x, y)));
            // The comparer stores into an array it has not read yet.
            public static bool StoringComparer(bool a) { var x = new[] { 1, 2 }; var y = new[] { 1, 2 }; return Enumerable.SequenceEqual(x, y, EqualityComparer<int>.Create((p, q) => { if (a) x[1] = 3; return p == q; })); }
            // Entries of a class derived from that of the variable: the runtime refuses the store.
            public static int WrongClass(bool a) { Cell[] x = new Sub[1]; x[0] = a ? new Sub() : new Cell(); return 1; }
        }
        """;

    /// <summary>
    /// New arrays (ADR-29): every width of an entry with the ends of its range, a length below zero, an index before and beyond, the order of value, null and index, an entry
    /// of a derived class, <c>Array.Empty</c>, and what is read later than it is written.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task NewArraysBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var image = Compile(NewArrayMethods, optimization);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], texts: Selvage.Frontend.Ir.IrText.Number);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var inputs = Inputs(method).ToList();
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval report \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]"))}]\nend {method.Name}\n\n");
            // Where the model says nothing, nothing is proven: what the runtime does there stands in the table.
            expected.AddRange(inputs.Select(i => $"{method.Name}: {Run(method, i)}").Select(l => l is "WrongClass: threw other" or "TextsCompared: 1" or "StoringComparer: 0" ? method.Name + ": stuck" : l));
        }

        await AgreeAsync(lean.ToString(), expected);
        foreach (var line in new[]
        {
            "Negative: threw overflow", "Store: threw indexOutOfRange", "NullStore: threw nullReference", "SecondThrows: threw overflow", "ValueBeforeIndex: threw invalidOperation", "ValueBeforeNull: threw invalidOperation",
            "Virtual: 20", "SameEmpty: 1", "SameEmpty: 0", "TextsAreOne: 1", "TextsAreOne: 0", "TextsHandedOn: 1", "TextsHandedOn: 0", "OtherEmpty: 0", "EmptyText: 0", "LazyReverse: 1", "Compared: 1", "WrongClass: 1", "WrongClass: stuck", "TextsCompared: stuck", "StoringComparer: 1", "StoringComparer: stuck",
        })
        {
            Assert.Contains(line, expected, line);
        }
    }

    /// <summary>
    /// The facts about arrays the kinds of the model rest on (ECMA-335 I.8.7.1): an <c>int[]</c> can be a <c>uint[]</c> and one of an enum, a <c>byte[]</c> no <c>bool[]</c> and a
    /// <c>ushort[]</c> no <c>char[]</c>, an array of a class one of a class derived from it, and <c>Array.Empty</c> returns one object for each type.
    /// </summary>
    [TestMethod]
    public void TheRuntimeTreatsTheseArraysAsOneAnother()
    {
        foreach (var (made, others) in new (Array, Type[])[]
        {
            (new int[1], [typeof(uint[]), typeof(DayOfWeek[])]), (new long[1], [typeof(ulong[])]), (new sbyte[1], [typeof(byte[])]), (new short[1], [typeof(ushort[])]), (new string[1], [typeof(object[])]),
        })
        {
            foreach (var other in others)
            {
                Assert.IsTrue(other.IsInstanceOfType(made), $"{made.GetType()} as {other}");
            }
        }

        Assert.IsFalse(typeof(bool[]).IsInstanceOfType(new byte[1]));
        Assert.IsFalse(typeof(bool[]).IsInstanceOfType(new sbyte[1]));
        Assert.IsFalse(typeof(char[]).IsInstanceOfType(new ushort[1]));
        Assert.IsFalse(typeof(char[]).IsInstanceOfType(new short[1]));
        Assert.IsFalse(typeof(byte[]).IsInstanceOfType(new bool[1]));
        Assert.IsFalse(typeof(ushort[]).IsInstanceOfType(new char[1]));
        Assert.IsFalse(typeof(int[]).IsInstanceOfType(new long[1]));
        Assert.AreSame(Array.Empty<Version>(), Array.Empty<Version>());
        // The length in a variable: for [] the compiler takes Array.Empty, and CA1825 asks for it in place of a literal 0.
        var none = 0;
        Assert.AreNotSame(Array.Empty<int>(), new int[none]);
        Assert.AreNotSame((object)Array.Empty<int>(), Array.Empty<uint>());
    }

    private const string ListMethods = """
        using System.Collections.Generic; using System.Linq;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Wide : long { A, B = 5000000000 }
        public sealed class Item { public int V; }
        public static class T
        {
            static bool Alike(Item a, Item b) => a == null ? b == null : b != null && a.V == b.V;
            static bool Never(Item a, Item b) => false;
            static bool Smaller(int a, int b) => a < b;
            static bool Dereferences(Item a, Item b) => a.V == b.V;
            static int Number(List<Item> list, Item x) { var n = 0; for (var i = 0; i < list.Count; i++) if (Alike(list[i], x)) n++; return n; }
            public static int At(List<int> a, List<int> b, int i) => a[i];
            public static long AtLong(List<long> a, List<long> b, int i) => a[i];
            public static int AtEnum(List<Tone> a, List<Tone> b, int i) => (int)a[i];
            public static long AtWide(List<Wide> a, List<Wide> b, int i) => (long)a[i];
            public static int AtItem(List<Item> a, List<Item> b, int i) => a[i] == null ? -7 : a[i].V;
            public static int Count(List<Item> a, List<Item> b, int i) => checked(a.Count + i);
            public static bool Identical(List<long> a, List<long> b, int i) => a == b;
            public static int Mixed(List<int> a, List<int> b, int i) { var sum = i; for (var n = 0; n < a.Count; n++) sum = unchecked(sum * 31 + a[n]); return sum; }
            public static int FirstAbove(List<long> a, List<long> b, int i) { for (var n = 0; n < a.Count; n++) if (a[n] > i) return n; return -1; }
            public static int LastValue(List<Item> a, List<Item> b, int i) { var last = i; var n = a.Count; while (n > 0) { n--; last = a[n].V; } return last; }
            public static bool Positions(List<Item> a, List<Item> b, int i) { if (a == null) return b == null; if (b == null || a.Count != b.Count) return false; for (var n = 0; n < a.Count; n++) if (!Alike(a[n], b[n])) return false; return true; }
            public static bool Sequence(List<Item> a, List<Item> b, int i) => a.SequenceEqual(b, EqualityComparer<Item>.Create(Alike));
            public static bool SequenceNever(List<Item> a, List<Item> b, int i) => a.SequenceEqual(b, EqualityComparer<Item>.Create(Never));
            public static bool SequenceThrows(List<Item> a, List<Item> b, int i) => a.SequenceEqual(b, EqualityComparer<Item>.Create(Dereferences));
            public static bool SequenceOrdered(List<int> a, List<int> b, int i) => a.SequenceEqual(b, EqualityComparer<int>.Create(Smaller));
            public static bool AnyOrder(List<Item> a, List<Item> b, int i) { if (a.Count != b.Count) return false; for (var n = 0; n < a.Count; n++) if (Number(a, a[n]) != Number(b, a[n])) return false; return true; }
        }
        """;

    /// <summary>
    /// Lists and the methods of .NET the model states itself (ADR-14): Count, the indexer, SequenceEqual with the comparer that is passed. The runtime decides
    /// whether they are stated right: null instead of a list, different lengths, a comparer that throws, is not symmetric or refuses everything.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ListsBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var expected = await ItemsAgreeAsync(ListMethods, optimization, ProgramShape.List);
        foreach (var name in new[] { "Positions", "Sequence", "AnyOrder" })
        {
            Assert.Contains(name + ": 1", expected);
            Assert.Contains(name + ": 0", expected);
        }

        Assert.Contains("Sequence: threw argumentNull", expected);
        Assert.Contains("SequenceNever: 1", expected, "Two empty lists; the comparer is not asked.");
        Assert.Contains("SequenceThrows: threw nullReference", expected);
        Assert.Contains("At: threw nullReference", expected);
        Assert.Contains("At: threw argumentOutOfRange", expected);

        // issue 580: loops that read the entries, to the end, to the first that decides, and to one that is null.
        Assert.Contains(e => e.StartsWith("Mixed: ", StringComparison.Ordinal) && !e.Contains("threw", StringComparison.Ordinal), expected);
        Assert.Contains("FirstAbove: 1", expected);
        Assert.Contains("FirstAbove: -1", expected);
        Assert.Contains("LastValue: threw nullReference", expected);
    }

    /// <summary>The same behind <c>IReadOnlyList</c>, with a list and with an array there (issue 117, ADR-61). Which exception an index outside ends in the model does not say.</summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ListsBehindAnInterfaceBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var source = ListMethods.Replace("List<", "IReadOnlyList<", StringComparison.Ordinal);
        foreach (var arrays in new[] { false, true })
        {
            var expected = await ItemsAgreeAsync(source, optimization, ProgramShape.List, arrays);
            Assert.Contains("At: threw nullReference", expected);
            Assert.Contains("At: threw other", expected);
            Assert.Contains("Positions: 1", expected);
        }
    }

    private const string ForeachMethods = """
        using System.Collections.Generic;
        public enum Tone { Low, Mid = 5, High = -3 }
        public sealed class Item { public int V; }
        public static class T
        {
            static int Half(int x) { if (x < 0) throw new System.ArgumentException("x"); return x / 2; }
            static int Within(List<int> a, int i) { foreach (var x in a) { if (x > i) return x; } return -9; }
            public static long Sum(List<int> a, List<int> b, int i) { var sum = 0L; foreach (var x in a) sum += x; return sum; }
            public static long SumLong(List<long> a, List<long> b, int i) { var sum = 0L; foreach (var x in a) sum = unchecked(sum * 3 + x); return sum; }
            public static int SumChecked(List<int> a, List<int> b, int i) { var sum = 0; foreach (var x in a) sum = checked(sum + x); return sum; }
            public static int Find(List<int> a, List<int> b, int i) { var at = 0; foreach (var x in a) { if (x == 5) return at; at++; } return -1; }
            public static int Leave(List<int> a, List<int> b, int i) { var n = 0; foreach (var x in a) { if (x < 0) continue; n++; if (n > i) break; } return n; }
            public static int Tones(List<Tone> a, List<Tone> b, int i) { var n = 0; foreach (var x in a) if (x == Tone.Mid) n++; return n; }
            public static int Items(List<Item> a, List<Item> b, int i) { var n = 0; foreach (var x in a) n = unchecked(n * 2 + (x == null ? 1 : x.V)); return n; }
            public static int ItemsRead(List<Item> a, List<Item> b, int i) { var n = 0; foreach (var x in a) n = unchecked(n + x.V); return n; }
            public static int Throws(List<int> a, List<int> b, int i) { var n = 0; foreach (var x in a) n += Half(x); return n; }
            public static int Called(List<int> a, List<int> b, int i) => unchecked(Within(a, i) + Within(b, 0));
            public static int After(List<int> a, List<int> b, int i) { var n = 0; foreach (var x in a) n++; foreach (var x in b) n += 10; return n; }
            public static int Each(List<int> a, List<int> b, int i) { var n = 0; foreach (var x in a) foreach (var y in b) if (x == y) n++; return n; }
            public static int Kept(List<int> a, List<int> b, int i) { var n = 0; foreach (var x in a) { a = b; n++; } return n; }
            public static int Caught(List<int> a, List<int> b, int i) { var n = 0; try { foreach (var x in a) n += Half(x); } catch (System.ArgumentException) { n = -n - 1; } return n; }
        }
        """;

    private static void HasEveryEndOfForeach(List<string> expected)
    {
        foreach (var end in new[] { "Sum: threw nullReference", "Sum: 0", "SumChecked: threw overflow", "Find: 1", "Find: -1", "ItemsRead: threw nullReference", "Throws: threw argument", "After: 22", "Each: 2" })
        {
            Assert.Contains(end, expected);
        }
    }

    // issue 572
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ForeachOverAnArrayBehavesInTheModelAsOnTheRuntime(OptimizationLevel optimization)
        => HasEveryEndOfForeach(await ItemsAgreeAsync(Regex.Replace(ForeachMethods, @"List<(\w+)>", "$1[]"), optimization, ProgramShape.Array));

    // issue 572
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ForeachOverAListBehavesInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        HasEveryEndOfForeach(await ItemsAgreeAsync(ForeachMethods, optimization, ProgramShape.List));
        foreach (var arrays in new[] { false, true })
        {
            HasEveryEndOfForeach(await ItemsAgreeAsync(ForeachMethods.Replace("List<", "IReadOnlyList<", StringComparison.Ordinal), optimization, ProgramShape.List, arrays));
        }
    }

    /// <summary>What C# makes for <c>[a]</c> behind the interface counts and answers like a list, and throws another exception for an index outside. So the model names none.</summary>
    [TestMethod]
    public void CollectionExpressionBehindAnInterfaceThrowsAnotherExceptionThanAList() // issue 117
    {
        IReadOnlyList<int> made = [7];
        IReadOnlyList<int> list = new List<int> { 7 };
        IReadOnlyList<int> array = new[] { 7 };
        Assert.HasCount(1, made);
        Assert.AreEqual(7, made[0]);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => made[1]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list[1]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => array[1]);
    }

    private const string WrittenMethods = """
        using System.Globalization;
        public enum Tone { Low, Mid = 5, High = -3, Last = int.MinValue }
        public enum Small : byte { None, Some = 200 }
        public enum Signed : sbyte { Below = -1 }
        public enum Bare { }
        public sealed class Item { public int V; public Tone T; }
        public readonly struct Pair(int v, Tone t) { public readonly int V = v; public readonly Tone T = t; }
        public static class T
        {
            public static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
            public static string Sum(int n) => unchecked(n + 1).ToString(CultureInfo.InvariantCulture);
            public static string Name(int n) => ((Tone)n).ToString();
            public static string Byte(int n) => unchecked((Small)n).ToString();
            public static string SByte(int n) => unchecked((Signed)n).ToString();
            public static string None(int n) => ((Bare)n).ToString();
            public static string Fields(int n) { var i = new Item { V = n, T = (Tone)n }; return i.V.ToString(CultureInfo.InvariantCulture) + i.T.ToString(); }
            public static string InStruct(int n) { var p = new Pair(n, (Tone)n); return p.T.ToString() + p.V.ToString(CultureInfo.InvariantCulture); }
            public static string Around(int n) => "<" + n.ToString(CultureInfo.InvariantCulture) + ">";
            public static string Loop(int n) { var text = ""; for (var i = 0; i < 3; i++) text += i.ToString(CultureInfo.InvariantCulture); return text; }
            public static int Length(int n) => n.ToString(CultureInfo.InvariantCulture).Length;
            public static int First(int n) => n.ToString(CultureInfo.InvariantCulture)[0];
            public static int Is(int n) => n.ToString(CultureInfo.InvariantCulture) == "-120" ? 1 : 0;
            public static int IsName(int n) => ((Tone)n).ToString() == "5" || ((Tone)n).ToString() == "Mid" ? 1 : 0;
            public static int NoNumber(int n) => n.ToString(CultureInfo.InvariantCulture) == "007" || n.ToString(CultureInfo.InvariantCulture) == "2147483648" ? 1 : 0;
        }
        """;

    private const string WrittenLongMethods = """
        using System; using System.Globalization;
        public sealed class Item { public long V; public int N; }
        public readonly struct Pair(long v) { public readonly long V = v; }
        public static class T
        {
            static long Checked(long n) => n < 0 ? throw new ArgumentOutOfRangeException(nameof(n)) : n;
            public static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);
            public static string Next(long n) => unchecked(n + 1).ToString(CultureInfo.InvariantCulture);
            public static string Narrow(long n) => unchecked((int)n).ToString(CultureInfo.InvariantCulture);
            public static string Widened(long n) { long w = unchecked((int)n); return w.ToString(CultureInfo.InvariantCulture); }
            public static string Fields(long n) { var i = new Item { V = n, N = unchecked((int)n) }; return i.V.ToString(CultureInfo.InvariantCulture) + i.N.ToString(CultureInfo.InvariantCulture); }
            public static string InStruct(long n) { var p = new Pair(n); return p.V.ToString(CultureInfo.InvariantCulture); }
            public static string Around(long n) => "<" + n.ToString(CultureInfo.InvariantCulture) + ">";
            public static string BesideNull(long n) => (string)null + n.ToString(CultureInfo.InvariantCulture) + "";
            public static string AllOfThem(long n) => string.Concat(new[] { n.ToString(CultureInfo.InvariantCulture), null, "" });
            public static string NoneOfThem(long n) => string.Concat(new string[0]) + n.ToString(CultureInfo.InvariantCulture);
            public static string Throws(long n) { var c = Checked(n); return c.ToString(CultureInfo.InvariantCulture); }
            public static int Length(long n) => n.ToString(CultureInfo.InvariantCulture).Length;
            public static int First(long n) => n.ToString(CultureInfo.InvariantCulture)[0];
            public static int Is(long n) => n.ToString(CultureInfo.InvariantCulture) == "-2147483649" ? 1 : 0;
            public static int IsLeast(long n) => n.ToString(CultureInfo.InvariantCulture) == "-9223372036854775808" ? 1 : 0;
            public static int IsMost(long n) => n.ToString(CultureInfo.InvariantCulture) == "9223372036854775807" ? 1 : 0;
            public static int IsNull(long n) => n.ToString(CultureInfo.InvariantCulture) == null || n.ToString(CultureInfo.InvariantCulture) == "" ? 1 : 0;
            public static int AsInt(long n) => n.ToString(CultureInfo.InvariantCulture) == unchecked((int)n).ToString(CultureInfo.InvariantCulture) ? 1 : 0;
            public static int AsUnsigned(long n) => n.ToString(CultureInfo.InvariantCulture) == unchecked((long)(uint)n).ToString(CultureInfo.InvariantCulture) ? 1 : 0;
            public static int NoNumber(long n) => n.ToString(CultureInfo.InvariantCulture) == "007" || n.ToString(CultureInfo.InvariantCulture) == "9223372036854775808" || n.ToString(CultureInfo.InvariantCulture) == "-0" ? 1 : 0;
        }
        """;

    /// <summary>
    /// The text of an int and that of an enum (ADR-64): every number of digits, zero, both signs, both ends of the range, and values with and without a name. The number the model makes has to be the one the
    /// text of the runtime has.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task NumbersAndNamesAreTheTextsOfTheRuntime(OptimizationLevel optimization) // issue 115
    {
        var expected = await TextsAgreeAsync<int>(WrittenMethods, optimization,
            [0, 1, 5, 7, -1, -3, 9, 10, -120, 200, 255, int.MaxValue, int.MinValue, int.MinValue + 1, .. Enumerable.Range(1, 9).Select(e => (int)Math.Pow(10, e)).SelectMany(p => new[] { p, p - 1, -p, 1 - p })]);
        Assert.Contains("Name: [77, 105, 100]", expected);
        Assert.Contains("Name: [45, 49]", expected);
        Assert.Contains("Number: [45, 50, 49, 52, 55, 52, 56, 51, 54, 52, 56]", expected);
        Assert.Contains("Is: 1", expected);
        Assert.DoesNotContain("NoNumber: 1", expected);
    }

    /// <summary>
    /// The text of a long (ADR-71): every number of digits, zero, both signs, both ends of the range, and what lies around the ends of an int and of 32 bits, where the numbers of two texts would be the same if only
    /// the lower half of the long stood in them.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task LongsAreTheTextsOfTheRuntime(OptimizationLevel optimization) // issue 574
    {
        var expected = await TextsAgreeAsync<long>(WrittenLongMethods, optimization,
            [0, 7, -7, .. new[] { int.MaxValue, int.MinValue, uint.MaxValue, 1L << 32, -(1L << 32) }.SelectMany(n => new[] { n - 1, n, n + 1 }), long.MaxValue, long.MaxValue - 1, long.MinValue, long.MinValue + 1,
                .. Enumerable.Range(0, 19).Select(e => Enumerable.Repeat(10L, e).Aggregate(1L, (a, b) => a * b)).SelectMany(p => new[] { p, p - 1, -p, 1 - p })]);
        string Units(string text) => "[" + string.Join(", ", text.Select(c => (int)c)) + "]";
        Assert.Contains("Number: " + Units("-9223372036854775808"), expected);
        Assert.Contains("Number: " + Units("9223372036854775807"), expected);
        Assert.Contains("Number: [48]", expected);
        Assert.Contains("Length: 20", expected);
        Assert.Contains("Throws: threw argumentOutOfRange", expected);
        foreach (var (never, method) in new[] { "Is", "IsLeast", "IsMost", "AsInt", "AsUnsigned" }.Select(m => (m + ": 0", m + ": 1")))
        {
            Assert.Contains(never, expected);
            Assert.Contains(method, expected);
        }

        Assert.DoesNotContain("NoNumber: 1", expected);
        Assert.DoesNotContain("IsNull: 1", expected);
    }

    /// <summary>Runs every method of T on every number, in .NET and in the model, and compares the texts.</summary>
    private static async Task<List<string>> TextsAgreeAsync<T>(string source, OptimizationLevel optimization, T[] numbers) where T : struct, IFormattable
    {
        var image = Compile(source, optimization);
        numbers = [.. numbers.Distinct()];
        var (body, expected, texts) = (new StringBuilder(), new List<string>(), new List<string> { "", "0", "01", "<" });
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], texts: IrText.Number);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            texts.AddRange(extraction.Image.Texts.Values);
            body.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval written \"{method.Name}\" Extracted.body [{string.Join(", ", numbers)}]\nend {method.Name}\n");
            foreach (var n in numbers)
            {
                object? result;
                try
                {
                    result = method.Invoke(null, [n]);
                }
                catch (TargetInvocationException e) when (e.InnerException is ArgumentOutOfRangeException)
                {
                    expected.Add($"{method.Name}: threw argumentOutOfRange");
                    continue;
                }

                expected.Add($"{method.Name}: {(result is string text ? "[" + string.Join(", ", text.Select(c => (int)c)) + "]" : Convert.ToString(result, CultureInfo.InvariantCulture))}");
                texts.AddRange(result is string made ? [made, .. method.Name == "Around" ? new[] { made[..^1] } : []] : []);
                texts.Add(n.ToString(null, CultureInfo.InvariantCulture));
            }
        }

        var known = ProgramText.Texts(texts.Distinct(StringComparer.Ordinal).Select(t => KeyValuePair.Create(IrText.Number(t), t)));
        var lean = new StringBuilder(Prelude).Append(CultureInfo.InvariantCulture, $$"""
            def known : List (Nat × List Nat) := {{known}}
            #eval ordered known && known.all marksDecimal

            def written (name : String) (i : Image) (inputs : List Int) : IO Unit := match load i with
              | some p => do
                if !p.valid then IO.println s!"{name}: invalid"
                for n in inputs do
                  IO.println s!"{name}: {match enter p i.entry [{{(typeof(T) == typeof(long) ? ".num (.i64 (.ofInt 64 n))" : ".num (.i32 (.ofInt 32 n))")}}] with
                    | none => "no entry"
                    | some f => match run p 2000 f ⟨[], fun _ => .ref none, .of known⟩ with
                      | .returned (some (.num (.i32 b))) _ => toString b.toInt
                      | .returned (some v) w => ((i.textOf w.heap v).map fun t => toString ((named known t).getD [0, 0, 0])).getD "no text"
                      | .threw e _ => s!"threw {e.label}"
                      | _ => "stuck"}"
              | none => IO.println s!"{name}: does not decode"


            """).Append(body);
        await AgreeAsync(lean.ToString(), ["true", .. expected]);
        return expected;
    }

    private const string PredicateMethods = """
        using System; using System.Collections.Generic; using System.Linq;
        public enum Tone { Low, Mid = 5, High = -3 }
        public enum Wide : long { A, B = 5000000000 }
        public sealed class Item { public int V; }
        public static class T
        {
            static bool Good(Item x) => x == null || x.V > 0;
            public static bool AllPositive(List<int> a, List<int> b, int i) => a.All(x => x > 0);
            public static bool AnyPositive(List<int> a, List<int> b, int i) => a.Any(x => x > 0);
            public static bool AllMore(List<int> a, List<int> b, int i) => a.All(x => x >= i);
            public static bool AnyLong(List<long> a, List<long> b, int i) => a.Any(x => x == i);
            public static bool Both(List<int> a, List<int> b, int i) => a.All(x => x > i) && b.Any(x => x > 0);
            public static bool AllLow(List<Tone> a, List<Tone> b, int i) => a.All(x => x != Tone.Mid);
            public static bool AnyThere(List<Item> a, List<Item> b, int i) => a.Any(x => x != null);
            public static bool AllGood(List<Item> a, List<Item> b, int i) => a.All(Good);
            public static bool AllRead(List<Item> a, List<Item> b, int i) => a.All(x => x.V > 0);
            public static bool AnyRead(List<Item> a, List<Item> b, int i) => a.Any(x => x.V > 0);
            public static bool Always(List<Item> a, List<Item> b, int i) => a.All(x => true) && !b.Any(x => false);
            public static int Calls(List<int> a, List<int> b, int i) { var n = 0; a.All(x => { n++; return x > 0; }); a.Any(x => { n += 100; return x > 0; }); return n; }
            public static bool Nothing(List<int> a, List<int> b, int i) { Func<int, bool> none = null; return a.Any(none); }
        }
        """;

    /// <summary>
    /// <c>Any</c> and <c>All</c> with a condition, over lists and arrays (ADR-63): null in the place of both, no entry, how often the condition runs, and one that throws.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ConditionsForEntriesBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 118
    {
        foreach (var shape in new[] { ProgramShape.List, ProgramShape.Array })
        {
            var source = shape == ProgramShape.List ? PredicateMethods : Regex.Replace(PredicateMethods, @"List<(\w+)>", "$1[]");
            var expected = await ItemsAgreeAsync(source, optimization, shape);
            foreach (var name in new[] { "AllPositive", "AnyPositive", "AllMore", "AnyLong", "AllLow", "AnyThere", "AllGood" })
            {
                Assert.Contains(name + ": 1", expected);
                Assert.Contains(name + ": 0", expected);
                Assert.Contains(name + ": threw argumentNull", expected);
            }

            Assert.Contains("AllRead: threw nullReference", expected);
            Assert.Contains("AnyRead: 1", expected);
            Assert.Contains("Calls: 101", expected, "Both stop at the first entry that decides.");
            Assert.Contains("Nothing: threw argumentNull", expected);
        }
    }

    private const string SearchMethods = """
        using System; using System.Collections.Generic; using System.Linq;
        public sealed class Item { public int V; }
        public static class T
        {
            static bool Good(Item x) => x == null || x.V > 0;
            public static bool Some(List<int> a, List<int> b, int i) => a.Any();
            public static int Size(List<Item> a, List<Item> b, int i) => a.Count();
            public static int Positive(List<int> a, List<int> b, int i) => a.Count(x => x > 0);
            public static int More(List<int> a, List<int> b, int i) => a.Count(x => x >= i) - b.Count(x => x >= i);
            public static int AllGood(List<Item> a, List<Item> b, int i) => a.Count(Good);
            public static int CountRead(List<Item> a, List<Item> b, int i) => a.Count(x => x.V > 0);
            public static int First(List<int> a, List<int> b, int i) => a.First(x => x > 0);
            public static int FirstMore(List<int> a, List<int> b, int i) => a.First(x => x >= i);
            public static bool FirstLong(List<long> a, List<long> b, int i) => a.First(x => x != 7) > i;
            public static int FirstThere(List<Item> a, List<Item> b, int i) => a.First(x => x != null).V;
            public static int OrZero(List<int> a, List<int> b, int i) => a.FirstOrDefault(x => x > 1);
            public static bool OrZeroLong(List<long> a, List<long> b, int i) => a.FirstOrDefault(x => x > i) == 0;
            public static int OrNull(List<Item> a, List<Item> b, int i) => a.FirstOrDefault(x => x != null && x.V > 0)?.V ?? 40;
            public static int FirstRead(List<Item> a, List<Item> b, int i) => a.FirstOrDefault(x => x.V > 5)?.V ?? 40;
            public static int Calls(List<int> a, List<int> b, int i) { var n = 0; a.FirstOrDefault(x => { n++; return x > 0; }); a.Count(x => { n += 100; return x > 0; }); return n; }
            public static int NoCount(List<int> a, List<int> b, int i) { Func<int, bool> none = null; return a.Count(none); }
            public static int NoFirst(List<int> a, List<int> b, int i) { Func<int, bool> none = null; return a.First(none); }
            public static int Made(List<int> a, List<int> b, int i) { var x = new[] { i, 1, 2 }; return x.Count(y => y > 1) + 10 * x.First(y => y != i) + 100 * x.FirstOrDefault(y => y > 2); }
        }
        """;

    /// <summary>
    /// <c>Any()</c>, <c>Count()</c>, <c>Count(p)</c>, <c>First(p)</c> and <c>FirstOrDefault(p)</c> over lists, arrays and what stands behind <c>IReadOnlyList</c> (ADR-74): null in the place of both, no
    /// entry, no match, how often the condition runs, and one that throws.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task SearchesBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 568
    {
        foreach (var (shape, type, arrays) in new[] { (ProgramShape.List, "List<$1>", false), (ProgramShape.Array, "$1[]", false), (ProgramShape.List, "IReadOnlyList<$1>", true) })
        {
            var expected = await ItemsAgreeAsync(Regex.Replace(SearchMethods, @"List<(\w+)>", type), optimization, shape, arrays);
            foreach (var name in new[] { "Some", "Size", "Positive", "More", "AllGood", "First", "FirstMore", "FirstLong", "FirstThere", "OrZero", "OrZeroLong", "OrNull", "CountRead", "FirstRead", "Calls", "NoCount", "NoFirst" })
            {
                Assert.Contains(name + ": threw argumentNull", expected, type);
            }

            foreach (var name in new[] { "First", "FirstMore", "FirstLong", "FirstThere" })
            {
                Assert.Contains(name + ": threw invalidOperation", expected, type);
            }

            Assert.Contains("Some: 1", expected);
            Assert.Contains("Some: 0", expected);
            Assert.Contains("Positive: 0", expected);
            Assert.Contains("Positive: 2", expected);
            Assert.Contains("OrZero: 0", expected);
            Assert.Contains("OrNull: 40", expected);
            Assert.Contains("CountRead: threw nullReference", expected);
            Assert.Contains("FirstRead: threw nullReference", expected);
        }
    }

    private const string QueryMethods = """
        using System; using System.Collections.Generic; using System.Linq;
        public sealed class Item { public int V; }
        public static class T
        {
            static int Mark(int[] r) { var s = r.Length + 1; for (var n = 0; n < r.Length; n++) s = s * 31 + r[n]; return s; }
            static int MarkList(List<int> r) { var s = r.Count + 1; for (var n = 0; n < r.Count; n++) s = s * 31 + r[n]; return s; }
            static int Triple(int x) => x * 3;
            public static int Kept(List<int> a, List<int> b, int i) => Mark(a.Where(x => x > 0).ToArray());
            public static int KeptList(List<int> a, List<int> b, int i) => MarkList(a.Where(x => x >= i).ToList());
            public static int Made(List<int> a, List<int> b, int i) => Mark(a.Select(x => x + i).ToArray());
            public static int MadeList(List<Item> a, List<Item> b, int i) => MarkList(a.Select(x => x == null ? 9 : x.V).ToList());
            public static long Wide(List<int> a, List<int> b, int i) { var r = a.Select(x => x * 3L).ToArray(); return r.Length < 1 ? -1 : r[r.Length - 1]; }
            public static int Objects(List<Item> a, List<Item> b, int i) { var r = a.Where(x => x != null).ToList(); return r.Count == 0 ? -1 : r[0].V; }
            public static bool SameObject(List<Item> a, List<Item> b, int i) { var r = a.Select(x => x).ToArray(); return r.Length >= 1 && r[0] == Enumerable.ToArray(a)[0]; }
            public static int Nulls(List<Item> a, List<Item> b, int i) => a.Where(x => x == null).ToArray().Length;
            public static int Group(List<int> a, List<int> b, int i) => Mark(a.Select(Triple).ToArray());
            public static int Chain(List<int> a, List<int> b, int i) => Mark(a.Where(x => x != 0).Where(x => x > -5).Select(x => x - 1).Where(x => x != 4).ToArray());
            public static int MapFirst(List<int> a, List<int> b, int i) => MarkList(a.Select(x => x + 1).Select(x => x * 2).Where(x => x > 0).ToList());
            public static int Two(List<int> a, List<int> b, int i) { var p = a.Where(x => x > 0); var q = b.Select(x => -x); return Mark(q.ToArray()) - Mark(p.ToArray()); }

            // When something runs: nothing before the end, per entry first the filter and then the projection, and all of it again for a second end.
            public static int Lazy(List<int> a, List<int> b, int i) { var n = 0; var q = a.Where(x => { n++; return x > 0; }); var before = n; var r = q.ToArray(); return before * 100 + n * 10 + r.Length; }
            public static int Order(List<int> a, List<int> b, int i) { var n = 1; a.Where(x => { n = n * 3 + 1; return x > 0; }).Select(x => { n = n * 3 + 2; return x; }).ToList(); return n; }
            public static int Turned(List<int> a, List<int> b, int i) { var n = 1; a.Select(x => { n = n * 3 + 2; return x; }).Where(x => { n = n * 3 + 1; return x > 0; }).ToArray(); return n; }
            public static int Twice(List<int> a, List<int> b, int i) { var n = 0; var q = a.Select(x => { n++; return x + n; }); var s = Mark(q.ToArray()); return s * 7 + Mark(q.ToArray()); }
            public static int Shared(List<int> a, List<int> b, int i) { var q = a.Where(x => x > 0); var r = q.Select(x => x + 1); return Mark(r.ToArray()) * 5 + Mark(q.ToArray()); }
            public static int Later(List<Item> a, List<Item> b, int i) { var q = a.Where(x => x != null && x.V > 0); if (a.Any() && Enumerable.ToArray(a)[0] != null) { Enumerable.ToArray(a)[0].V = 77; } var r = q.ToList(); return r.Count == 0 ? -1 : r[0].V; }
            public static int Limit(List<int> a, List<int> b, int i) { var k = 0; var q = a.Where(x => x > k); k = 5; return q.ToArray().Length; }

            // The result is a new one, never null, and an array without entries is the one that Array.Empty gives.
            public static bool Fresh(List<int> a, List<int> b, int i) { var x = a.ToList(); var y = a.ToList(); return x != y && x != (object)a; }
            public static bool FreshArray(List<int> a, List<int> b, int i) => Enumerable.ToArray(a) != Enumerable.ToArray(a);
            public static bool NoneLeft(List<int> a, List<int> b, int i) => a.Where(x => x > 0 && x < 0).ToArray() == Array.Empty<int>();
            public static bool NoneMade(List<int> a, List<int> b, int i) => a.Select(x => x).ToArray() == Array.Empty<int>();
            public static bool NoneInList(List<int> a, List<int> b, int i) => a.Where(x => x > 0 && x < 0).ToList() != a.Where(x => x > 0 && x < 0).ToList();
            public static int Written(List<int> a, List<int> b, int i) { var r = Enumerable.ToArray(a); if (r.Length >= 1) { r[0] = 1000; } return Mark(Enumerable.ToArray(a)); }

            // What throws, and when.
            public static int Reads(List<Item> a, List<Item> b, int i) => a.Select(x => x.V).ToArray().Length;
            public static int Checked(List<int> a, List<int> b, int i) => Mark(a.Select(x => checked(x + 1)).ToArray());
            public static int Wraps(List<int> a, List<int> b, int i) => Mark(a.Select(x => unchecked(x + 1)).ToArray());
            public static int FilteredAway(List<int> a, List<int> b, int i) => Mark(a.Where(x => x != 0).Select(x => 100 / x).ToArray());
            public static int Divides(List<int> a, List<int> b, int i) => Mark(a.Select(x => 100 / x).Where(x => x != 0).ToArray());
            public static int NoEnd(List<Item> a, List<Item> b, int i) { var q = a.Select(x => x.V); return 5; }
            public static int AtOnce(List<int> a, List<int> b, int i) { var n = 0; try { var q = a.Where(x => x > 0); n = 1; var r = q.ToArray(); n = 2; } catch (ArgumentNullException) { n += 10; } return n; }
            public static int AtTheEnd(List<Item> a, List<Item> b, int i) { var n = 0; try { var q = a.Select(x => x.V); n = 1; var r = q.ToArray(); n = 2; } catch (NullReferenceException) { n += 10; } return n; }
            public static int NoCondition(List<int> a, List<int> b, int i) { Func<int, bool> none = null; return a.Where(none).ToArray().Length; }
            public static int NoFunction(List<int> a, List<int> b, int i) { Func<int, int> none = null; return a.Select(none).ToArray().Length; }
            public static int NotAsked(List<int> a, List<int> b, int i) { Func<int, bool> none = null; try { var q = a.Where(none); return 1; } catch (ArgumentNullException) { return 2; } }
        }
        """;

    /// <summary>
    /// <c>Where</c>, <c>Select</c>, <c>ToArray</c> and <c>ToList</c> over lists, arrays and what stands behind <c>IReadOnlyList</c> and <c>IEnumerable</c> (ADR-75): null in the place of all three, no entry, null entries, chains, a query
    /// that is used twice or never, what changes between the query and its end, how often and in which order the functions run, and ones that throw.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task QueriesBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 569
    {
        foreach (var (shape, type, arrays) in new[] { (ProgramShape.List, "List<$1>", false), (ProgramShape.Array, "$1[]", false), (ProgramShape.List, "IReadOnlyList<$1>", true), (ProgramShape.List, "IEnumerable<$1>", false), (ProgramShape.List, "IEnumerable<$1>", true) })
        {
            // Only the parameters: a result is a List or an array in each of them.
            var source = Regex.Replace(QueryMethods, @"List<(\w+)>(?= [ab], | b, )", type);
            var expected = await ItemsAgreeAsync(source, optimization, shape, arrays);
            foreach (var name in new[] { "Kept", "MadeList", "Chain", "Lazy", "Fresh", "NoEnd", "NoCondition", "NoFunction" })
            {
                Assert.Contains(name + ": threw argumentNull", expected, type);
            }

            foreach (var line in new[] { "Reads: threw nullReference", "Checked: threw overflow", "Divides: threw divideByZero", "NoEnd: 5", "Fresh: 1", "NoneLeft: 1", "NoneMade: 1", "NoneMade: 0", "NoneInList: 1", "FreshArray: 0", "FreshArray: 1", "AtOnce: 10", "AtOnce: 2",
                "AtTheEnd: 11", "AtTheEnd: threw argumentNull", "AtTheEnd: 2", "NotAsked: 2", "Later: 77", "Limit: 1", "Lazy: 0", "Lazy: 32", "SameObject: 1", "Nulls: 1" })
            {
                Assert.Contains(line, expected, type);
            }

            Assert.DoesNotContain(l => l.StartsWith("FilteredAway: threw divide", StringComparison.Ordinal), expected);
        }
    }

    /// <summary>
    /// An object behind <c>IReadOnlyList</c> that is neither an array nor a list is read through its enumerator (sources of .NET: <c>TryGetSpan</c> in Enumerable.cs). If that yields the entries of the
    /// index, as assumption A44 asks, the answers are those for a list, and the condition runs as often.
    /// </summary>
    [TestMethod]
    public void TheEnumeratorOfAnotherCollectionGivesTheSameAnswers() // issue 568
    {
        static string Answer(IEnumerable<int> source)
        {
            var calls = 0;
            bool More(int x)
            {
                calls++;
                return x > 1;
            }

            string First()
            {
                try
                {
                    return source.First(More).ToString(CultureInfo.InvariantCulture);
                }
                catch (InvalidOperationException)
                {
                    return "no match";
                }
            }

            return $"{source.Any()} {source.Count()} {source.Count(More)} {First()} {source.FirstOrDefault(More)} {calls}";
        }

        foreach (var numbers in new int[][] { [], [1], [3], [0, 2, 5], [1, 1, 1, 7] })
        {
            var behind = new ArraySegment<int>([9, .. numbers, 9], 1, numbers.Length);
            Assert.AreEqual(Answer(numbers), Answer(behind));
            Assert.AreEqual(Answer(numbers.ToList()), Answer(behind));
        }
    }

    /// <summary>The conditions of clauses over entries (ADR-73), with the number for the result.</summary>
    private static readonly (string Name, string Clause)[] EntryClauses =
    [
        ("Below", "xs.All(x => x < k)"),
        ("Above", "xs.Any(x => x > k)"),
        ("Under", "xs.All(x => x <= limits.Max)"),
        ("NotUnder", "!xs.All(x => x <= limits.Max)"),
        ("Over", "xs.Any(x => x > limits.Max)"),
        ("Asked", "xs.All(x => limits != null && x <= limits.Max)"),
        ("Result", "xs.All(x => x <= r)"),
        ("Two", "xs.All(x => x > 0) && xs.Any(x => x == k)"),
        ("Either", "xs.All(x => x < k) || ys.Any(y => y != null && y.V > r)"),
        ("Objects", "ys.All(y => y != null && y.V <= unchecked(r + k))"),
        ("Bounded", "xs.Take(k).All(x => x > 0)"), // issue 580
        ("BoundedUnder", "!xs.Take(k).Any(x => x > limits.Max)"),
        ("Kept", "xs.All(x => x >= Spec.Old(limits.Max) && x <= limits.Max)"),
        // issue 568
        ("Number", "xs.Count(x => x > k) == 1"),
        ("NumberUnder", "!(xs.Count(x => x <= limits.Max) == 2)"),
        ("Lengths", "xs.Any() && ys.Count() > 1"),
        ("NumberBefore", "xs.Take(k).Count(x => x > 0) == 1"), // issues 568 and 580
        ("NumberBeforeUnder", "xs.Take(k).Count(x => x <= limits.Max) < 2"),
    ];

    /// <summary>
    /// What a clause over entries means in <c>Rule.lean</c> against what the same expression yields on the runtime, compiled with and without optimization (ADR-73): null, no entries, null entries, a
    /// condition that reads a parameter, a field before and after the call, or the result, and one that throws. Where C# throws, the clause has no value, whether it is negated or not. No clause can
    /// have a bound here; its meaning is compared with that of <c>Take</c>. A number of entries is compared with <c>Count</c>, in a clause and alone.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release, "List<int>", "List<Item>")]
    [DataRow(OptimizationLevel.Debug, "int[]", "Item[]")]
    public async Task ClausesForEntriesMeanWhatTheRuntimeSays(OptimizationLevel optimization, string numbers, string items) // issue 567
    {
        var parameters = $"{numbers} xs, {items} ys, int k, Limits limits";
        string[] more = ["xs.Take(k).All(x => x > 0)", "xs.Count(x => x > 0)", "xs.Take(k).Count(x => x > 0)"];
        var compilation = CompilationFor($$"""
            using System.Collections.Generic; using System.Linq; using Selvage;
            public sealed class Item { public int V; }
            public sealed class Limits { public int Max; }
            public static class T
            {
                [Verify] public static int Positive({{parameters}}) { Spec.Ensures((int r) => xs.All(x => x > 0)); return 0; }
                {{string.Join("\n", EntryClauses.Select(c => $"[Verify] public static int {c.Name}({parameters}) {{ Spec.Ensures((int r) => {c.Clause}); return 0; }}"))}}
            }
            public static class Ran
            {
                public static bool Taken({{parameters}}, Limits before, int r) => {{more[0]}};
                public static int Counted({{parameters}}, Limits before, int r) => {{more[1]}};
                public static int CountedTaken({{parameters}}, Limits before, int r) => {{more[2]}};
                {{string.Join("\n", EntryClauses.Select(c => $"public static bool {c.Name}({parameters}, Limits before, int r) => {c.Clause.Replace("Spec.Old(limits.Max)", "before.Max", StringComparison.Ordinal)};"))}}
            }
            """, optimization).AddReferences(MetadataReference.CreateFromFile(E2E.ContractsDll));
        var bound = ContractBinder.Bind(compilation);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));
        string Contract(string name) => Frontend.Emit.LeanEmitter.ProgramContract(bound.Rules.Single(b => b.TargetSymbol.Name == name).Rule, c => c == "Item" ? "1" : "2",
            f => f.ToString() == "Item::V" ? "10" : f.ToString() == "Limits::Max" ? "20" : f.Equals(IrArray.Length) ? "lengthStep" : throw new InvalidOperationException(f.ToString()));

        var (lists, rows) = (numbers[^1] == '>', new List<(object?[] Args, string View)>());
        foreach (var xs in new int[]?[] { null, [], [5, -3], [-3, 5, 7], [7, 7, int.MaxValue] })
        {
            foreach (var ys in new int?[]?[] { null, [], [4, null], [1, 9] })
            {
                foreach (var k in new[] { -1, 0, 2, 7, int.MinValue, int.MaxValue })
                {
                    foreach (var (before, after) in new (int, int)?[] { null, (-3, 7), (7, 5) }.Select(l => (l?.Item1, l?.Item2)))
                    {
                        var (r, list) = (k == 2 ? 5 : int.MaxValue, lists ? "list" : "array");
                        string Heap(int? max) => $"[.{list} .int32 [{string.Join(", ", (xs ?? []).Select(x => Lean(x)))}], .{list} (.ref (some 1)) [{string.Join(", ", (ys ?? []).Select((y, n) => y is null ? ".ref none" : $".ref (some {3 + n})"))}], "
                            + $".inst (some 2) [2] fun _ => {Lean(max ?? 0)}{string.Concat((ys ?? []).Select(y => $", .inst (some 1) [1] fun _ => {Lean(y ?? 0)}"))}]";
                        string Ref(bool there, int address) => there ? $".ref (some {address})" : ".ref none";
                        rows.Add(([In(xs, x => x), In(ys, y => y), k, after, before, r],
                            $"⟨[{Ref(xs != null, 0)}, {Ref(ys != null, 1)}, {Lean(k)}, {Ref(after != null, 2)}], {Heap(before)}, {Heap(after)}, some ({Lean(r)}), .base⟩"));
                    }
                }
            }
        }

        var lean = new StringBuilder(Prelude).Append(CultureInfo.InvariantCulture, $$"""
            def image : Image := { entry := 0, methods := [], externals := [], fields := [⟨10, 1, .int32⟩, ⟨20, 2, .int32⟩], classes := [⟨1, [1], true⟩, ⟨2, [2], true⟩], overrides := [], statics := [] }
            def views : List View := [{{string.Join(",\n  ", rows.Select(r => r.View))}}]
            def said (c : Program.Contract) (v : View) : String := match eval (c.read image v) (resultVal c.returns v.result) c.ensures with
              | .ok (.bool b) => if b then "1" else "0"
              | _ => "threw"
            /-- The length is read beside the comparison, and null has none. -/
            def number (c : Program.Contract) (v : View) : String := match c.items.map (Items.read image v) with
              | [Val.int32 n] => toString n.toInt
              | _ => "threw"
            def taken (c : Program.Contract) : Program.Contract := { c with items := c.items.map ({ · with upTo := some (.value ⟨.arg 2, [], true⟩ .int32) }) }
            def counted (c : Program.Contract) : Program.Contract := { c with items := c.items.map ({ · with count := true }) }

            """);
        foreach (var name in EntryClauses.Select(c => c.Name).Append("Positive"))
        {
            lean.Append(CultureInfo.InvariantCulture, $"namespace {name}\n{Contract(name)}\nend {name}\n");
        }

        var ran = Assembly.Load(Emit(compilation)).GetType("Ran")!;
        var expected = new List<string>();
        foreach (var (name, said) in EntryClauses.Select(c => (c.Name, $"said {c.Name}.contract"))
            .Concat([("Taken", "said (taken Positive.contract)"), ("Counted", "number (counted Positive.contract)"), ("CountedTaken", "number (counted (taken Positive.contract))")]))
        {
            lean.Append(CultureInfo.InvariantCulture, $"#eval views.forM fun v => IO.println s!\"{name}: {{{said} v}}\"\n");
            var method = ran.GetMethod(name)!;
            var (item, limits) = (ran.Assembly.GetType("Item")!, ran.Assembly.GetType("Limits")!);
            object? Made(Type type, string field, int? value)
            {
                var made = value is null ? null : Activator.CreateInstance(type);
                type.GetField(field)!.SetValue(made ?? Activator.CreateInstance(type), value ?? 0);
                return made;
            }

            IList? Sequence(Type type, IEnumerable<object?>? entries)
            {
                if (entries is null)
                {
                    return null;
                }

                var element = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
                var array = Array.CreateInstance(element, entries.Count());
                entries.Select((e, n) => (Entry: element == item ? Made(item, "V", (int?)e) : e, n)).ToList().ForEach(e => array.SetValue(e.Entry, e.n));
                return type.IsArray ? array : (IList)Activator.CreateInstance(type, array)!;
            }

            var types = method.GetParameters().Select(p => p.ParameterType).ToArray();
            foreach (var (args, _) in rows)
            {
                var answer = Run(method, [Sequence(types[0], (IEnumerable<object?>?)args[0])!, Sequence(types[1], (IEnumerable<object?>?)args[1])!, args[2]!, Made(limits, "Max", (int?)args[3])!, Made(limits, "Max", (int?)args[4])!, args[5]!]);
                expected.Add($"{name}: {(answer.StartsWith("threw", StringComparison.Ordinal) ? "threw" : answer)}");
            }

            // Each way occurs, so that no clause agrees for want of a case. Only the one that asks for null never throws for the limits.
            Assert.IsTrue(new[] { "1", "0", "threw" }.All(a => expected.Contains($"{name}: {a}")), name);
        }

        await AgreeAsync(lean.ToString(), expected);

        static IEnumerable<object?>? In<T>(T[]? values, Func<T, object?> entry) => values?.Select(entry).ToArray();
    }

    /// <summary>What a clause says about entries at a computed position, and the same with the objects before the call as parameters of their own (ADR-79).</summary>
    private static readonly (string Name, string Clause, string Ran)[] PositionClauses =
    [
        ("Given", "xs[k] > 0", "xs[k] > 0"),
        ("Negated", "!(xs[k] > 0)", "!(xs[k] > 0)"),
        ("Guarded", "k < 0 || xs[k] > 0", "k < 0 || xs[k] > 0"),
        ("Result", "xs[r] > 0", "xs[r] > 0"),
        ("Field", "xs[at.V] > 0", "xs[at.V] > 0"),
        ("OldPosition", "xs[Spec.Old(at.V)] > 0", "xs[at0.V] > 0"),
        ("OldBoth", "Spec.Old(xs[at.V]) > 0", "xs0[at0.V] > 0"),
        ("Kept", "Spec.Old(xs[at.V]) == xs[at.V]", "xs0[at0.V] == xs[at.V]"),
        ("There", "ys[k] == null", "ys[k] == null"),
        ("Behind", "ys[k].V > 0", "ys[k].V > 0"),
        ("Asked", "ys[k] != null && ys[k].V > 0", "ys[k] != null && ys[k].V > 0"),
    ];

    /// <summary>
    /// The entry at a position that a parameter, a field or the result says: in the array or the list before or after the call, at the position before or after it. Where C# throws, for null,
    /// before the first and beyond the last entry, the clause has no value.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release, "int[]", "Item[]")]
    [DataRow(OptimizationLevel.Debug, "List<int>", "List<Item>")]
    public async Task EntriesAtAPositionMeanWhatTheRuntimeSays(OptimizationLevel optimization, string numbers, string items) // issue 580
    {
        var parameters = $"{numbers} xs, {items} ys, int k, Item at";
        var compilation = CompilationFor($$"""
            using System.Collections.Generic; using Selvage;
            public sealed class Item { public int V; }
            public static class T
            {
                {{string.Join("\n", PositionClauses.Select(c => $"[Verify] public static int {c.Name}({parameters}) {{ Spec.Ensures((int r) => {c.Clause}); return 0; }}"))}}
            }
            public static class Ran
            {
                {{string.Join("\n", PositionClauses.Select(c => $"public static bool {c.Name}({parameters}, {numbers} xs0, Item at0, int r) => {c.Ran};"))}}
            }
            """, optimization).AddReferences(MetadataReference.CreateFromFile(E2E.ContractsDll));
        var bound = ContractBinder.Bind(compilation);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));

        var isList = numbers[^1] == '>';
        var list = isList ? "list" : "array";
        // The entries before and after the call. Only a list can have another number of them afterwards.
        (int[]? Before, int[]? After)[] contents = [(null, null), ([], []), ([-1, 1], [1, -1]), ([4, -4, 4], [5, 4, -4]), .. isList ? [([-3], [3, -3]), ([3, 3], [])] : Array.Empty<(int[]?, int[]?)>()];
        var rows = new List<(int[]? Xs, int?[]? Ys, int K, int? At, int[]? Xs0, int? At0, int R, string View)>();
        foreach (var (before, after) in contents)
        {
            foreach (var ys in new int?[]?[] { null, [], [4, null], [-1, 9] })
            {
                foreach (var (k, r) in new[] { (-1, 0), (0, -1), (1, 2), (2, 1), (int.MinValue, int.MaxValue), (int.MaxValue, 0) })
                {
                    foreach (var (at0, at) in new (int?, int?)[] { (null, null), (0, 1), (1, -1), (2, 0) })
                    {
                        string Heap(int[]? entries, int? position) => $"[.{list} .int32 [{string.Join(", ", (entries ?? []).Select(x => Lean(x)))}], .{list} (.ref (some 1)) [{string.Join(", ", (ys ?? []).Select((y, n) => y is null ? ".ref none" : $".ref (some {3 + n})"))}], "
                            + $".inst (some 1) [1] fun _ => {Lean(position ?? 0)}{string.Concat((ys ?? []).Select(y => $", .inst (some 1) [1] fun _ => {Lean(y ?? 0)}"))}]";
                        string Ref(bool there, int address) => there ? $".ref (some {address})" : ".ref none";
                        rows.Add((after, ys, k, at, before, at0, r,
                            $"⟨[{Ref(after != null, 0)}, {Ref(ys != null, 1)}, {Lean(k)}, {Ref(at != null, 2)}], {Heap(before, at0)}, {Heap(after, at)}, some ({Lean(r)}), .base⟩"));
                    }
                }
            }
        }

        var lean = new StringBuilder(Prelude).Append(CultureInfo.InvariantCulture, $$"""
            def image : Image := { entry := 0, methods := [], externals := [], fields := [⟨10, 1, .int32⟩], classes := [⟨1, [1], true⟩], overrides := [], statics := [] }
            def views : List View := [{{string.Join(",\n  ", rows.Select(r => r.View))}}]
            def said (c : Program.Contract) (v : View) : String := match eval (c.read image v) (resultVal c.returns v.result) c.ensures with
              | .ok (.bool b) => if b then "1" else "0"
              | _ => "threw"

            """);
        var ran = Assembly.Load(Emit(compilation)).GetType("Ran")!;
        var item = ran.Assembly.GetType("Item")!;
        object? Made(int? value)
        {
            var made = value is null ? null : Activator.CreateInstance(item);
            item.GetField("V")!.SetValue(made ?? Activator.CreateInstance(item), value ?? 0);
            return made;
        }

        object? Sequence(Array? entries) => entries is null || !isList ? entries : Activator.CreateInstance(typeof(List<>).MakeGenericType(entries.GetType().GetElementType()!), entries);
        Array? Items(int?[]? values)
        {
            var array = values is null ? null : Array.CreateInstance(item, values.Length);
            values?.Select((v, n) => (v, n)).ToList().ForEach(v => array!.SetValue(Made(v.v), v.n));
            return array;
        }

        var expected = new List<string>();
        foreach (var (name, _, _) in PositionClauses)
        {
            var contract = Frontend.Emit.LeanEmitter.ProgramContract(bound.Rules.Single(b => b.TargetSymbol.Name == name).Rule, _ => "1", f => f.ToString() == "Item::V" ? "10" : throw new InvalidOperationException(f.ToString()));
            StringAssert.Contains(contract, ".entry ", name);
            lean.Append(CultureInfo.InvariantCulture, $"namespace {name}\n{contract}\nend {name}\n#eval views.forM fun v => IO.println s!\"{name}: {{said {name}.contract v}}\"\n");
            foreach (var row in rows)
            {
                var answer = Run(ran.GetMethod(name)!, [Sequence(row.Xs)!, Sequence(Items(row.Ys))!, row.K, Made(row.At)!, Sequence(row.Xs0)!, Made(row.At0)!, row.R]);
                expected.Add($"{name}: {(answer.StartsWith("threw", StringComparison.Ordinal) ? "threw" : answer)}");
            }

            Assert.IsTrue(new[] { "1", "0", "threw" }.All(a => expected.Contains($"{name}: {a}")), name);
        }

        await AgreeAsync(lean.ToString(), expected);
    }

    private const string ReturnedMethods = """
        using System; using System.Collections.Generic; using System.Linq;
        public sealed class Item { public int V; }
        public static class T
        {
            static List<int> Given(List<int> a) => a;
            static List<int> Kept(List<int> a) => a.All(x => x > 0) ? a : null;
            static IReadOnlyList<int> Pair(int i) => new[] { i, 7 };
            static IReadOnlyCollection<int> None() => Array.Empty<int>();
            static List<Item> Read(List<Item> a) => a.All(x => x.V > 0) ? a : null;
            public static bool Same(List<int> a, List<int> b, int i) => Given(a) == a;
            public static bool Other(List<int> a, List<int> b, int i) => Given(a) == b;
            public static int Count(List<int> a, List<int> b, int i) => Given(a).Count;
            public static int First(List<int> a, List<int> b, int i) => Given(a)[0];
            public static int KeptCount(List<int> a, List<int> b, int i) => Kept(a) == null ? -1 : Kept(a).Count;
            public static bool PairThere(List<int> a, List<int> b, int i) => Pair(i) != null;
            public static bool NoneThere(List<int> a, List<int> b, int i) => None() != null;
            public static int ReadCount(List<Item> a, List<Item> b, int i) => Read(a) == null ? -1 : Read(a).Count;
        }
        """;

    /// <summary>A method that returns a list it was given, null, a new array behind an interface or an empty one, and one that throws instead (ADR-76).</summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task ReturnedListsBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 570
    {
        var expected = await ItemsAgreeAsync(ReturnedMethods, optimization, ProgramShape.List);

        foreach (var answer in new[] { "Same: 1", "Other: 0", "Count: 0", "Count: threw nullReference", "First: threw argumentOutOfRange", "KeptCount: -1", "KeptCount: 0", "KeptCount: threw argumentNull", "PairThere: 1", "NoneThere: 1", "ReadCount: threw nullReference" })
        {
            Assert.Contains(answer, expected, string.Join("\n", expected.Distinct()));
        }
    }

    /// <summary>Clauses about a returned list (ADR-76). <c>was</c> is the parameter as it was before the call.</summary>
    private static readonly (string Name, string Clause)[] ReturnedClauses =
    [
        ("Length", "r.Count == 2"),
        ("First", "r[0] > k"),
        ("There", "r == null || r.Count > 0"),
        ("Given", "r == xs && r.Count > 1"),
        ("Grown", "r.Count == Spec.Old(xs.Count) + 1"),
        ("Every", "r.All(x => x > k)"),
        ("NotEvery", "!r.All(x => x > k)"),
        ("Some", "r.Any(x => x == k)"),
        ("Both", "r.All(x => x >= 0) && Spec.Old(xs.Any(x => x < 0))"),
    ];

    /// <summary>
    /// What a clause about a returned list means in <c>Rule.lean</c> against what the same expression yields on the runtime, compiled with and without optimization (ADR-76): null, no entries, the list of the
    /// caller that the method has changed, and another one, which is an array where the result is an interface. Where C# throws, the clause has no value.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release, "List<int>")]
    [DataRow(OptimizationLevel.Debug, "IReadOnlyList<int>")]
    public async Task ClausesForAReturnedListMeanWhatTheRuntimeSays(OptimizationLevel optimization, string type) // issue 570
    {
        var compilation = CompilationFor($$"""
            using System.Collections.Generic; using System.Linq; using Selvage;
            public static class T
            {
                {{string.Join("\n", ReturnedClauses.Select(c => $"[Verify] public static {type} {c.Name}({type} xs, int k) {{ Spec.Ensures(({type} r) => {c.Clause}); return xs; }}"))}}
            }
            public static class Ran
            {
                {{string.Join("\n", ReturnedClauses.Select(c => $"public static bool {c.Name}({type} xs, {type} was, int k, {type} r) => {c.Clause.Replace("Spec.Old(xs.Count)", "was.Count", StringComparison.Ordinal).Replace("Spec.Old(xs.Any(x => x < 0))", "was.Any(x => x < 0)", StringComparison.Ordinal)};"))}}
            }
            """, optimization).AddReferences(MetadataReference.CreateFromFile(E2E.ContractsDll));
        var bound = ContractBinder.Bind(compilation);
        Assert.IsEmpty(bound.Diagnostics, string.Join("\n", bound.Diagnostics));

        var rows = new List<(object?[] Args, string View)>();
        int[][] contents = [[], [5, -3], [7, 7], [2, 3, 0]];
        foreach (var k in new[] { -1, 2, 7, int.MaxValue })
        {
            foreach (var (was, after) in contents.Zip(contents.Skip(1).Append([])).Append((null!, null!)))
            {
                // The result: null, the list of the caller, or another one.
                foreach (var made in contents.Append(null))
                {
                    foreach (var same in new[] { false, true })
                    {
                        if (same && made is not null)
                        {
                            continue;
                        }

                        var array = type[0] == 'I';
                        string List(int[]? entries, string kind = "list") => $".{kind} .int32 [{string.Join(", ", (entries ?? []).Select(x => Lean(x)))}]";
                        List<int>? Of(int[]? entries) => entries is null ? null : [.. entries];
                        var xs = Of(after);
                        rows.Add(([xs, Of(was), k, same ? xs : array ? made : Of(made)], $"⟨[.ref {(was is null ? "none" : "(some 0)")}, {Lean(k)}], [{List(was)}], [{List(after)}, {List(made, array ? "array" : "list")}], "
                            + $"some (.ref {(same ? (was is null ? "none" : "(some 0)") : made is null ? "none" : "(some 1)")}), .base⟩"));
                    }
                }
            }
        }

        var lean = new StringBuilder(Prelude).Append(CultureInfo.InvariantCulture, $$"""
            def image : Image := { entry := 0, methods := [], externals := [], fields := [], classes := [], overrides := [], statics := [] }
            def views : List View := [{{string.Join(",\n  ", rows.Select(r => r.View))}}]
            def said (c : Program.Contract) (v : View) : String := match eval (c.read image v) (resultVal c.returns v.result) c.ensures with
              | .ok (.bool b) => if b then "1" else "0"
              | _ => "threw"

            """);
        var ran = Assembly.Load(Emit(compilation)).GetType("Ran")!;
        var expected = new List<string>();
        foreach (var (name, _) in ReturnedClauses)
        {
            var contract = Frontend.Emit.LeanEmitter.ProgramContract(bound.Rules.Single(b => b.TargetSymbol.Name == name).Rule, _ => throw new InvalidOperationException(),
                f => f.Equals(IrArray.Length) ? "lengthStep" : f.Equals(IrArray.Entry(0)) ? "(entryStep 0)" : throw new InvalidOperationException(f.ToString()));
            lean.Append(CultureInfo.InvariantCulture, $"namespace {name}\n{contract}\nend {name}\n#eval views.forM fun v => IO.println s!\"{name}: {{said {name}.contract v}}\"\n");
            foreach (var (args, _) in rows)
            {
                var answer = Run(ran.GetMethod(name)!, args!);
                expected.Add($"{name}: {(answer.StartsWith("threw", StringComparison.Ordinal) ? "threw" : answer)}");
            }

            Assert.IsTrue(new[] { "1", "0" }.All(a => expected.Contains($"{name}: {a}")), name);
            Assert.AreEqual(name != "There", expected.Contains($"{name}: threw"), name);
        }

        await AgreeAsync(lean.ToString(), expected);
    }

    private const string QuestionMethods = """
        using System.Collections.Generic;
        public enum Tone { Low, Mid = 5, High = -3 }
        public static class T
        {
            public static bool InSet(HashSet<int> a, int k) => a.Contains(k);
            public static bool InEnums(HashSet<Tone> a, Tone k) => a.Contains(k);
            public static bool InBytes(HashSet<byte> a, byte k) => a.Contains(k);
            public static bool InUnsigned(HashSet<uint> a, uint k) => a.Contains(k);
            public static bool InWide(IReadOnlySet<ulong> a, ulong k) => a.Contains(k);
            public static bool InTruths(HashSet<bool> a, bool k) => a.Contains(k);
            public static bool InList(List<long> a, long k) => a.Contains(k);
            public static bool InTexts(HashSet<string> a, string k) => k != null && a.Contains(k);
            public static bool Known(Dictionary<int, int> a, int k) => a.ContainsKey(k);
            public static int Item(Dictionary<int, int> a, int k) => a[k];
            public static long ItemWide(IReadOnlyDictionary<long, long> a, long k) => a[k];
            public static int ItemEnum(Dictionary<Tone, Tone> a, Tone k) => (int)a[k];
            public static int ItemText(Dictionary<string, int> a, string k) => a[k];
            public static bool KnownText(IReadOnlyDictionary<string, string> a, string k) => a.ContainsKey(k);
            public static int OrZero(Dictionary<int, int> a, int k) => a.GetValueOrDefault(k);
            public static long OrOther(IReadOnlyDictionary<string, long> a, string k) => a.GetValueOrDefault(k, 77);
            public static int Tried(Dictionary<int, int> a, int k) => a.TryGetValue(k, out var v) ? v : checked(v - 9);
            public static long TriedWide(IReadOnlyDictionary<string, long> a, string k) { long v = 77; if (!a.TryGetValue(k, out v)) return v; return v + v; }
            public static int TriedEnum(Dictionary<int, Tone> a, int k) { var found = a.TryGetValue(k, out var v); return found ? (int)v : -(int)v; }
            public static int Twice(Dictionary<int, int> a, int k) => a.TryGetValue(k, out var v) && a.TryGetValue(v, out v) ? v : -v;
        }
        """;

    /// <summary>
    /// The questions for a key (ADR-62). The model gets the answers of every set and dictionary as functions; the runtime decides whether what stands around them is stated right: null in the
    /// place of the object and of the key, a key that is not there, and what the variable of <c>TryGetValue</c> holds then.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task QuestionsForAKeyAreAnsweredInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 117
    {
        var image = Compile(QuestionMethods, optimization);
        var lean = new StringBuilder(Prelude).Append("""
            /-- The object that is asked is the first one, a text the second. -/
            def answered (name : String) (i : Image) (text : Option (Nat × Nat)) (inputs : List (Option (List Value) × List (Nat × Nat × Int × Int) × List Value)) : IO Unit := match load i with
              | none => IO.println s!"{name}: does not decode"
              | some p => do
                if !p.valid then IO.println s!"{name}: invalid"
                for (list, asks, args) in inputs do
                  let asked : Obj := match list with
                    | some entries => .list .int64 entries
                    | none => .inst none [] fun _ => .ref none
                  let key : List Obj := match text, i.text.bind i.cls with
                    | some _, some c => match args.getLast? with
                      | some (.ref (some n)) => [((i.textObj c (((n - 1 : Nat) : Int), 1)).getD asked)]
                      | _ => []
                    | _, _ => []
                  let args := args.map fun | .ref (some 0) => .ref (some 0) | .ref (some _) => .ref (some 1) | v => v
                  IO.println <| s!"{name}: " ++ match enter p i.entry args with
                    | none => "no entry"
                    | some f => match run p 2000 f ⟨asked :: key, fun _ => .ref none, .of [] asks⟩ with
                      | .returned (some (.num (.i32 b))) _ => toString b.toInt
                      | .returned (some (.num (.i64 b))) _ => toString b.toInt
                      | .threw e _ => s!"threw {e.label}"
                      | _ => "stuck"


            """);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], texts: IrText.Number);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var type = method.GetParameters()[0].ParameterType;
            var arguments = type.GetGenericArguments();
            // A text is known by a small number of its own.
            object?[] texts = ["", "a", "b"];
            object? Of(Type of, long number) => of == typeof(string) ? texts[number] : of == typeof(bool) ? number != 0 : of == typeof(uint) ? unchecked((uint)number) : of == typeof(ulong) ? unchecked((ulong)number)
                : of.IsEnum ? Enum.ToObject(of, number) : Convert.ChangeType(number, of, CultureInfo.InvariantCulture);
            var ofText = arguments[0] == typeof(string);
            long[] keys = ofText ? [0, 1, 2] : arguments[0] == typeof(bool) ? [0, 1] : arguments[0] == typeof(byte) ? [0, 5, 255] : [0, 5, -3, int.MinValue];
            var isList = type.GetGenericTypeDefinition() == typeof(List<>);
            var isDictionary = arguments.Length == 2;
            object Make(long[] held)
            {
                var made = Activator.CreateInstance((isList ? typeof(List<>) : isDictionary ? typeof(Dictionary<,>) : typeof(HashSet<>)).MakeGenericType(arguments))!;
                foreach (var key in held)
                {
                    made.GetType().GetMethod("Add", arguments)!.Invoke(made, isDictionary ? [Of(arguments[0], key), Of(arguments[1], arguments[1] == typeof(string) ? 1 : key == 5 ? -3 : 5)] : [Of(arguments[0], key)]);
                }

                return made;
            }

            var inputs = new List<string>();
            foreach (var held in new[] { null, [], keys, keys[1..], [keys[1]] })
            {
                foreach (var key in ofText ? keys.Select(k => (long?)k).Append(null) : keys.Select(k => (long?)k))
                {
                    var asks = (held ?? []).SelectMany(k => new[] { $"(0, 0, {k}, 1)", $"(1, 0, {k}, {(k == 5 ? -3 : 5)})" });
                    var given = key is null ? ".ref none" : ofText ? $".ref (some {key + 1})" : arguments[0] == typeof(bool) ? $".num (.i32 {key})" : $".num (.{(arguments[0] == typeof(long) || arguments[0] == typeof(ulong) ? "i64" : "i32")} ({key}))";
                    inputs.Add($"({(isList ? $"some [{string.Join(", ", (held ?? []).Select(k => $".num (.i64 ({k}))"))}]" : "none")}, [{string.Join(", ", asks)}], [{(held is null ? ".ref none" : ".ref (some 0)")}, {given}])");
                    var ran = Run(method, [held is null ? null! : Make(held), key is { } k ? Of(arguments[0], k)! : null!]);
                    expected.Add($"{method.Name}: {ran}");
                }
            }

            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval answered \"{method.Name}\" Extracted.body {(ofText ? "(some (0, 0))" : "none")} [{string.Join(",\n  ", inputs)}]\nend {method.Name}\n");
        }

        await AgreeAsync(lean.ToString(), expected);
        foreach (var line in new[] { "InSet: 1", "InSet: 0", "InSet: threw nullReference", "InUnsigned: 1", "Item: threw other", "Item: threw nullReference", "ItemText: threw argumentNull", "KnownText: threw argumentNull", "Tried: -9", "Tried: -3", "TriedWide: 0", "TriedWide: threw argumentNull" })
        {
            Assert.Contains(line, expected);
        }
    }

    /// <summary>
    /// A struct that is read before anything is stored to its variable (ADR-23, issue 148). The runtime finds zeros there. The check in C# refuses the program, and nothing rests on that: Lean accepts every path,
    /// and the run gets stuck. In the model the variable held null before, so the same run ended in a <c>NullReferenceException</c>.
    /// </summary>
    [TestMethod]
    public async Task StructNobodyHasStoredHasNoValueInTheModel()
    {
        var image = Compile("""
            public readonly struct Point { public readonly int X; public Point(int x) { X = x; } public int Own() => X; }
            public static class T
            {
                static int Given(Point p) => p.X;
                public static int Field(int a) { var p = new Point(a); return p.X; }
                public static int Call(int a) { var p = new Point(a); return p.Own(); }
                public static int Copy(int a) { var p = new Point(a); var q = p; return q.X; }
                public static int Pass(int a) { var p = new Point(a); return Given(p); }
                public static int Branch(int a) { Point p; if (a > 5) p = new Point(a); else p = new Point(5); return p.X; }
            }
            """, OptimizationLevel.Debug);
        var changed = (byte[])image.Clone();
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        MethodInfo[] Methods(byte[] of) => Assembly.Load(of).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
        void Add(string space, MethodInfo method, ProgramExtraction extraction, params string[] ends)
        {
            lean.Append(CultureInfo.InvariantCulture, $"namespace {space}{method.Name}\n{ProgramText.Section(extraction, space + method.Name)}\n#eval report \"{space}{method.Name}\" Extracted.body [[{Lean(5)}], [{Lean(8)}]]\nend {space}{method.Name}\n\n");
            expected.AddRange(ends.Select(e => $"{space}{method.Name}: {e}"));
        }

        foreach (var method in Methods(image))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, []);
            Assert.IsNull(extraction.Unsupported);
            Add("Set", method, extraction, "5", "8");
            // ldloca.s 0; ldarg.0; call .ctor
            var il = method.GetMethodBody()!.GetILAsByteArray()!;
            changed = ImageChanges.WithCode(changed, method.MetadataToken, Convert.ToHexString(il.AsSpan(il.AsSpan().IndexOf((byte[])[0x12, 0x00, 0x02, 0x28]), 8)), new string('0', 16));
        }

        foreach (var method in Methods(changed))
        {
            var extraction = ProgramExtractor.Extract(changed, method.MetadataToken, []);
            StringAssert.Contains(extraction.Unsupported, $"The method T::{method.Name} reads a struct in a local variable that it has not set on every path (IL offset ");
            Assert.AreEqual("0", Run(method, [8]));
            Add("Unset", method, extraction with { Image = extraction.Rejected, Refusal = null }, method.Name == "Branch" ? "5" : "stuck", "stuck");
        }

        await AgreeAsync(lean.ToString(), expected);
    }

    /// <summary>
    /// What ADR-37 rests on: the runtime runs a filter before the <c>finally</c> further in, and again if that <c>finally</c> ends in an exception. The extractor refuses both methods;
    /// the model, which runs the filter once and afterwards, would return something else.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public void TheRuntimeRunsAFilterBeforeTheFinallyAndTwice(OptimizationLevel optimization)
    {
        var image = Compile("""
            using System;
            public static class T
            {
                public static int Before(int a) { int x = 1; try { try { throw new ArgumentException(); } finally { x = 2; } } catch (Exception) when (x == 1) { return x; } }
                public static int Twice(int a) { int n = 0; try { try { throw new ArgumentException(); } finally { if (a > 0) throw new InvalidOperationException(); } } catch (Exception) when (++n > 0) { return n; } }
            }
            """, optimization);
        var type = Assembly.Load(image).GetType("T")!;
        Assert.AreEqual(2, type.GetMethod("Before")!.Invoke(null, [1]), "The filter still saw 1, the handler sees 2.");
        Assert.AreEqual(1, type.GetMethod("Twice")!.Invoke(null, [0]));
        Assert.AreEqual(2, type.GetMethod("Twice")!.Invoke(null, [1]), "Once for each exception.");
        StringAssert.Contains(ProgramExtractor.Extract(image, type.GetMethod("Before")!.MetadataToken, []).Unsupported, "reads a variable that a finally inside of the try changes");
        StringAssert.Contains(ProgramExtractor.Extract(image, type.GetMethod("Twice")!.MetadataToken, []).Unsupported, "stores to a variable that is read elsewhere");
    }

    private const string BigIntegerMethods = """
        using System; using System.Numerics;
        public class Cell { public BigInteger N; public long L; public Cell() { } public Cell(BigInteger n) { N = n; } public BigInteger Twice => N + N; }
        public static class T
        {
            static BigInteger Square(BigInteger x) => x * x;
            static void Wipe(Cell c) { c.N = default; }
            static BigInteger Clear(BigInteger x) { x = default; return x; }
            public static BigInteger Zero() => BigInteger.Zero;
            public static BigInteger One() => BigInteger.One;
            public static BigInteger Nothing() => default;
            public static BigInteger Made() => new BigInteger();
            public static BigInteger Distant() => 5000000000L * (BigInteger)int.MinValue;
            public static BigInteger Same(BigInteger a) => a;
            public static BigInteger Negative(BigInteger a) => -a;
            public static bool IsZero(BigInteger a) => a.IsZero;
            public static bool IsOne(BigInteger a) => a.IsOne;
            public static bool IsZeroOfLocal(BigInteger a) { var b = a - 1; return b.IsZero; }
            public static bool IsOneOfField(BigInteger a) => new Cell(a).N.IsOne;
            public static bool IsZeroOfProperty(BigInteger a) => new Cell(a).Twice.IsZero;
            public static int ToInt(BigInteger a) => (int)a;
            public static int ToIntUnchecked(BigInteger a) => unchecked((int)a);
            public static long ToLong(BigInteger a) => (long)a;
            public static long ToLongUnchecked(BigInteger a) => unchecked((long)a);
            public static int ToIntOrLess(BigInteger a) { try { return (int)a; } catch (OverflowException) { return -1; } }
            public static long ToLongThroughInt(BigInteger a) => (int)a;
            public static BigInteger FromInt(int a) => a;
            public static BigInteger FromLong(long a) => a;
            public static BigInteger Reset(BigInteger a) { var b = a; a = default; return a - b; }
            public static BigInteger ResetLocal(BigInteger a) { var b = a; b = default; return b - a; }
            public static BigInteger ResetField(BigInteger a) { var c = new Cell(a); Wipe(c); return c.N - a; }
            public static BigInteger ResetArgument(BigInteger a) => Clear(a) - a;
            public static bool FreshField() => new Cell().N.IsZero;
            public static BigInteger Count(BigInteger a) { var c = new Cell(a); c.N += 7; c.N -= 9L; c.N *= c.N; return c.N; }
            public static BigInteger Mapped(BigInteger a) { Func<BigInteger, BigInteger> f = x => x * 3 - 1; return f(a); }
            public static BigInteger Magnitude(BigInteger a) => a < 0 ? -a : a;
            public static BigInteger Add(BigInteger a, BigInteger b) => a + b;
            public static BigInteger Subtract(BigInteger a, BigInteger b) => a - b;
            public static BigInteger Multiply(BigInteger a, BigInteger b) => a * b;
            public static BigInteger Deep(BigInteger a, BigInteger b) => Square(Square(a - b)) * a;
            public static bool Eq(BigInteger a, BigInteger b) => a == b;
            public static bool Ne(BigInteger a, BigInteger b) => a != b;
            public static bool Lt(BigInteger a, BigInteger b) => a < b;
            public static bool Le(BigInteger a, BigInteger b) => a <= b;
            public static bool Gt(BigInteger a, BigInteger b) => a > b;
            public static bool Ge(BigInteger a, BigInteger b) => a >= b;
            public static bool EqLong(BigInteger a, long b) => a == b;
            public static bool NeLong(BigInteger a, long b) => a != b;
            public static bool LtLong(BigInteger a, long b) => a < b;
            public static bool LeLong(BigInteger a, long b) => a <= b;
            public static bool GtLong(BigInteger a, long b) => a > b;
            public static bool GeLong(BigInteger a, long b) => a >= b;
            public static bool LongEq(long a, BigInteger b) => a == b;
            public static bool LongNe(long a, BigInteger b) => a != b;
            public static bool LongLt(long a, BigInteger b) => a < b;
            public static bool LongLe(long a, BigInteger b) => a <= b;
            public static bool LongGt(long a, BigInteger b) => a > b;
            public static bool LongGe(long a, BigInteger b) => a >= b;
            public static BigInteger Larger(BigInteger a, BigInteger b, bool c) => c ? default : a > b ? a : b;
        }
        """;

    /// <summary>
    /// <c>BigInteger</c> (ADR-36): every described member on every pair of numbers around 0, 1 and the limits of <c>int</c> and <c>long</c> and beyond 64 bits.
    /// The runtime decides whether the members are stated right, among them the operators with a <c>long</c> on either side, <c>initobj</c> on a parameter, a
    /// local variable and a field, and the conversions back, which throw in an unchecked context as well.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task BigIntegersBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var far = BigInteger.One << 100;
        BigInteger[] numbers = [0, 1, -1, 2, -7, int.MaxValue, int.MaxValue + 1L, int.MinValue, int.MinValue - 1L, long.MaxValue, long.MaxValue + BigInteger.One, long.MinValue, long.MinValue - BigInteger.One, far, -far];
        object[] Values(Type type) => type == typeof(BigInteger) ? [.. numbers] : type == typeof(long) ? [0L, 1L, -1L, int.MinValue - 1L, long.MaxValue, long.MinValue]
            : type == typeof(int) ? [0, 1, -1, int.MaxValue, int.MinValue] : [false, true];

        var image = Compile(BigIntegerMethods, optimization);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, []);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var inputs = method.GetParameters().Aggregate((IEnumerable<object[]>)[[]], (rows, p) => rows.SelectMany(r => Values(p.ParameterType).Select(v => (object[])[.. r, v]))).ToList();
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval report \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]"))}]\nend {method.Name}\n\n");
            expected.AddRange(inputs.Select(i => $"{method.Name}: {Run(method, i)}"));
        }

        await AgreeAsync(lean.ToString(), expected);
        Assert.AreEqual(numbers.Count(n => n < int.MinValue || n > int.MaxValue), expected.Count(l => l == "ToIntUnchecked: threw overflow"));
        Assert.AreEqual(numbers.Count(n => n < long.MinValue || n > long.MaxValue), expected.Count(l => l == "ToLongUnchecked: threw overflow"));
        Assert.Contains($"Multiply: {-far * far}", expected);
    }

    private const string DecimalMethods = """
        using System;
        public class Cell { public decimal N; public Cell(decimal n) { N = n; } public decimal Twice => N + N; }
        public static class T
        {
            const decimal Rate = 0.19m;
            public static decimal Zero() => 0m;
            public static decimal One() => 1.0m;
            public static decimal MinusOne() => decimal.MinusOne;
            public static decimal Nothing() => default;
            public static decimal Whole() => 100m;
            public static decimal Long() => -5000000000000m;
            public static decimal Uint() => 4000000000m;
            public static decimal Ulong() => 18446744073709551615m;
            public static decimal Digits() => 1234567890123456789.0123456789m;
            public static decimal Negative() => -0.0000000000000000000000000001m;
            public static decimal Largest() => decimal.MaxValue;
            public static decimal Smallest() => decimal.MinValue;
            public static decimal FromInt(int a) => a;
            public static decimal FromLong(long a) => a;
            public static decimal Exact(int a, int b) => (decimal)a + b;
            public static decimal Same(decimal a) => a;
            public static decimal Minus(decimal a) => -a;
            public static decimal Magnitude(decimal a) => a < 0 ? -a : a;
            public static decimal Unchecked(decimal a) => unchecked(a + 1m);
            public static decimal Clear(decimal a) { var b = a; a = default; return a - b; }
            public static decimal ClearField(decimal a) { var c = new Cell(a); c.N = default; return c.N - a; }
            public static decimal Twice(decimal a) => new Cell(a).Twice;
            public static decimal Mapped(decimal a) { Func<decimal, decimal> f = x => x - Rate; return f(a); }
            public static decimal Raised(decimal a) { decimal limit = 99.5m; var n = a + Rate; if (n > limit) { n = limit; } return n; }
            public static int Caught(decimal a) { try { return a + a > 0 ? 1 : 2; } catch (OverflowException) { return 3; } }
            public static decimal Add(decimal a, decimal b) => a + b;
            public static decimal Subtract(decimal a, decimal b) => a - b;
            public static decimal Chain(decimal a, decimal b) => a + b - a;
            public static bool Eq(decimal a, decimal b) => a == b;
            public static bool Ne(decimal a, decimal b) => a != b;
            public static bool Lt(decimal a, decimal b) => a < b;
            public static bool Le(decimal a, decimal b) => a <= b;
            public static bool Gt(decimal a, decimal b) => a > b;
            public static bool Ge(decimal a, decimal b) => a >= b;
            public static decimal Larger(decimal a, decimal b) => a > b ? a : b;
        }
        """;

    /// <summary>
    /// <c>decimal</c> (ADR-48): every described member on every pair of numbers with different scales, with the largest and the smallest one, negative zero, and
    /// sums that are rounded, that are halfway between two numbers and that overflow. The runtime decides whether the members are stated right.
    /// </summary>
    // issue 350
    private const string TupleMethods = """
        #nullable disable
        using System;
        using System.Collections.Generic;
        public enum Tone { Low, Mid = 5, High = -3 }
        public readonly struct Money { public readonly int Cents; public readonly bool Net; public Money(int cents, bool net) { Cents = cents; Net = net; } public int Twice() => checked(Cents * 2); }
        public sealed class Row { public int A; public Row(int a) { A = a; } }
        public static class T
        {
            static (int Count, string Problem) Counted(int a, bool b) => (a, b ? "x" : null);
            static (int, int) Swapped((int A, int B) t) => (t.B, t.A);
            static int Less((int A, int B) t) => unchecked(t.Item1 - t.Item2);
            static (int A, (long B, bool C) D) Nested(int a, bool b) => (a, (unchecked(a * 2L), b));
            static T2 Id<T2>(T2 x) => x;
            static int Row((Row R, int N) t) => t.R == null ? t.N : t.R.A;
            public static int Order(int a, int b) => Less((a, b));
            public static int Swap(int a, int b) => Less(Swapped((a, b)));
            public static int Names(int a, int b) { (int X, int Y) t = (a, b); (int Y, int X) u = t; return unchecked(u.X - u.Y); }
            public static long Inner(int a, bool b) { var t = Nested(a, b); return t.D.C ? t.D.B : t.A; }
            public static bool Equal(int a, int b) => (a, b) == (b, a);
            public static bool NotEqual(int a, int b, bool c) => Nested(a, c) != Nested(b, true);
            public static bool EqualNested(int a, int b, bool c) => Nested(a, c) == Nested(b, true);
            public static bool Widened(int a, long b) { var t = (a, 1); var u = (b, 1L); return t == u; }
            public static bool Lifted(int a, int b, bool c) { int? x = c ? a : null; var t = (x, 1); (int?, int) u = (b, 1); return t == u; }
            public static bool Texts(int a, int b, bool c) => Counted(a, c) == Counted(b, true);
            public static bool Decimals(int a, int b) { var t = ((decimal)a, 1.0m); var u = ((decimal)b, 1.00m); return t == u; }
            public static int OrderOfParts(int a, int b) { try { return (checked(a + 1), 1 / b) == (0, 0) ? 1 : 2; } catch (OverflowException) { return -1; } catch (DivideByZeroException) { return -2; } }
            public static int Empty(int a, bool b) { (int N, Row R) t = default; if (b) t = (a, new Row(7)); return t.R == null ? t.N : t.R.A; }
            public static int EmptyNested(int a, bool b) { (int, (Money, int?), Tone) t = default; if (b) t = (a, (new Money(a, true), a), Tone.Mid); var (n, (m, o), e) = t; return m.Net ? m.Cents : o.HasValue ? 1 : unchecked(n + (int)e + m.Cents); }
            public static bool EmptyIsEqual(int a) { (int, (bool, long)) t = default; return t == (a, (false, 0L)); }
            static int Changed((int A, int B) t, int a) { if (a > 2) t = (a, 1); else t = default; return t.A; }
            public static int Parameter(int a, int b) { var t = (b, b); var n = Changed(t, a); return unchecked(n - t.Item1); }
            public static int Copied(int a, int b) { var t = (a, b); var u = t; t = (b, a); return unchecked(u.a * 3 - t.b); }
            public static int Loop(int a) { var t = (Sum: 0, Last: 0); for (var i = 0; i < 4; i++) t = (unchecked(t.Sum + a), i); return unchecked(t.Sum + t.Last); }
            public static int Struct(int a, bool b) { var t = (a, new Money(a, b)); var (_, m) = t; return m.Net ? m.Twice() : 0; }
            public static int StructField(int a, bool b) { var t = (a, new Money(a, b)); return t.Item2.Cents; }
            public static int Seven(int a, int b) { var t = (a, b, 1, 2L, true, Tone.High, (b, a)); return unchecked(t.Item1 * 2 + (int)t.Item4 + (int)t.Item6 + t.Item7.b - (t.Item5 ? t.Item3 : 0)); }
            public static int Null(int a, bool b) => Row((b ? new Row(a) : null, 4));
            public static int Throws(int a, int b) { var t = (A: a, B: b); try { t = (t.B, checked(t.A * 2)); } catch (OverflowException) { return t.Item1; } return t.Item2; }
            public static int Lambda(int a, int b) { Func<(int A, int B), int> f = t => checked(t.A + b); return f((a, b)); }
            public static int Switch(int a, bool b) => (a, b) switch { (0, _) => 1, (_, true) => 2, ( > 5, false) => 3, _ => 4 };
            public static int Pattern(int a, int b) { var t = (a, b); return t is (1, > 2) ? 1 : t is { Item1: 2 } ? 2 : 0; }
            public static int Decided(int a, bool b) { var t = b ? (a, 1) : (1, a); return unchecked(t.Item1 * 2 - t.Item2); }
        }
        """;

    /// <summary>Tuples as the model describes them (ADR-78): made, read, compared, nested, as <c>default</c>, as a parameter, a result and a local variable.</summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task TuplesBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 579
    {
        var image = Compile(TupleMethods, optimization);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], loops: true, texts: IrText.Number, throws: true);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var inputs = Inputs(method).ToList();
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval report \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]"))}]\nend {method.Name}\n\n");
            expected.AddRange(inputs.Select(i => $"{method.Name}: {Run(method, i)}"));
        }

        await AgreeAsync(lean.ToString(), expected);
        foreach (var name in new[] { "Equal", "NotEqual", "EqualNested", "Widened", "Lifted", "Texts", "Decimals", "EmptyIsEqual" })
        {
            Assert.Contains(name + ": 1", expected);
            Assert.Contains(name + ": 0", expected);
        }
    }

    /// <summary>A tuple as the entry of a list: the whole object is in the heap of the model, with the one inside it.</summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task TuplesInAListBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 579
    {
        const string source = """
            using System.Collections.Generic;
            public static class T
            {
                public static long Sum(List<(int A, (long B, bool C) D)> xs, int i) { var x = xs[i]; return x.D.C ? x.D.B : x.A; }
                public static bool Same(List<(int A, (long B, bool C) D)> xs, int i) => xs[i] == xs[0];
                public static int Count(List<(int A, (long B, bool C) D)> xs, int i) => unchecked(xs.Count + i);
                public static int Found(List<(int A, (long B, bool C) D)> xs, int i) { for (var n = 0; n < xs.Count; n++) if (xs[n].A == i) return n; return -1; }
            }
            """;
        List<(int, (long, bool))>?[] lists = [null, [], [(1, (5, true))], [(1, (5, true)), (2, (6, false)), (1, (5, true)), (0, (0, false))]];
        var image = Compile(source, optimization);
        var lean = new StringBuilder(Prelude).Append("""
            def made (i : Image) (c : Nat) (parts : List (Nat × Value)) : Obj := match i.cls c with
              | some k => match i.blank k with
                | .inst e t f => .inst e t fun x => (assoc parts x).getD (f x)
                | o => o
              | none => .array .other []

            def reportOn (name : String) (i : Image) (inputs : List (List Obj × List Value)) : IO Unit := match load i with
              | none => IO.println s!"{name}: does not decode"
              | some p => for (heap, args) in inputs do match enter p p.image.entry args with
                | none => IO.println s!"{name}: no entry"
                | some f => IO.println <| s!"{name}: " ++ match run p 2000 f (startWorld p.image heap) with
                  | .returned (some (.num (.i32 b))) _ => toString b.toInt
                  | .returned (some (.num (.i64 b))) _ => toString b.toInt
                  | .returned _ _ => "reference"
                  | .threw e _ => s!"threw {e.label}"
                  | .stuck => "stuck"
                  | .outOfFuel => "out of fuel"


            """);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], loops: true);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var program = extraction.Image;
            var labels = new TokenLabels(program);
            var kind = program.Methods[0].Parameters[0];
            string Part(int type, int part) => labels.Text(program.Fields.Single(f => f.Owner == type && f.Name.EndsWith($"::Item{part}", StringComparison.Ordinal)).Token);
            var inner = program.Fields.Single(f => f.Owner == kind.Class && f.Name.EndsWith(">>::Item2", StringComparison.Ordinal)).Kind.Class;
            List<string> inputs = [];
            foreach (var list in lists)
            {
                List<string> heap = [];
                foreach (var (a, (b, c)) in list ?? [])
                {
                    heap.Add($"made Extracted.body {labels.Text(inner)} [({Part(inner, 1)}, {Lean(b)}), ({Part(inner, 2)}, {Lean(c)})]");
                    heap.Add($"made Extracted.body {labels.Text(kind.Class)} [({Part(kind.Class, 1)}, {Lean(a)}), ({Part(kind.Class, 2)}, .ref (some {heap.Count - 1}))]");
                }

                heap.Add($".list ({ProgramText.Kind(kind.Element, labels.Text)}) [{string.Join(", ", Enumerable.Range(0, list?.Count ?? 0).Select(n => $".ref (some {(n * 2) + 1})"))}]");
                foreach (var index in new[] { 0, 1, 2, 3, 4, -1 })
                {
                    inputs.Add($"([{string.Join(", ", heap)}], [.ref {(list is null ? "none" : $"(some {heap.Count - 1})")}, {Lean(index)}])");
                    expected.Add($"{method.Name}: {Run(method, [list!, index])}");
                }
            }

            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval reportOn \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs)}]\nend {method.Name}\n");
        }

        await AgreeAsync(lean.ToString(), expected);
        Assert.Contains("Sum: 5", expected);
        Assert.Contains("Sum: threw argumentOutOfRange", expected);
        Assert.Contains("Same: 1", expected);
        Assert.Contains("Same: 0", expected);
    }

    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task DecimalsBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization)
    {
        var random = new Random(350);
        List<decimal> numbers = [0m, 0.00m, new(0, 0, 0, true, 3), 1m, 1.00m, -1m, 0.1m, 0.4m, 0.5m, 0.6m, -0.5m, 1.5m, 2.50m, -7.25m, 0.05m, 19.99m, new(1, 0, 0, false, 28), new(5, 0, 0, false, 28), new(1, 0, 0, true, 28),
            decimal.MaxValue, decimal.MinValue, decimal.MaxValue - 1m, new(-1, -1, -1, false, 1), new(-1, -1, -1, true, 1), new(-1, -1, -1, false, 28), new(-2, -1, -1, false, 28), new(-1, -1, -1, true, 14),
            new(-1, -1, 0x7FFFFFFF, false, 0), new(0, 0, int.MinValue, false, 0), new(0, 0, int.MinValue, false, 5), 4294967296m, 18446744073709551616m, 1000000000000.01m];
        numbers.AddRange(Enumerable.Range(0, 27).Select(i => new decimal(random.Next(int.MinValue, int.MaxValue), random.Next(int.MinValue, int.MaxValue), i % 3 == 0 ? 0 : random.Next(int.MinValue, int.MaxValue), i % 2 == 0, (byte)random.Next(0, 29))));
        object[] Values(Type type) => type == typeof(decimal) ? [.. numbers] : type == typeof(long) ? [0L, 1L, -1L, int.MinValue - 1L, long.MaxValue, long.MinValue] : [0, 1, -1, int.MaxValue, int.MinValue];

        var image = Compile(DecimalMethods, optimization);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, []);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var inputs = method.GetParameters().Aggregate((IEnumerable<object[]>)[[]], (rows, p) => rows.SelectMany(r => Values(p.ParameterType).Select(v => (object[])[.. r, v]))).ToList();
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n");
            foreach (var part in inputs.Chunk(500))
            {
                lean.Append(CultureInfo.InvariantCulture, $"#eval report \"{method.Name}\" Extracted.body [{string.Join(",\n  ", part.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]"))}]\n");
            }

            lean.Append(CultureInfo.InvariantCulture, $"end {method.Name}\n\n");
            expected.AddRange(inputs.Select(i => $"{method.Name}: {Run(method, i)}"));
        }

        await AgreeAsync(lean.ToString(), expected);
        var pairs = numbers.SelectMany(a => numbers.Select(b => (a, b))).ToList();
        Assert.IsTrue(expected.Contains("Add: threw overflow") && expected.Contains("Caught: 3"), "Some sums are too large.");
        Assert.IsGreaterThan(100, pairs.Count(p => Rounds(p.a, p.b)), "Many sums are rounded.");

        static bool Rounds(decimal a, decimal b)
        {
            try
            {
                return Units(a + b) != Units(a) + Units(b);
            }
            catch (OverflowException)
            {
                return false;
            }
        }
    }

    private static bool IsImmutable(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>);

    /// <summary>The ImmutableArray with this array in it, and the one of default for null.</summary>
    private static object Frozen(IList? array, Type element) => typeof(ImmutableCollectionsMarshal).GetMethod(nameof(ImmutableCollectionsMarshal.AsImmutableArray))!.MakeGenericMethod(element).Invoke(null, [array])!;

    /// <summary>
    /// IEnumerable and ImmutableArray as parameters (ADR-77), behind the first a list and an array: null and default, no entry, two parameters that are the same one,
    /// a condition that throws, reading twice, and entries that are structs or of a class that is not sealed.
    /// </summary>
    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public async Task MoreSequencesBehaveInTheModelAsOnTheRuntime(OptimizationLevel optimization) // issue 571
    {
        const string header = "using System; using System.Collections.Generic; using System.Collections.Immutable; using System.Linq; public class Item { public int V; }\npublic static class T\n{\n";
        const string conditions = """
            static bool Good(Item x) => x.V > 0;
            public static bool AllPositive(SEQ<int> a, SEQ<int> b, int i) => a.All(x => x > 0);
            public static bool AnyMore(SEQ<long> a, SEQ<long> b, int i) => a.Any(x => x > i);
            public static bool Twice(SEQ<int> a, SEQ<int> b, int i) => a.Any(x => x == i) && a.All(x => x <= i) && b.Any(x => x > 0);
            public static bool AllGood(SEQ<Item> a, SEQ<Item> b, int i) => a.All(Good);
            public static bool AnyRead(SEQ<Item> a, SEQ<Item> b, int i) => a.Any(x => x.V > 0);
            public static int Calls(SEQ<int> a, SEQ<int> b, int i) { var n = 0; a.All(x => { n++; return x > 0; }); a.Any(x => { n += 100; return x > 0; }); return n; }
            public static bool Nothing(SEQ<int> a, SEQ<int> b, int i) { Func<int, bool> none = null; return a.All(none); }

            """;
        const string members = """
            public static int Length(ImmutableArray<int> a, ImmutableArray<int> b, int i) => a.Length;
            public static bool IsEmpty(ImmutableArray<Item> a, ImmutableArray<Item> b, int i) => a.IsEmpty;
            public static bool IsDefault(ImmutableArray<int> a, ImmutableArray<int> b, int i) => a.IsDefault;
            public static bool IsDefaultOrEmpty(ImmutableArray<int> a, ImmutableArray<int> b, int i) => a.IsDefaultOrEmpty;
            public static int At(ImmutableArray<int> a, ImmutableArray<int> b, int i) => a[i];
            public static int Field(ImmutableArray<Item> a, ImmutableArray<Item> b, int i) => a[i].V;
            public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b, int i) => a == b;
            public static bool Differ(ImmutableArray<int> a, ImmutableArray<int> b, int i) => a != b;
            public static int Sum(ImmutableArray<int> a, ImmutableArray<int> b, int i) { var sum = 0; for (var n = 0; n < a.Length; n++) sum = unchecked(sum + a[n]); return sum; }

            """;
        const string searches = """
            public static int Number(IEnumerable<int> a, IEnumerable<int> b, int i) => a.Count();
            public static bool Filled(IEnumerable<Item> a, IEnumerable<Item> b, int i) => a.Any();
            public static int Counted(IEnumerable<int> a, IEnumerable<int> b, int i) => a.Count(x => x > i);
            public static int Found(IEnumerable<int> a, IEnumerable<int> b, int i) => a.First(x => x > i);
            public static int OrZero(IEnumerable<int> a, IEnumerable<int> b, int i) => a.FirstOrDefault(x => x > i);

            """;
        string Of(string text, string sequence) => header + text.Replace("SEQ", sequence, StringComparison.Ordinal) + "}";

        foreach (var entry in new[] { "class", "struct" })
        {
            string As(string source) => source.Replace("public class Item", "public " + entry + " Item", StringComparison.Ordinal);
            foreach (var arrays in new[] { false, true })
            {
                var passed = await ItemsAgreeAsync(As(Of(conditions, "IEnumerable")), optimization, ProgramShape.List, arrays);
                foreach (var name in new[] { "AllPositive", "AnyMore", "Twice", "AnyRead", "AllGood" })
                {
                    Assert.Contains(name + ": 1", passed);
                    Assert.Contains(name + ": 0", passed);
                    Assert.Contains(name + ": threw argumentNull", passed);
                }

                Assert.AreEqual(entry == "class", passed.Contains("AllGood: threw nullReference"), "Only an entry that is an object can be null.");
                Assert.Contains("Calls: 101", passed, "Both stop at the first entry that decides.");
            }

            var frozen = await ItemsAgreeAsync(As(Of(conditions, "ImmutableArray")), optimization, ProgramShape.Array);
            foreach (var name in new[] { "AllPositive", "AnyMore", "Twice", "AnyRead", "AllGood" })
            {
                Assert.Contains(name + ": 1", frozen);
                Assert.Contains(name + ": 0", frozen);
                Assert.Contains(name + ": threw nullReference", frozen, "The ImmutableArray of default has no array.");
            }

            Assert.Contains("Nothing: threw nullReference", frozen, "The array is asked for before the function.");
            Assert.Contains("Nothing: threw argumentNull", frozen);
        }

        foreach (var arrays in new[] { false, true })
        {
            var searched = await ItemsAgreeAsync(Of(searches, ""), optimization, ProgramShape.List, arrays);
            foreach (var line in new[] { "Number: 0", "Number: 3", "Number: threw argumentNull", "Filled: 1", "Filled: 0", "Counted: 0", "Counted: threw argumentNull", "Found: 5", "Found: threw invalidOperation", "OrZero: 5", "OrZero: 0" })
            {
                Assert.Contains(line, searched);
            }
        }

        var read = await ItemsAgreeAsync(Of(members, ""), optimization, ProgramShape.Array);
        foreach (var line in new[] { "Length: 0", "Length: 3", "Length: threw nullReference", "IsEmpty: 1", "IsEmpty: threw nullReference", "IsDefault: 1", "IsDefault: 0", "IsDefaultOrEmpty: 1", "IsDefaultOrEmpty: 0",
            "At: 5", "At: threw indexOutOfRange", "At: threw nullReference", "Field: 5", "Field: threw nullReference", "Same: 1", "Same: 0", "Differ: 1", "Differ: 0", "Sum: threw nullReference" })
        {
            Assert.Contains(line, read);
        }
    }

    private static async Task<List<string>> ItemsAgreeAsync(string source, OptimizationLevel optimization, ProgramShape shape, bool arrays = false)
    {
        var image = Compile(source, optimization);
        var types = Assembly.Load(image);
        var item = types.GetType("Item")!;
        var lean = new StringBuilder(Prelude).Append("""
            /-- An object of a class with one value in one of its fields. -/
            def thing (i : Image) (c field : Nat) (v : Value) : Obj := match i.cls c with
              | some k => match i.blank k with
                | .inst e t f => .inst e t fun x => if x = field then v else f x
                | o => o
              | none => .array .other []

            def reportOn (name : String) (i : Image) (inputs : List (List Obj × List Value)) : IO Unit := match load i with
              | none => IO.println s!"{name}: does not decode"
              | some p => for (heap, args) in inputs do match enter p p.image.entry args with
                | none => IO.println s!"{name}: no entry"
                | some f => IO.println <| s!"{name}: " ++ match run p 2000 f (startWorld p.image heap) with
                  | .returned (some (.num (.i32 b))) _ => toString b.toInt
                  | .returned (some (.num (.i64 b))) _ => toString b.toInt
                  | .returned _ _ => "reference"
                  | .threw e _ => s!"threw {e.label}"
                  | .stuck => "stuck"
                  | .outOfFuel => "out of fuel"


            """);
        var expected = new List<string>();
        foreach (var method in types.GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [new FieldName("Item", "V")], loops: true);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var program = extraction.Image;
            var kind = program.Methods[0].Parameters[0];
            Assert.AreEqual(shape, kind.Shape, method.Name);
            var type = method.GetParameters()[0].ParameterType;
            var element = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
            object? Entry(long? value)
            {
                if (element != item)
                {
                    return element.IsEnum ? Enum.ToObject(element, value ?? 0) : Convert.ChangeType(value ?? 0, element, CultureInfo.InvariantCulture);
                }

                // A struct is always there, so null stands for its zero.
                var made = value is null && !item.IsValueType ? null : Activator.CreateInstance(item);
                item.GetField("V")!.SetValue(made ?? Activator.CreateInstance(item), (int)(value ?? 0));
                return made;
            }

            IList? Make(long?[]? values)
            {
                if (values is null)
                {
                    return null;
                }

                var array = Array.CreateInstance(element, values.Length);
                for (var n = 0; n < values.Length; n++)
                {
                    array.SetValue(Entry(values[n]), n);
                }

                return type.IsArray || arrays || IsImmutable(type) ? array : (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(element), array)!;
            }

            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n");
            var labels = new TokenLabels(program);
            List<string> inputs = [];
            long?[]?[] contents = [null, [], [0], [5, -3], [5, null], [-3, 5, 2147483647]];
            foreach (var (left, right) in contents.SelectMany(l => contents.Append(l).Select((r, n) => (l, n == contents.Length ? "same" : (object?)r))))
            {
                var a = Make(left);
                var b = right is "same" ? a : Make((long?[]?)right);
                List<string> heap = [];
                string Place(IList? array)
                {
                    if (array is null)
                    {
                        return ".ref none";
                    }

                    List<string> entries = [];
                    foreach (var value in array)
                    {
                        if (element == item && value is not null)
                        {
                            heap.Add($"thing Extracted.body {labels.Of(kind.Class)} {labels.Of(program.Fields.Single(f => f.Name == "Item::V").Token)} ({Lean(item.GetField("V")!.GetValue(value)!)})");
                        }

                        entries.Add(element == item ? value is null ? ".ref none" : $".ref (some {heap.Count - 1})" : kind.Element.Shape == ProgramShape.Int64
                            ? Lean(Convert.ToInt64(value, CultureInfo.InvariantCulture)) : Lean(value!));
                    }

                    heap.Add($".{(shape == ProgramShape.List ? "list" : "array")} ({ProgramText.Kind(kind.Element, labels.Text)}) [{string.Join(", ", entries)}]");
                    return $".ref (some {heap.Count - 1})";
                }

                var first = Place(a);
                var second = right is "same" ? first : Place(b);
                foreach (var index in new[] { 0, 1, 3, -1, int.MinValue })
                {
                    inputs.Add($"([{string.Join(", ", heap)}], [{first}, {second}, {Lean(index)}])");
                    var ran = Run(method, IsImmutable(type) ? [Frozen(a, element), Frozen(b, element), index] : [a!, b!, index]);
                    expected.Add($"{method.Name}: {(type.IsInterface && ran == "threw argumentOutOfRange" ? "threw other" : ran)}");
                }
            }

            lean.Append(CultureInfo.InvariantCulture, $"#eval reportOn \"{method.Name}\" Extracted.body [{string.Join(",\n  ", inputs)}]\nend {method.Name}\n");
        }

        await AgreeAsync(lean.ToString(), expected);
        return expected;
    }

    // issue 353
    [TestMethod]
    public async Task IntegerMathAndNullGuardAgreeWithTheRuntime()
    {
        var methods = new StringBuilder();
        var inputs = new Dictionary<string, List<object[]>>(StringComparer.Ordinal);
        foreach (var (type, low, high) in new (string, long, long)[]
        {
            ("sbyte", sbyte.MinValue, sbyte.MaxValue), ("byte", 0, byte.MaxValue),
            ("short", short.MinValue, short.MaxValue), ("ushort", 0, ushort.MaxValue),
            ("int", int.MinValue, int.MaxValue), ("uint", 0, uint.MaxValue),
            ("long", long.MinValue, long.MaxValue), ("ulong", 0, -1),
        })
        {
            foreach (var op in new[] { "Min", "Max", "Clamp" })
            {
                var name = op + type;
                var args = $"({type})a, ({type})b" + (op == "Clamp" ? $", ({type})c" : "");
                methods.AppendLine($"public static long {name}(long a, long b, long c) => unchecked((long)Math.{op}({args}));");
                inputs[name] = [[low, high, high], [high, low, low], [1L, low, high], [low, high, low], [high, high, high]];
            }
        }

        methods.AppendLine("public static int Guard(bool present) { ArgumentNullException.ThrowIfNull(present ? new Cell() : null, null); return 1; }");
        inputs["Guard"] = [[false], [true]];
        var image = Compile("using System; public sealed class Cell {} public static class T {" + methods + "}", OptimizationLevel.Release);
        var lean = new StringBuilder(Prelude);
        var expected = new List<string>();
        foreach (var method in Assembly.Load(image).GetType("T")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var extraction = ProgramExtractor.Extract(image, method.MetadataToken, [], texts: IrText.Number, throws: true);
            Assert.IsNotNull(extraction.Image, $"{method.Name}: {extraction.Unsupported}");
            var rows = inputs[method.Name];
            var arguments = rows.Select(i => "[" + string.Join(", ", i.Select(Lean)) + "]");
            lean.Append(CultureInfo.InvariantCulture, $"namespace {method.Name}\n{ProgramText.Section(extraction, method.Name)}\n#eval report \"{method.Name}\" Extracted.body [{string.Join(", ", arguments)}]\nend {method.Name}\n\n");
            expected.AddRange(rows.Select(i => $"{method.Name}: {Run(method, i)}"));
        }

        Assert.HasCount(122, expected);
        await AgreeAsync(lean.ToString(), expected);
    }
}
