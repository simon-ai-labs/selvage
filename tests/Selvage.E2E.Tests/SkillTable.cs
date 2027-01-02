namespace Selvage.E2E.Tests;

internal sealed record SkillCase(string Row, bool Works, string Entry, string Member, bool Rejected = false, bool Alone = false)
{
    public override string ToString() => $"{Row} / {(Works ? "Works" : "Does not work")} / {Entry}";
}

internal static class SkillTable
{
    internal static IReadOnlyList<SkillCase> Cases { get; } = Build();

    private static List<SkillCase> Build()
    {
        var cases = new List<SkillCase>();
        var row = "Parameters and result";
        void Add(string entry, bool works, bool rejected, string[] members)
        {
            foreach (var member in members)
            {
                var code = member.Contains("[Verify]", StringComparison.Ordinal) ? member : "[Verify] public static " + member;
                cases.Add(new SkillCase(row, works, entry, code, rejected));
            }
        }

        void Works(string entry, params string[] methods) => Add(entry, true, false, methods);
        void Open(string entry, params string[] methods) => Add(entry, false, false, methods);
        // The class of such a case would decide the others of its project as well.
        void Alone(bool rejected, string entry, string method) => cases.Add(new SkillCase(row, false, entry, "[Verify] public static " + method, rejected, Alone: true));
        static string Implements(string type, string members) => $"public sealed class Own : {type} {{ {members} System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!; }}";
        void Rejected(string entry, params string[] methods) => Add(entry, false, true, methods);

        foreach (var type in new[] { "bool", "int", "long", "uint", "ulong", "byte", "sbyte", "short", "ushort", "string" })
        {
            Works($"`{type}`", $"{type} M({type} a) {{ Spec.Ensures(({type} r) => r == a); return a; }}");
        }

        Works("enums over these", "E M(E a) { Spec.Ensures((E r) => r == a); return a; } public enum E : byte { A, B }");
        Works("`Nullable<T>` of these (`int?`)", "int? M(int? a) { Spec.Ensures((int? r) => r == a); return a; }");
        Works("`decimal` with constants, comparisons, `+`, `-` and conversions from `int` and `long`",
            "bool M(decimal total, decimal paid, decimal amount) { Spec.Requires(total >= 0m && total <= 1000m && paid >= 0m && paid <= total && amount <= 1000m); Spec.Ensures((bool r) => r == (amount > 0m && paid + amount <= total)); return amount > 0m && paid + amount <= total; }",
            "decimal M(int a, long b) { Spec.Ensures((decimal r) => r == a - (decimal)b + 1.5m); return a - (decimal)b + 1.5m; }");
        Rejected("`*`, `/`, `%` and rounding of `decimal`", [.. new[] { "a * a", "a / 3m", "a % 3m", "Math.Round(a)" }.Select(e => $"decimal M(decimal a) {{ Spec.Ensures((decimal r) => r == {e}); return {e}; }}")]);
        Rejected("`decimal?`", Parameter("decimal?"));
        Works("`BigInteger` with `+`, `-`, `*`, comparisons and conversions from and to `int` and `long`",
            "BigInteger M(int a, long b) { Spec.Ensures((BigInteger r) => r == (BigInteger)a * b + a - b); return (BigInteger)a * b + a - b; }",
            "int M(BigInteger a) { Spec.Requires(a >= 0 && a <= 100); Spec.Ensures((int r) => r == a); return (int)a; }",
            "long M(BigInteger a) { Spec.Requires(a >= 0 && a <= 100); Spec.Ensures((long r) => r == a); return (long)a; }");
        Works("classes, records and structs of the same assembly",
            "int M(C a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.X); return a.X; } public int X;",
            "int M(R a) { Spec.Requires(a is not null); Spec.Ensures((int r) => r == a.X); return a.X; } public record R(int X);",
            "int M(S a) { Spec.Ensures((int r) => r == a.X); return a.X; } public struct S { public int X; }");

        static string Parameter(string type) => $"int M({type} a) {{ Spec.Ensures((int r) => r == 1); return 1; }}";
        Rejected("`char` (fine inside a method, see Strings)", Parameter("char"));
        // issue 351
        foreach (var type in new[] { "float", "double" })
        {
            Works($"`{type}`", Parameter(type));
        }

        Rejected("floating-point addition", "double M(double a) { Spec.Ensures((double r) => r == a + a); return a; }");
        foreach (var type in new[] { "DateTime", "Guid", "object" })
        {
            Rejected($"`{type}`", Parameter(type));
        }

        // issue 579
        Works("tuples of two to seven of these (a clause names a part by its name or `Item1`, and compares two tuples with `==`; write the type in the lambda exactly as the method does: `Spec.Ensures(((int Count, string? Problem) r) => r.Count >= 0)`)",
            "(int Count, string? Problem) M(int a) { Spec.Ensures(((int Count, string? Problem) r) => r.Count >= 0); return a < 0 ? (0, \"negative\") : (a, null); }",
            "(int A, int B) M((int A, int B) t) { Spec.Ensures(((int A, int B) r) => r == (t.B, t.Item1)); return (t.B, t.A); }",
            "(int, int, int, int, int, int, bool) M(int a) { Spec.Ensures(((int, int, int, int, int, int, bool) r) => r.Item7); return (a, a, a, a, a, a, true); }");
        Rejected("other structs of .NET such as `TimeSpan`", Parameter("TimeSpan"));
        Rejected("tuples with a `float` or `double` or with eight and more parts", Parameter("(int, double)"), Parameter("(float, int)"), Parameter("(int, int, int, int, int, int, int, int)"));
        Rejected("`(int, int)?`", Parameter("(int, int)?"));
        Rejected("arrays of tuples", Parameter("(int, int)[]"));
        Rejected("generic structs", Parameter("Box<int>") + " public struct Box<T> { public T X; }");
        Rejected("interfaces", Parameter("IDisposable"));
        Rejected("`Func`", Parameter("Func<int>"));
        Rejected("enums of .NET itself", Parameter("DayOfWeek"));

        row = "Strings";
        Works("`==`", "bool M(string s) { Spec.Ensures((bool r) => r == (s == \"ok\")); return s == \"ok\"; }");
        Works("`!=`", "bool M(string s) { Spec.Ensures((bool r) => r == (s != \"ok\")); return s != \"ok\"; }");
        Works("`Equals` (also with `StringComparison.Ordinal`)",
            "bool M(string a, string b) { Spec.Ensures((bool r) => r == (a == b)); return string.Equals(a, b); }",
            "bool M(string a, string b) { Spec.Ensures((bool r) => r == (a == b)); return string.Equals(a, b, StringComparison.Ordinal); }");
        Works("`string.IsNullOrEmpty`", "bool M(string s) { Spec.Ensures((bool r) => r == (s == null || s.Length == 0)); return string.IsNullOrEmpty(s); }");
        Works("`switch`", "int M(string s) { Spec.Ensures((int r) => r == (s == \"x\" ? 1 : 0)); return s switch { \"x\" => 1, _ => 0 }; }",
            "int M(string s) { Spec.Ensures((int r) => r >= 0); return s switch { \"one\" => 1, \"two\" => 2, \"three\" => 3, \"four\" => 4, \"five\" => 5, \"six\" => 6, \"seven\" => 7, _ => 0 }; }");
        Works("`Length`", "int M(string s) { Spec.Requires(s != null); Spec.Ensures((int r) => r == s.Length); return s.Length; }");
        Works("a character at a constant index from 0 to 255 (`code[0] == 'P'`)",
            "bool M(string code) { Spec.Requires(code != null); Spec.Ensures((bool r) => !r || code.Length > 0); return code.Length > 0 && code[0] == 'P'; }");
        Works("a `char` in a local variable or handed to a method of the same assembly",
            "bool M(string s) { Spec.Requires(s != null); Spec.Ensures((bool r) => !r || s.Length > 0); if (s.Length == 0) return false; char c = s[0]; return Digit(c); } static bool Digit(char c) => c >= '0' && c <= '9';");
        Works("joining strings (`+` and `$\"{a}: {b}\"` with any number of parts, `string.Concat` with two to four; write the clause with the same parts in the same order as the code)",
            "string M(string a, string b) { Spec.Ensures((string r) => r == a + b); return a + b; }",
            "string M(string a, string b) { Spec.Ensures((string r) => r == $\"{a}: {b}\"); return $\"{a}: {b}\"; }",
            "string M(string a, string b) { Spec.Ensures((string r) => r == a + b + a + b); return string.Concat(a, b, a, b); }",
            "string M(string a, string b) { Spec.Ensures((string r) => r == $\"{a}:{b}:{a}\"); return $\"{a}:{b}:{a}\"; }");

        Works("`StartsWith` and `EndsWith` with a literal and `StringComparison.Ordinal` or with a `char` (in the code, not in a clause)",
            "bool M(string s) { Spec.Requires(s != null); Spec.Ensures((bool r) => !r || s.Length > 1); return s.StartsWith(\"ab\", StringComparison.Ordinal); }",
            "bool M(string s) { Spec.Requires(s != null); Spec.Ensures((bool r) => !r || s.Length > 0); return s.EndsWith(\"b\", StringComparison.Ordinal); }",
            "bool M(string s) { Spec.Requires(s != null); Spec.Ensures((bool r) => !r || s.Length > 0); return s.StartsWith('a') || s.EndsWith('b'); }");
        Works("an `int` or a `long` as text with `n.ToString(CultureInfo.InvariantCulture)` and an enum of the project with `state.ToString()`, in the method and in clauses (`r == \"R-\" + n.ToString(CultureInfo.InvariantCulture)`)",
            "string M(int n) { Spec.Ensures((string r) => r == \"R-\" + n.ToString(CultureInfo.InvariantCulture)); return \"R-\" + n.ToString(CultureInfo.InvariantCulture); }",
            "string M(long n) { Spec.Ensures((string r) => r == \"R-\" + n.ToString(CultureInfo.InvariantCulture)); return \"R-\" + n.ToString(CultureInfo.InvariantCulture); }",
            "string M(E state) { Spec.Ensures((string r) => r == state.ToString()); return state.ToString(); } public enum E { A, B }");

        static string LengthOf(string expression) => $"int M(string s) {{ Spec.Requires(s != null && s.Length > 0); Spec.Ensures((int r) => r >= 0); return ({expression}).Length; }}";
        static string TextTest(string expression) => $"bool M(string s) {{ Spec.Requires(s != null && s.Length > 0); Spec.Ensures((bool r) => !r || s.Length > 0); return {expression}; }}";
        Open("a number, an enum, a `char`, an alignment or a format in `$\"…\"` (write `{n.ToString(CultureInfo.InvariantCulture)}`)",
            LengthOf("$\"{s.Length}\""), LengthOf("$\"{StringComparison.Ordinal}\""), LengthOf("$\"{s[0]}\""), LengthOf("$\"{s,5}\""), LengthOf("$\"{s:X}\""));
        Open("`Substring`", LengthOf("s.Substring(1)"));
        Open("`Trim`", LengthOf("s.Trim()"));
        Open("`string.Join`", LengthOf("string.Join(\",\", s, s)"));
        Open("`StartsWith(\"x\")` without `StringComparison.Ordinal`", TextTest("s.StartsWith(\"x\")"));
        Open("`IndexOf`", TextTest("s.IndexOf('a') >= 0"));
        Open("`Contains`", TextTest("s.Contains(\"a\")"));
        Open("`ToString()` of a number without a culture, with a format or of `uint` or `ulong`",
            LengthOf("s.Length.ToString()"), LengthOf("s.Length.ToString(\"X\", CultureInfo.InvariantCulture)"), LengthOf("((ulong)s.Length).ToString(CultureInfo.InvariantCulture)"), LengthOf("((uint)s.Length).ToString(CultureInfo.InvariantCulture)"));
        Open("`ToString()` of an enum with `[Flags]` or two names for one value",
            "int M(E e) { Spec.Ensures((int r) => r >= 0); return e.ToString().Length; } [Flags] public enum E { A = 1, B = 2 }",
            "int M(E e) { Spec.Ensures((int r) => r >= 0); return e.ToString().Length; } public enum E { A = 1, B = 1 }");
        Open("`string.IsNullOrWhiteSpace`", TextTest("string.IsNullOrWhiteSpace(s)"));
        Open("comparisons that ignore case", TextTest("string.Equals(s, \"a\", StringComparison.OrdinalIgnoreCase)"));
        Open("`char.IsDigit` (write `c >= '0' && c <= '9'`)", TextTest("char.IsDigit(s[0])"));
        Open("`s[i]` with a variable", "bool M(string s, int i) { Spec.Requires(s != null && i >= 0 && i < s.Length); Spec.Ensures((bool r) => !r || s.Length > i); return s[i] == 'a'; }");
        Open("`s[^1]`", TextTest("s[^1] == 'a'"));
        Open("`foreach` over a string", "int M(string s) { Spec.Requires(s != null); Spec.Ensures((int r) => r == s.Length); int n = 0; foreach (char c in s) n++; return n; }");
        Open("Open for too many paths: characters at four places in a row, or at three if each is compared twice, as for a digit, or the method decides more besides",
            "bool M(string s) { Spec.Requires(s != null); Spec.Ensures((bool r) => !r || s.Length == 4); return s.Length == 4 && s[0] == 'a' && s[1] == 'b' && s[2] == 'c' && s[3] == 'd'; }",
            "bool M(string s) { Spec.Requires(s != null); Spec.Ensures((bool r) => !r || s.Length == 3); return s.Length == 3 && D(s[0]) && D(s[1]) && D(s[2]); } static bool D(char c) => c >= '0' && c <= '9';");
        Open("a `switch` over texts such as `\"one\"` to `\"ten\"` that C# tells apart by several characters (compare with `==` one after another, also twenty texts)",
            "int M(string s) { Spec.Ensures((int r) => r >= 0); return s switch { \"one\" => 1, \"two\" => 2, \"three\" => 3, \"four\" => 4, \"five\" => 5, \"six\" => 6, \"seven\" => 7, \"eight\" => 8, \"nine\" => 9, \"ten\" => 10, _ => 0 }; }");

        row = "Collections";
        Works("new arrays of a constant length up to 256 with integers, `bool`, enums, strings or objects of the assembly",
            "int[] M(int a) { Spec.Ensures((int[] r) => r.Length == 256 && r[0] == a); var x = new int[256]; x[0] = a; return x; }",
            "bool[] M(bool a) { Spec.Ensures((bool[] r) => r[0] == a); return new[] { a }; }",
            "E[] M(E a) { Spec.Ensures((E[] r) => r[0] == a); return new[] { a }; } public enum E { A, B }",
            "string[] M(string a) { Spec.Ensures((string[] r) => r[0] == a); return new[] { a }; }",
            "Leaf[] M(Leaf a) { Spec.Ensures((Leaf[] r) => r[0] == a); return new[] { a }; } public sealed class Leaf {}");
        Works("stores at constant indices", "int[] M(int a) { Spec.Ensures((int[] r) => r[1] == a); var x = new int[2]; x[1] = a; return x; }");
        Works("`[]` and `Array.Empty<T>()`",
            "int[] M(int a) { Spec.Ensures((int[] r) => r.Length == 0); return []; }",
            "int[] M(int a) { Spec.Ensures((int[] r) => r.Length == 0); return Array.Empty<int>(); }");
        Works("arrays as parameter, result and in fields, there not of `short`, `sbyte` or `char`",
            "int[] M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int[] r) => r.Length == a.Length); return a; }",
            "int M(C a) { Spec.Requires(a != null && a.X != null); Spec.Ensures((int r) => r == a.X.Length); return a.X.Length; } public int[] X;");
        Works("`r.Length` and `r[0]` with constant indices, in the method and in clauses",
            "int M(int[] r) { Spec.Requires(r != null && r.Length > 0); Spec.Ensures((int x) => x == r[0]); return r.Length >= 1 ? r[0] : 0; }");
        Works("`Count` and `list[0]` with constant indices of a `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>` (this one has only `Count`) of `int`, `long`, enums over them, strings, or classes, structs or tuples of the same assembly, as parameter, result or field, in the method and in clauses (as a result only with sealed classes)",
            "int M(List<int> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((int r) => r == a[0]); return a.Count > 0 ? a[0] : 0; }",
            "long M(IReadOnlyList<long> a) { Spec.Requires(a != null && a.Count > 1); Spec.Ensures((long r) => r == a[1]); return a[1]; }",
            "string M(IReadOnlyList<string> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((string r) => r == a[0]); return a[0]; }",
            "E M(List<E> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((E r) => r == a[0]); return a[0]; } public enum E { A, B }",
            "readonly List<Leaf> x = []; [Verify] public int M() { Spec.Requires(x != null && x.Count > 0 && x[0] != null); Spec.Ensures((int r) => r == x[0].N); return x[0].N; } public sealed class Leaf { public int N; }",
            "int M(List<(int N, string? S)> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((int r) => r == a[0].N); return a[0].N; }",
            "readonly List<(int N, bool B)> x = []; [Verify] public int M() { Spec.Requires(x != null && x.Count > 0); Spec.Ensures((int r) => r == x[0].N); return x[0].N; }",
            "int M(List<Open> a) { Spec.Requires(a != null && a.Count > 0 && a[0] != null); Spec.Ensures((int r) => r == a[0].N); return a[0].N; } public class Open { public int N; }",
            "int M(List<Cost> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((int r) => r == a[0].N); return a[0].N; } public readonly struct Cost(int n) { public readonly int N = n; }",
            "int M(IReadOnlyCollection<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count); return a.Count; }",
            // issue 570
            "List<int> M(List<int> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((List<int> r) => r == a && r.Count == a.Count && r[0] == a[0]); return a; }",
            "List<Cost> M(List<Cost> a) { Spec.Requires(a != null); Spec.Ensures((List<Cost> r) => (r != null) == a.All(x => x.N > 0) && (r == null || r.All(x => x.N > 0))); return a.All(x => x.N > 0) ? a : null; } public readonly struct Cost(int n) { public readonly int N = n; }", // issue 571
            "IReadOnlyList<int> M(int a) { Spec.Ensures((IReadOnlyList<int> r) => r.Count == 2 && r[0] == a); return new[] { a, 7 }; }");
        // issue 571
        Works("an `IEnumerable<T>` of what a `List<T>` can hold, as a parameter, to ask it with `Any` and `All`, also more than once",
            "bool M(IEnumerable<int> a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == (a.All(x => x > 0) && a.Any(x => x > 5))); return a.All(x => x > 0) && a.Any(x => x > 5); }");
        Works("an `ImmutableArray<T>` of what an array or a `List<T>` can hold, as parameter or field: `Length`, `IsEmpty`, `IsDefault`, `IsDefaultOrEmpty`, `==` of two of them, `xs[0]` unless the entries are strings, structs or tuples, and `Any` and `All`. The one of `default` has no array: `Length` and `xs[0]` throw `NullReferenceException`, so write `Spec.Requires(!xs.IsDefault)`",
            "int M(ImmutableArray<int> xs) { Spec.Requires(!xs.IsDefaultOrEmpty); Spec.Ensures((int r) => r == (xs.Length > 1 ? xs[1] : xs[0])); return xs.Length > 1 ? xs[1] : xs[0]; }",
            "int M(ImmutableArray<string> xs) { Spec.Throws<NullReferenceException>(xs.IsDefault); Spec.Ensures((int r) => r == xs.Length); return xs.Length; }",
            "public ImmutableArray<Open> X; [Verify] public bool M() { Spec.Requires(!X.IsDefault); Spec.Ensures((bool r) => r == X.IsEmpty); return X.IsEmpty; } public class Open {}",
            "bool M(ImmutableArray<long> a, ImmutableArray<long> b) { Spec.Requires(a.IsDefault && !b.IsDefault); Spec.Ensures((bool r) => !r); return a == b; }",
            "bool M(ImmutableArray<(int A, int B)> xs) { Spec.Requires(!xs.IsDefault); Spec.Ensures((bool r) => r == xs.Any(x => x.A > x.B)); return xs.Any(x => x.A > x.B); }");
        Works("`Spec.Throws` for a null array or list and for an index outside when an entry is read (`IndexOutOfRangeException` for an array, `ArgumentOutOfRangeException` for a `List<T>`)",
            "int M(int a) { Spec.Throws<IndexOutOfRangeException>(true); var x = new int[1]; return x[1]; }",
            "int M(int a) { Spec.Throws<NullReferenceException>(true); int[] x = null!; return x[0]; }",
            "int M(List<int> a) { Spec.Throws<NullReferenceException>(a == null); Spec.Throws<ArgumentOutOfRangeException>(a != null && a.Count < 1); Spec.Ensures((int r) => r == a[0]); return a[0]; }");
        Works("two array or two `List<T>` parameters, only to compare them with `Spec.SameValues` or `Spec.SameValuesInAnyOrder`: with an index, or with `Enumerable.SequenceEqual(a, b, comparer)` and a comparer made by `EqualityComparer<T>.Create`",
            "bool M(int[] a, int[] b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == Spec.SameValues(a,b)); return Enumerable.SequenceEqual(a,b,EqualityComparer<int>.Create(Same)); } static bool Same(int a,int b) => a == b;",
            "bool M(List<int> a, List<int> b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == Spec.SameValuesInAnyOrder(a,b)); if(a.Count != b.Count) return false; for(int i=0;i<a.Count;i++) if(Count(a,a[i]) != Count(b,a[i])) return false; return true; } static int Count(List<int> xs,int x) { int n=0; for(int i=0;i<xs.Count;i++) if(xs[i]==x) n++; return n; }");

        Open("a new array of any other length",
            "int M(int n) { Spec.Requires(n >= 0 && n < 300); Spec.Ensures((int r) => r == n); return new int[n].Length; }",
            "int M(int n) { Spec.Ensures((int r) => r == 257); return new int[257].Length; }");
        Open("three or more constants in one array initializer (assign them one by one)",
            "int M(int a) { Spec.Ensures((int r) => r == 3); int[] x = { 1, 2, 3 }; return x[2]; }");
        Open("`x[i]++`", "int M(int a) { Spec.Ensures((int r) => r == a + 1); var x = new[] {a}; x[0]++; return x[0]; }");
        Open("storing into an array of the caller", "int M(int[] x) { Spec.Requires(x != null && x.Length > 0); Spec.Ensures((int r) => r == 1); x[0] = 1; return x[0]; }");
        // issue 580
        Works("in the method an entry at any position (`xs[i]`, `list[i]`), if it follows from `Spec.Requires`, the code before it or `Spec.Invariant` that the position is inside",
            "int M(int[] x, int i) { Spec.Requires(x != null && i >= 0 && i < x.Length); Spec.Ensures((int r) => r >= 0); return x[i] & 1; }",
            "int M(List<long> x, int i) { Spec.Requires(x != null); Spec.Ensures((int r) => r >= 0); if (i < 0 || i >= x.Count) return 0; return x[i] > 0 ? 1 : 0; }",
            "int M(List<string> x, string s) { Spec.Requires(x != null); Spec.Ensures((int r) => r >= -1 && r < x.Count); for(int i=x.Count-1;i>=0;i--) { Spec.Invariant(() => i >= -1 && i < x.Count); Spec.Decreases(() => i + 1L); if(x[i]==s) return i; } return -1; }");
        Open("storing at a variable index", "int M(int a, int i) { Spec.Requires(i >= 0 && i < 2); Spec.Ensures((int r) => r == a); var x = new int[2]; x[i] = a; return x[i]; }");
        Works("in a clause also an entry of `int`, `long`, `bool`, an enum or a class at an `int` that is a parameter, a field, the result or a variable at a loop (`r == -1 \\|\\| xs[r] == k`, `lines[r].Units`, `lines[r] == null`), false if the index is outside",
            "int M(int[] x, int i) { Spec.Requires(x != null && i >= 0 && i < x.Length && x[i] > 0); Spec.Ensures((int r) => r == x[i] && r > 0); return x[i]; }",
            "bool M(bool[] x, C c) { Spec.Requires(x != null && c != null && c.N >= 0 && c.N < x.Length); Spec.Ensures((bool r) => r == x[c.N]); return x[c.N]; } public int N;",
            "E M(List<E> x, int i) { Spec.Requires(x != null && i >= 0 && i < x.Count); Spec.Ensures((E r) => r == x[i]); return x[i]; } public enum E { A, B }",
            "long M(IReadOnlyList<long> x, int i) { Spec.Requires(x != null && i >= 0 && i < x.Count); Spec.Ensures((long r) => r == x[i]); return x[i]; }",
            "int M(List<Line> lines, int i) { Spec.Requires(lines != null && i >= 0 && i < lines.Count); Spec.Ensures((int r) => lines[i] == null ? r == 0 : r == lines[i].Units); return lines[i] == null ? 0 : lines[i].Units; } public sealed class Line { public int Units; }",
            "int M(int[] x) { Spec.Requires(x != null && x.Length > 0); Spec.Ensures((int r) => r >= 0 && r < x.Length && x[r] >= x[0]); int b=0; for(int i=1;i<x.Length;i++) { Spec.Invariant(() => i >= 0 && i <= x.Length && b >= 0 && b < x.Length && x[b] >= x[0]); Spec.Decreases(() => (long)x.Length - i); if(x[i]>x[b]) b=i; } return b; }");
        Rejected("a clause with an entry at a calculated index (`xs[r + 1]`, `xs[xs[k]]`, `xs[^1]`)",
            [.. new[] { "r + 1", "x[i]", "^1" }.Select(at => $"int M(int[] x, int i) {{ Spec.Requires(x != null); Spec.Ensures((int r) => x[{at}] == r); return i; }}")]);
        Open("that `xs[i]` and `xs[j]` are the same because `i == j`, in a method without `Spec.Invariant`", "bool M(int[] x, int i, int j) { Spec.Requires(x != null && i >= 0 && i < x.Length && i == j); Spec.Ensures((bool r) => r); return x[i] == x[j]; }");
        foreach (var op in new[] { "==", "!=", ">" })
        {
            Open("`xs.Length == 0`, `!= 0` or `> 0` in the method (write `xs.Length < 1` or `xs.Length >= 1`; in clauses all work)",
                $"bool M(int[] xs) {{ Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (xs.Length {op} 0)); return xs.Length {op} 0; }}");
        }

        Open("`Spec.Throws` for a store outside an array or for an index outside an `IReadOnlyList<T>` (state the length in `Spec.Requires`)",
            "int M(int a) { Spec.Throws<IndexOutOfRangeException>(true); var x = new int[1]; x[1] = a; return 1; }",
            "int M(IReadOnlyList<int> a) { Spec.Requires(a != null); Spec.Throws<ArgumentOutOfRangeException>(a.Count < 1); Spec.Ensures((int r) => r == a[0]); return a[0]; }");
        Alone(false, "`IReadOnlyList<T>`, `IReadOnlyCollection<T>` and `IEnumerable<T>` in an assembly with a class that implements the same one, for `IEnumerable<T>` also with a method that uses `yield`",
            "int M(IReadOnlyCollection<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count); return a.Count; } " + Implements("IReadOnlyCollection<int>", "public int Count => 1; public IEnumerator<int> GetEnumerator() => null!;"));
        Alone(false, "`IReadOnlyList<T>`, `IReadOnlyCollection<T>` and `IEnumerable<T>` in an assembly with a class that implements the same one, for `IEnumerable<T>` also with a method that uses `yield`",
            "bool M(IEnumerable<int> a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.All(x => x > 0)); return a.All(x => x > 0); } public static IEnumerable<int> Two() { yield return 2; }");
        Rejected("an `IEnumerable<T>` in a field, and one or an `ImmutableArray<T>` as a result",
            "bool M(C c) { Spec.Requires(c != null); Spec.Ensures((bool r) => r == c.X.All(x => x > 0)); return true; } public IEnumerable<int> X = [];",
            "IEnumerable<int> M(int a) { Spec.Ensures((IEnumerable<int> r) => r != null); return new[] { a }; }", "ImmutableArray<int> M(int a) { Spec.Ensures((ImmutableArray<int> r) => !r.IsDefault); return [a]; }");
        Open("making an `ImmutableArray<T>`", "int M(int a) { Spec.Ensures((int r) => r == 1); ImmutableArray<int> x = [a]; return x.Length; }", "int M(int a) { Spec.Ensures((int r) => r == 1); return ImmutableArray.Create(a).Length; }");
        Rejected("an array of structs, of tuples or of a class that is not `sealed` (take a `List<T>`)", "bool M(Cost[] a) { Spec.Ensures((bool r) => r); return true; } public struct Cost { public int N; }",
            "bool M((int, int)[] a) { Spec.Ensures((bool r) => r); return true; }", "bool M(Open[] a) { Spec.Ensures((bool r) => r); return true; } public class Open {}");
        Open("`a.SequenceEqual(b, …)` on two arrays (C# takes a method for spans; write `Enumerable.SequenceEqual`)",
            "bool M(int[] a, int[] b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == Spec.SameValues(a,b)); return a.SequenceEqual(b, EqualityComparer<int>.Create(Same)); } static bool Same(int a,int b) => a==b;");
        Open("`SequenceEqual` on a new array", "bool M(int a) { Spec.Ensures((bool r) => r); return Enumerable.SequenceEqual(new[]{a},new[]{a},EqualityComparer<int>.Create(Same)); } static bool Same(int a,int b) => a==b;");
        Open("handing a `string[]` on as another type where the program also reads entries of an array of objects",
            "bool M(string[] a, Leaf[] b) { Spec.Requires(a != null && b != null && b.Length > 0); Spec.Ensures((bool r) => !r || a.Length > 0); return Any(a) && b[0] != null; } static bool Any(object[] x) => x.Length >= 1; public sealed class Leaf {}");
        Open("everything else about arrays, `List<T>` and the rest of LINQ, also making a list with `new List<T>()` (return an array as `IReadOnlyList<T>`, or use `ToList()` as below), changing a list and `foreach` without an invariant",
            "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Length); Array.Reverse(a); return a.Length; }",
            "int M(List<int> a) { Spec.Requires(a != null && a.Count < 9); Spec.Ensures((int r) => r >= 0); a.Add(1); return a.Count; }",
            "List<int> M(int a) { Spec.Ensures((List<int> r) => r.Count == 1); return new List<int> { a }; }",
            "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); return a.Where(x => x > 0).Count(); }",
            "int M(List<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); int n=0; foreach(int x in a) n++; return n; }");

        row = "`Any` and `All`";
        const string Lines = "public enum E { A, B } public sealed class Line { public int Units; public string? Name; }";
        static string Of(string type, string source, string condition, string code = "") => $"bool M({type} lines) {{ Spec.Requires(lines != null); Spec.Ensures((bool r) => r == lines.{source}({condition})); return lines.{source}({(code == "" ? condition : code)}); }} ";
        Works("with a condition over an array, a `List<T>`, an `IEnumerable<T>` or an `ImmutableArray<T>` of `int`, `long`, enums over them or a class, struct or tuple of the assembly (in an array only a sealed class), in the method and in clauses: `Spec.Ensures((bool r) => r == lines.All(l => l != null && l.Units > 0))`",
            Of("Line[]", "All", "l => l != null && l.Units > 0") + Lines, Of("List<Line>", "Any", "l => l != null && l.Units > 0") + Lines,
            Of("int[]", "Any", "x => x > 3"), Of("List<long>", "All", "x => x > 3"), Of("List<E>", "All", "x => x == E.B") + Lines,
            Of("IEnumerable<Open>", "Any", "l => l != null && l.Units > 0") + Lines + " public class Open { public int Units; }", Of("List<Cost>", "All", "x => x.N > 0") + "public readonly struct Cost(int n) { public readonly int N = n; }",
            "bool M(ImmutableArray<Line> a) { Spec.Requires(!a.IsDefault); Spec.Ensures((bool r) => r == a.All(l => l != null && l.Units > 0)); return a.All(l => l != null && l.Units > 0); }" + Lines);
        // issue 571
        Works("An entry that is a struct or a tuple is never null, so the condition does not ask", "bool M(List<(int Count, string? Problem)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.Count > 0)); for (var i = 0; i < xs.Count; i++) { if (xs[i].Count <= 0) return false; } return true; }", Of("IEnumerable<(int A, int B)>", "All", "x => x.A > x.B"));
        Works("A clause can ask strings as well, with a loop in the method: `r == names.Any(x => x == name)`",
            "bool M(IReadOnlyList<string> names, string name) { Spec.Requires(names != null); Spec.Ensures((bool r) => r == names.Any(x => x == name)); for (var i = 0; i < names.Count; i++) { if (names[i] == name) return true; } return false; }");
        const string Two = "bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == (a.Any(x => x > 3) && a.All(x => x < 9))); return a.Any(x => x > 3) && a.All(x => x < 9); }";
        Works("In a clause the source is a parameter or the result, and the condition is a lambda with one expression about its entry that asks for null before it reads a field", Of("Line[]", "Any", "l => l != null && l.Units > 0") + Lines);
        Works("Require that the source is not null", Of("int[]", "All", "x => x > 3"));
        // issue 567
        Works("The condition may read parameters, fields of objects that are not null and the result, and a rule may have several: `r == (lines.All(l => l != null && l.Units <= most) && lines.All(l => l != null && l.Cents >= 0))`", Two,
            "bool M(Line[] lines, int most) { Spec.Requires(lines != null); Spec.Ensures((bool r) => r == (lines.All(l => l != null && l.Units <= most) && lines.All(l => l != null && l.Cents >= 0))); return lines.All(l => l != null && l.Units <= most) && lines.All(l => l != null && l.Cents >= 0); } public sealed class Line { public int Units; public long Cents; }",
            "bool M(int[] a, int[] b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == (a.Any(x => x > 3) && Spec.SameValues(a, b))); return a.Any(x => x > 3) && Enumerable.SequenceEqual(a, b, EqualityComparer<int>.Create((x, y) => x == y)); }",
            "bool M(int[] a, int b) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.Any(x => x > b)); return a.Any(x => x > b); }",
            "int f; [Verify] public bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.Any(x => x > f)); return a.Any(x => x > f); }",
            "bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => a.All(x => r)); return true; }",
            "int M(int[] a, int k) { Spec.Requires(a != null && k < 9 && a.All(x => x <= k)); Spec.Ensures((int r) => a.All(x => x < r)); return k + 1; }");
        Works("A loop that looks at each entry and returns at the first that decides", "bool M(int[] a, int k) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.All(x => x < k)); foreach (var x in a) { if (x >= k) return false; } return true; }");
        // issue 580
        Works("In a clause `xs.Take(n).All(…)` and `xs.Take(n).Any(…)` speak about the first `n` entries, where `n` is an `int` that is a parameter, a field, the result, a variable at a loop or what a `foreach` has gone through",
            "int M(List<int> a, int k) { Spec.Requires(a != null); Spec.Ensures((int r) => a.Take(r).All(x => x != k) && (r == -1 || a[r] == k)); int at=0; foreach(int x in a) { Spec.Invariant((int passed) => at == passed && a.Take(passed).All(y => y != k)); if(x==k) return at; at++; } return -1; }",
            "bool M(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((bool r) => !r || xs.Take(k).All(x => x == 7)); return k <= 0 || (k == 1 && xs.Length >= 1 && xs[0] == 7); }",
            "int M(List<int> xs, int k) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0 && !xs.Take(r).Any(x => x == k)); for(int i=0;i<xs.Count;i++) { Spec.Invariant(() => i >= 0 && i <= xs.Count && !xs.Take(i).Any(x => x == k)); Spec.Decreases(() => (long)xs.Count - i); if(xs[i]==k) return i; } return xs.Count; }");
        Works("with `Spec.Invariant` a loop can find the first entry or the largest one, see below",
            "int M(List<int> xs) { Spec.Requires(xs != null && xs.Count > 0); Spec.Ensures((int r) => xs.All(x => x <= r) && xs.Any(x => x == r)); int best=xs[0]; for(int i=1;i<xs.Count;i++) { Spec.Invariant(() => i >= 0 && i <= xs.Count && xs.Take(i).All(x => x <= best) && xs.Take(i).Any(x => x == best)); Spec.Decreases(() => (long)xs.Count - i); if(xs[i]>best) best=xs[i]; } return best; }");
        // issue 579
        Works("A loop over a list of tuples as well: `r == xs.All(x => x.Count > 0)`, without asking for null, also `foreach (var (count, problem) in xs)` with `Spec.Invariant`",
            "bool M(List<(int Count, string? Problem)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.Count > 0)); foreach (var (count, problem) in xs) { Spec.Invariant((int passed) => xs.Take(passed).All(x => x.Count > 0)); if (count <= 0) return false; } return true; }",
            "bool M(List<(int Count, string? Problem)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.All(x => x.Count > 0)); for (var i = 0; i < xs.Count; i++) { if (xs[i].Count <= 0) return false; } return true; }");
        Works("What the method asks has to stand in the rule too; what follows from it can stand beside it: `r == xs.All(x => x <= k) && (!r || xs.All(x => x < k + 1))`",
            "bool M(int[] xs, int k) { Spec.Requires(xs != null && k < 9); Spec.Ensures((bool r) => r == xs.All(x => x <= k) && (!r || xs.All(x => x < k + 1))); return xs.All(x => x <= k); }");
        // issue 570
        Works("About a returned list: `Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0))` for `return xs.All(x => x > 0) ? xs : null;`, or for a new array with such entries",
            "List<int> M(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((List<int> r) => r == null || r.All(x => x > 0)); return xs.All(x => x > 0) ? xs : null; }",
            "IReadOnlyList<int> M(int a) { Spec.Requires(a > 0); Spec.Ensures((IReadOnlyList<int> r) => r.All(x => x > 0)); return new[] { a, 7 }; }");
        Open("a condition for the entries of a returned list that comes from a field (`r.All(x => x > 0)` for `return Numbers;`)",
            "List<int> Numbers; [Verify] public List<int> M() { Spec.Requires(Numbers != null && Numbers.Count == 1 && Numbers[0] > 0); Spec.Ensures((List<int> r) => r.All(x => x > 0)); return Numbers; }");
        Open("a condition that the method asks and no clause says, only a weaker one (`!r || xs.All(x => x < k + 1)` alone)",
            "bool M(int[] xs, int k) { Spec.Requires(xs != null && k < 9); Spec.Ensures((bool r) => !r || xs.All(x => x < k + 1)); return xs.All(x => x <= k); }");
        Open("a condition of the method over structs or tuples if no clause has one over the same list (`r == null || r.All(x => x.N > 0)` alone; write `(r != null) == xs.All(x => x.N > 0)` beside it)",
            "List<Cost> M(List<Cost> a) { Spec.Requires(a != null); Spec.Ensures((List<Cost> r) => r == null || r.All(x => x.N > 0)); return a.All(x => x.N > 0) ? a : null; } public readonly struct Cost(int n) { public readonly int N = n; }"); // issue 571
        const string Limits = " public sealed class Limits { public int Max; }";
        Rejected("a condition inside of another one, or one that reads something for some entries only that may be null (`x > 9 && x > limits.Max` without `limits != null` in `Spec.Requires`)",
            "bool M(int[] a, int[] b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == a.All(x => b.All(y => y < x))); return false; }",
            "bool M(int[] a, Limits limits) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.Any(x => x > 9 && x > limits.Max)); return a.Any(x => x > 9 && x > limits.Max); }" + Limits);
        Open("a method that changes an object next to such a clause", "int seen; [Verify] public bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.All(x => x > 3) && seen == 1); seen = 1; return a.All(x => x > 3); }");
        Open("the largest entry found by a loop without `Spec.Invariant`",
            "int M(int[] xs) { Spec.Requires(xs != null && xs.Length > 0); Spec.Ensures((int r) => xs.All(x => x <= r)); var m = xs[0]; for (var i = 1; i < xs.Length; i++) { if (xs[i] > m) m = xs[i]; } return m; }");
        Open("`Spec.Throws` next to it without `Spec.Invariant`",
            "bool M(int[] a, int b) { Spec.Requires(a != null); Spec.Throws<ArgumentException>(b < 0); Spec.Ensures((bool r) => r == a.Any(x => x > 3)); if (b < 0) throw new ArgumentException(); return a.Any(x => x > 3); }");
        // issue 580
        Rejected("`Take(n + 1)` and `Take(3)` in a clause", [.. new[] { "n + 1", "3" }.Select(n => $"bool M(int[] a, int n) {{ Spec.Requires(a != null); Spec.Ensures((bool r) => !r || a.Take({n}).All(x => x > 3)); return false; }}")]);
        Open("a method that calls `All`, `Any`, `Count` or `First` itself next to `Take` or `xs[r]` in a clause, or next to `Spec.Invariant`, also inside of the loop",
            "int M(int[] a, int k) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0 && a.Take(k).Count(x => x > 3) >= 0); return a.Count(x => x > 3); }",
            "int M(int[] a, int k) { Spec.Requires(a != null && k >= 0 && k < a.Length && a[k] > 3); Spec.Ensures((int r) => r > 3 || a[k] < 0); return a.FirstOrDefault(x => x > 3); }",
            "int M(List<int> a, int b) { Spec.Requires(a != null && b < 9); Spec.Ensures((int r) => r >= 0); int n = 0; for (int i = 0; i < b; i++) { Spec.Invariant(() => i >= 0 && n >= 0); Spec.Decreases(() => 9 - i); n = a.Count(x => x > 3); } return n; }",
            "bool M(int[] a, int k) { Spec.Requires(a != null); Spec.Ensures((bool r) => !r || a.Take(k).All(x => x > 3)); return a.All(x => x > 3); }",
            "bool M(int[] a, int b) { Spec.Requires(a != null && b < 9); Spec.Ensures((bool r) => r == a.Any(x => x > 3)); int i = 0; while (i < b) { Spec.Invariant(() => i <= 9); Spec.Decreases(() => 9 - i); i++; } return a.Any(x => x > 3); }");
        Open("`Spec.SameValues` next to `Spec.Invariant`",
            "bool M(int[] a, int[] b, int n) { Spec.Requires(a != null && b != null && n < 9); Spec.Ensures((bool r) => r == Spec.SameValues(a, b)); int i = 0; while (i < n) { Spec.Invariant(() => i <= 9); Spec.Decreases(() => 9 - i); i++; } return Enumerable.SequenceEqual(a, b, EqualityComparer<int>.Create((x, y) => x == y)); }");
        Open("strings as entries in the condition of the method (write a loop)", Of("string[]", "Any", "x => x == \"a\""));
        Open("a string literal in the condition of the method (`l.Name == \"big\"`)", Of("Line[]", "Any", "l => l != null && l.Name == \"big\"") + Lines);
        Open("`Sum`", "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= int.MinValue); return a.Sum(); }");

        row = "`Count` and `First`"; // issue 568
        static string Gives(string call, string ensures, string requires = "xs != null", string type = "int[]") => $"int M({type} xs) {{ Spec.Requires({requires}); Spec.Ensures((int r) => {ensures}); return {call}; }} ";
        Works("over an array, a `List<T>` or an `IEnumerable<T>` of the same entries: `xs.Any()` and `xs.Count()`, in the method and in clauses",
            "bool M(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r == xs.Any()); return xs.Any(); }", Gives("xs.Count()", "r == xs.Count()"), Gives("xs.Count(x => x > 0)", "r == xs.Count(x => x > 0)", type: "IEnumerable<int>"));
        Works("`Count` with a condition in both: `Spec.Ensures((int r) => r == lines.Count(l => l != null && l.Units > 0))`",
            "int M(List<Line> lines) { Spec.Requires(lines != null); Spec.Ensures((int r) => r == lines.Count(l => l != null && l.Units > 0)); return lines.Count(l => l != null && l.Units > 0); } " + Lines);
        Works("`r <= xs.Length` and `(r == xs.Length) == xs.All(x => x > 0)` are proven beside it", Gives("xs.Count(x => x > 0)", "r <= xs.Length && (r == xs.Length) == xs.All(x => x > 0)"));
        Works("In a clause `xs.Take(n).Count(…)` counts among the first `n` entries", Gives("0", "xs.Take(r).Count(x => x > 0) == 0"));
        Works("with `Spec.Invariant` a loop that counts is proven against `Count`, see below",
            "int M(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); var n = 0; for (var i = 0; i < xs.Length; i++) { Spec.Invariant(() => 0 <= i && i <= xs.Length && n == xs.Take(i).Count(x => x > 0)); Spec.Decreases(() => (long)xs.Length - i); if (xs[i] > 0) n++; } return n; }",
            "int M(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); var n = 0; foreach (var x in xs) { Spec.Invariant((int passed) => n == xs.Take(passed).Count(y => y > 0)); if (x > 0) n++; } return n; }");
        Works("`First` and `FirstOrDefault` with a condition in the method only. Say in the rule what holds for the entry, and for `FirstOrDefault` when there is none: `xs.Any(x => x > 0) ? r > 0 : r == 0`",
            Gives("xs.FirstOrDefault(x => x > 0)", "xs.Any(x => x > 0) ? r > 0 : r == 0"));
        Works("`First` without a match throws `InvalidOperationException`, so require a match: `Spec.Requires(xs != null && xs.Any(x => x > 0))`", Gives("xs.First(x => x > 0)", "r > 0", "xs != null && xs.Any(x => x > 0)"));
        Open("that the entry is the first one", Gives("xs.FirstOrDefault(x => x > 0)", "xs[0] <= 0 || r == xs[0]", "xs != null && xs.Length > 0"));
        Rejected("`First` or `FirstOrDefault` in a clause", Gives("xs.First(x => x > 0)", "r == xs.First(x => x > 0)"), Gives("xs.FirstOrDefault(x => x > 0)", "r == xs.FirstOrDefault(x => x > 0)"));
        Open("`First()` and `FirstOrDefault()` without a condition, `FirstOrDefault` with a default of your own, `Last`, `Single`, `LongCount`",
            [.. new[] { "xs.First()", "xs.FirstOrDefault()", "xs.FirstOrDefault(x => x > 0, 1)", "xs.Last(x => x > 0)", "xs.Single(x => x > 0)", "(int)xs.LongCount(x => x > 0)" }.Select(call => Gives(call, "r >= int.MinValue", "xs != null && xs.Length > 0"))]);
        Open("entries that are structs or tuples in the method", "bool M(List<(int, int)> xs) { Spec.Requires(xs != null); Spec.Ensures((bool r) => r || !r); return xs.Count(x => x.Item1 > 0) > 0; }");
        Open("an `ImmutableArray<T>`", "int M(ImmutableArray<int> xs) { Spec.Requires(!xs.IsDefaultOrEmpty); Spec.Ensures((int r) => r >= int.MinValue); return xs.First(x => x > 0); }");
        Open("`First` behind `if (xs.Any(x => x > 0))` when no clause names `xs.Any(x => x > 0)`", Gives("xs.Any(x => x > 0) ? xs.First(x => x > 0) : 1", "r > 0"));
        Open("an array that the method itself makes", "int M(int a) { Spec.Ensures((int r) => r >= 1); return new[] { a, 5 }.Count(x => x > 0); }");
        Open("`Spec.Throws` next to it", "int M(int[] xs) { Spec.Requires(xs != null); Spec.Throws<InvalidOperationException>(!xs.Any(x => x > 0)); Spec.Ensures((int r) => r > 0); return xs.First(x => x > 0); }");
        Open("that one number is at most another one (`xs.Take(k).Count(…) <= xs.Count(…)`)", "int M(int[] xs, int k) { Spec.Requires(xs != null); Spec.Ensures((int r) => xs.Take(k).Count(x => x > 0) <= xs.Count(x => x > 0)); return k; }");
        Open("a loop that counts, against `Count` in the rule, without `Spec.Invariant`", "int M(int[] xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r == xs.Count(x => x > 0)); var n = 0; for (var i = 0; i < xs.Length; i++) { if (xs[i] > 0) n++; } return n; }");
        Open("`Count` with a condition about a returned list (`r.Count(x => x > 0)`)", "int[] M(int a) { Spec.Ensures((int[] r) => r.Count(x => x > 0) == 1); return new[] { 5, 0 }; }"); // issue 570

        row = "`Where` and `Select`"; // issue 569
        const string Unsealed = "public class Unsealed { public int N; }";
        static string Query(string result, string ensures, string body, string requires = "xs != null", string parameters = "int[] xs") => $"{result} M({parameters}) {{ Spec.Requires({requires}); Spec.Ensures(({result} r) => {ensures}); {body} }} ";
        Works("over arrays, lists and an `IEnumerable<T>` that is a parameter, with entries of `int`, `long`, enums over them or classes of the assembly, in the method only, one behind the other in any order, with `ToArray()` or `ToList()` at the end, or one of these two alone as a copy: `return lines.Where(l => l.Cents > 0).Select(l => l.Cents).ToList();`",
            Query("List<int>", "r.All(x => x > 1)", "return xs.Select(x => x < 9 ? x + 1 : 9).Where(x => x > 1).ToList();"),
            Query("E[]", "r.All(x => x == E.B)", "return xs.Where(x => x == E.B).ToArray();", parameters: "List<E> xs") + Lines,
            Query("List<int>", "r.Count == xs.Length", "return xs.ToList();"), Query("int[]", "r.All(x => x > 0)", "return xs.Where(x => x > 0).ToArray();", parameters: "IEnumerable<int> xs"),
            Query("int", "r >= 0", "return xs.Where(x => x != null).ToList().Count;", parameters: "List<Unsealed> xs") + Unsealed);
        Works("The query may stand in a local variable", Query("int[]", "r.All(x => x > 0)", "var q = xs.Where(x => x > 0); return q.ToArray();"));
        const string Paid = " public sealed class Paid { public long Cents; }";
        Works("Say in the rule how many come back and what holds for each: `r.Count == lines.Count(l => l != null && l.Cents > 0) && r.All(c => c > 0)`",
            Query("List<long>", "r.Count == lines.Count(l => l != null && l.Cents > 0) && r.All(c => c > 0)", "return lines.Where(l => l.Cents > 0).Select(l => l.Cents).ToList();", "lines != null && lines.All(l => l != null)", "List<Paid> lines") + Paid);
        Works("`Select` alone keeps the length: `r.Length == xs.Length`", Query("int[]", "r.Length == xs.Length", "return xs.Select(x => x > 0 ? 1 : 2).ToArray();"));
        Works("If a function may throw for an entry, exclude that for all entries: `Spec.Requires(lines != null && lines.All(l => l != null))`",
            Query("List<long>", "r.Count == lines.Count", "return lines.Select(l => l.Cents).ToList();", "lines != null && lines.All(l => l != null)", "List<Paid> lines") + Paid);
        Works("A condition that depends on a parameter goes inside: `r.All(x => all \\|\\| x > 0)`", Query("int[]", "r.All(x => all || x > 0)", "return xs.Where(x => all || x > 0).ToArray();", parameters: "int[] xs, bool all"));
        Open("what a certain entry is (`r[0] == xs[0]`)", Query("int[]", "r.Length < 1 || r[0] == xs[0]", "return xs.Select(x => x).ToArray();", "xs != null && xs.Length > 0"));
        Open("`r.Any(x => x > 0)` about such a result", Query("int[]", "r.Any(x => x > 0)", "return xs.Where(x => x > 0).ToArray();", "xs != null && xs.Any(x => x > 0)"));
        Open("`all \\|\\| r.All(x => x > 0)`", Query("int[]", "all || r.All(x => x > 0)", "return xs.Where(x => all || x > 0).ToArray();", parameters: "int[] xs, bool all"));
        Open("a query that is returned, stored in a field, assigned to a parameter, captured by a lambda, handed to a method or read by `foreach` (end it with `ToArray()`)",
            Query("int", "r >= 0", "kept = xs.Where(x => x > 0); return 1;") + "static IEnumerable<int> kept;", Query("int", "r >= 0", "xs = xs.Where(x => x > 0); return xs.ToArray().Length;", parameters: "IEnumerable<int> xs"),
            Query("int", "r >= 0", "var q = xs.Where(x => x > 0); Func<int> f = () => q.ToArray().Length; return f();"),
            Query("int", "r >= 0", "return H(xs.Where(x => x > 0));") + "static int H(IEnumerable<int> q) => q.ToArray().Length;",
            Query("int", "r >= 0", "var n = 0; foreach (var x in xs.Where(x => x > 0)) n = 1; return n;"));
        Open("`xs.Where(x => x > 0).Count()` and `Any`, `First` or `All` behind a query (write `xs.Count(x => x > 0)`)",
            [.. new[] { "Count() >= 0", "Any()", "First(x => x > 1) > 1", "All(x => x > 1)" }.Select(end => Query("bool", "r || !r", $"return xs.Where(x => x > 0).{end};"))]);
        Open("`Where` or `Select` with the index", Query("int", "r >= 0", "return xs.Where((x, i) => i > 0).ToArray().Length;"), Query("int", "r >= 0", "return xs.Select((x, i) => i).ToArray().Length;"));
        Open("entries or results that are strings, structs or tuples", Query("int", "r >= 0", "return xs.Where(x => x != null).ToArray().Length;", parameters: "string[] xs"), Query("int", "r >= 0", "return xs.Select(x => (x, x)).ToArray().Length;"));
        Open("an `ImmutableArray<T>`", Query("int", "r >= 0", "return xs.Where(x => x > 0).ToArray().Length;", "!xs.IsDefault", "System.Collections.Immutable.ImmutableArray<int> xs"));
        Open("`ToArray()` with entries of a class that is not `sealed` (use `ToList()`)", Query("int", "r >= 0", "return xs.Where(x => x != null).ToArray().Length;", parameters: "List<Unsealed> xs") + Unsealed);
        Open("`list.ToArray()` of a `List<T>` (write `Enumerable.ToArray(list)`)", Query("int", "r >= 0", "return xs.ToArray().Length;", parameters: "List<int> xs"));
        Open("`Spec.Throws` next to it", "int[] M(int[] xs) { Spec.Throws<ArgumentNullException>(xs == null); Spec.Ensures((int[] r) => r.All(x => x > 0)); return xs.Where(x => x > 0).ToArray(); }");
        Open("a source that the method itself makes", Query("int[]", "r.All(x => x > 0)", "return new[] { a, 5 }.Where(x => x > 0).ToArray();", "a > 0", "int a"));
        Open("a query ending in `ToArray` or `ToList` in a program that also goes through a list with `foreach`",
            "int M(List<int> xs) { Spec.Requires(xs != null); Spec.Ensures((int r) => r >= 0); var ys = xs.Where(x => x > 0).ToArray(); foreach (var x in xs) { Spec.Invariant((int passed) => passed >= 0); if (x < 0) return 0; } return ys.Length; }");

        row = "Sets and dictionaries";
        static string Asks(string type, string key, string question) => $"bool M({type} set, {key} key) {{ Spec.Requires(set != null{(key == "string" ? " && key != null" : "")}); Spec.Ensures((bool r) => r == set.{question}(key)); return set.{question}(key); }}";
        Works("asking for a key, in the method and in clauses: `Contains` of a `HashSet<T>`, `IReadOnlySet<T>` or `List<T>`",
            Asks("HashSet<int>", "int", "Contains"), Asks("IReadOnlySet<string>", "string", "Contains"), Asks("List<long>", "long", "Contains"));
        Works("`ContainsKey` and `map[key]` of a `Dictionary<K, V>` or `IReadOnlyDictionary<K, V>`, and `TryGetValue` and `GetValueOrDefault` in the method only (in a clause write `map.ContainsKey(k) ? r == map[k] : r == -1`)",
            "int M(Dictionary<int, int> map, int k) { Spec.Requires(map != null && map.ContainsKey(k)); Spec.Ensures((int r) => r == map[k]); return map[k]; }",
            "int M(IReadOnlyDictionary<string, int> map, string k) { Spec.Requires(map != null && k != null); Spec.Ensures((int r) => map.ContainsKey(k) ? r == map[k] : r == -1); return map.TryGetValue(k, out var found) ? found : -1; }",
            "int M(IReadOnlyDictionary<string, int> map, string k) { Spec.Requires(map != null && k != null); Spec.Ensures((int r) => map.ContainsKey(k) ? r == map[k] : r == -1); return map.GetValueOrDefault(k, -1); }");
        Works("As parameter or field", "readonly HashSet<int> set = []; [Verify] public bool M(int key) { Spec.Requires(set != null); Spec.Ensures((bool r) => r == set.Contains(key)); return set.Contains(key); }");
        Works("Keys are integers, `bool`, `char`, enums or strings, values `int`, `long` or enums over them (with other values only `ContainsKey`)",
            Asks("HashSet<bool>", "bool", "Contains"), Asks("HashSet<byte>", "byte", "Contains"), Asks("HashSet<E>", "E", "Contains") + " public enum E { A, B }", Asks("Dictionary<long, string>", "long", "ContainsKey"),
            "bool M(HashSet<char> set, string s) { Spec.Requires(set != null && s != null && s.Length > 0); Spec.Ensures((bool r) => !r || s.Length > 0); return s.Length > 0 && set.Contains(s[0]); }",
            "long M(Dictionary<int, long> map, int k) { Spec.Requires(map != null && map.ContainsKey(k)); Spec.Ensures((long r) => r == map[k]); return map[k]; }",
            "E M(Dictionary<int, E> map, int k) { Spec.Requires(map != null && map.ContainsKey(k)); Spec.Ensures((E r) => r == map[k]); return map[k]; } public enum E { A, B }");
        Works("Require that the collection, and a string key, is not null", Asks("HashSet<string>", "string", "Contains"));
        static string Changes(string change) => $"int M(Dictionary<int, int> map, HashSet<int> set, int key) {{ Spec.Requires(map != null && set != null); Spec.Ensures((int r) => r >= 0); {change} return 1; }}";
        Open("`Add`", Changes("set.Add(key);"), Changes("map.Add(key, 1);"));
        Open("`Remove`", Changes("set.Remove(key);"));
        Open("`map[key] = value`", Changes("map[key] = 2;"));
        Open("`Count` of a set or dictionary", Changes("if (set.Count < 0) return -1;"), Changes("if (map.Count < 0) return -1;"));
        Open("`foreach`", Changes("foreach (var x in set) key++;"));
        Rejected("`ISet<T>`", "bool M(ISet<int> set, int key) { Spec.Requires(set != null); Spec.Ensures((bool r) => r || !r); return set.Contains(key); }");
        Rejected("`IDictionary<K, V>`", "bool M(IDictionary<int, int> map, int key) { Spec.Requires(map != null); Spec.Ensures((bool r) => r || !r); return map.ContainsKey(key); }");
        Rejected("sorted, frozen and immutable collections",
            "bool M(SortedSet<int> set, int key) { Spec.Requires(set != null); Spec.Ensures((bool r) => r || !r); return set.Contains(key); }",
            "bool M(System.Collections.Frozen.FrozenSet<int> set, int key) { Spec.Requires(set != null); Spec.Ensures((bool r) => r || !r); return set.Contains(key); }",
            "bool M(System.Collections.Immutable.ImmutableHashSet<int> set, int key) { Spec.Requires(set != null); Spec.Ensures((bool r) => r || !r); return set.Contains(key); }");
        Rejected("in a clause a computed key (`a + 1`) or one of the type `uint` or `ulong`",
            "bool M(HashSet<int> set, int a) { Spec.Requires(set != null && a < 9); Spec.Ensures((bool r) => r == set.Contains(a + 1)); return set.Contains(a + 1); }",
            Asks("HashSet<uint>", "uint", "Contains"), Asks("HashSet<ulong>", "ulong", "Contains"));
        Alone(true, "the two interfaces in an assembly with a class that implements them",
            Asks("IReadOnlySet<int>", "int", "Contains") + " " + Implements("IReadOnlySet<int>", "public int Count => 1; public IEnumerator<int> GetEnumerator() => null!; public bool Contains(int a) => a > 0; public bool IsProperSubsetOf(IEnumerable<int> o) => false; public bool IsProperSupersetOf(IEnumerable<int> o) => false; public bool IsSubsetOf(IEnumerable<int> o) => false; public bool IsSupersetOf(IEnumerable<int> o) => false; public bool Overlaps(IEnumerable<int> o) => false; public bool SetEquals(IEnumerable<int> o) => false;"));
        Open("that a list contains its own `list[0]`", "bool M(List<int> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((bool r) => r); return a.Contains(a[0]); }");
        Rejected("`Spec.Throws<KeyNotFoundException>` (require `map.ContainsKey(key)`)", "int M(Dictionary<int, int> map, int k) { Spec.Requires(map != null); Spec.Throws<KeyNotFoundException>(!map.ContainsKey(k)); Spec.Ensures((int r) => r == map[k]); return map[k]; }");

        row = "Body";
        Works("`+ - * / %`", "int M(int a) { Spec.Requires(a >= 0 && a <= 100); Spec.Ensures((int r) => r == a % 5); return ((a + 1) * 2 / 2 - 1) % 5; }");
        Works("shifts", "int M(int a) { Spec.Ensures((int r) => r == a * 2); return a << 1; }");
        Works("`& \\| ^ ~`", "int M(int a) { Spec.Requires(a >= 0 && a < 8); Spec.Ensures((int r) => r == (a ^ 3)); return ((a & 1) | (a & ~1)) ^ 3; }");
        Works("comparisons, `if`", "int M(int a) { Spec.Ensures((int r) => r >= 0); if (a < 0) return 0; return a; }");
        Works("`switch`", "int M(int a) { Spec.Ensures((int r) => r >= 0); switch(a) { case 1:return 1; case 2:return 2; default:return 0; } }");
        Works("`?:`", "int M(int a) { Spec.Ensures((int r) => r >= 0); return a < 0 ? 0 : a; }");
        Works("`??`", "int M(int? a) { Spec.Ensures((int r) => r == (a.HasValue ? a.Value : 5)); return a ?? 5; }",
            "int M(int? a, int b) { Spec.Ensures((int r) => r == (a.HasValue ? a.Value : b)); return a ?? b; }",
            "int M(int? a, int b) { Spec.Ensures((int r) => r == (a.HasValue ? a.Value : b)); return a.GetValueOrDefault(b); }");
        Works("local variables, fields, `new`", "int M(int a) { Spec.Ensures((int r) => r == a); var x = new C { X = a }; return x.X; } public int X;");
        Works("`is`, `as`, `switch` and casts with a class of the same assembly",
            "int M(C a) { Spec.Ensures((int r) => r >= 0); return a is D ? ((D)a).X & 1 : 0; } public sealed class D : C { public int X; }",
            "bool M(C a) { Spec.Ensures((bool r) => !r || a != null); return (a as D) != null; } public sealed class D : C {}",
            "int M(C a) { Spec.Ensures((int r) => r >= 0); return a switch { D => 1, _ => 0 }; } public sealed class D : C {}");
        Works("lambdas made in the method", "int M(int a) { Spec.Ensures((int r) => r == a); Func<int,int> f = x => x; return f(a); }");
        Works("calls to methods of the same assembly", "int M(int a) { Spec.Ensures((int r) => r == a); return Id(a); } static int Id(int a) => a;");
        Works("`throw new` of a common exception of .NET or of an exception class of your own that derives from `Exception` or a common one",
            "int M(int a) { Spec.Requires(a >= 0); Spec.Ensures((int r) => r == a); if(a < 0) throw new Oops(\"x\"); return a; } class Oops(string m) : Exception(m);",
            "int M(int a) { Spec.Ensures((int r) => r == (a < 0 ? 0 : a)); try { if(a < 0) throw new Oops(\"x\"); return a; } catch(Exception) { return 0; } } class Oops(string m) : InvalidOperationException(m);",
            "int M(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a); if(a < 0) throw new ArgumentException(); return a; }");
        foreach (var type in new[] { "ArgumentException", "Exception" })
        {
            Works("`try` with `catch` of such an exception or of `Exception`",
                $"int M(int a) {{ Spec.Ensures((int r) => r >= 0); try {{ if(a < 0) throw new ArgumentException(); return a; }} catch({type}) {{ return 0; }} }}");
        }

        Works("`throw;`", "int M(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a); try { if(a < 0) throw new ArgumentException(); return a; } catch(Exception) { throw; } }");
        Works("`when` that asks for the type of the exception, parameters and local variables",
            "int M(int a) { Spec.Ensures((int r) => r >= 0); var x=a; try { if(a<0) throw new ArgumentException(); return a; } catch(Exception e) when (e is ArgumentException && a<0 && x<0) { return 0; } }");
        Works("`finally`, also with an `if` or a call", "int M(int a) { Spec.Ensures((int r) => r >= 0); int b; try { b=a; } finally { if(a<0) b=Zero(); } return b; } static int Zero() => 0;");
        Works("`using` with a class of the same assembly that has a public `Dispose` and is `sealed` or made in the method",
            "int M(int a) { Spec.Ensures((int r) => r == a); using var d = new D(); return a; } public sealed class D: IDisposable { public void Dispose() {} }");
        Works("`lock` on an `object`", "readonly object gate = new(); [Verify] public int M(int a) { Spec.Requires(gate != null); Spec.Ensures((int r) => r == a); lock(gate) { return a; } }");
        Works("`foreach` over an array, a `List<T>` or an `IReadOnlyList<T>` with `Spec.Invariant`",
            "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Length); int n=0; foreach(int x in a) { Spec.Invariant((int passed) => n == passed); n++; } return n; }",
            "int M(List<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count); int n=0; foreach(int x in a) { Spec.Invariant((int passed) => n == passed); n++; } return n; }",
            "int M(IReadOnlyList<string> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count); int n=0; foreach(var x in a) { Spec.Invariant((int passed) => n == passed); n++; } return n; }");
        Works("loops with `Spec.Invariant` and `Spec.Decreases`, also over the entries of an array or a list with an index, with references in local variables, and with changes to an object that the method made before the loop",
            "int M(D[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); D b = null; for(int i=0;i<a.Length;i++) { Spec.Invariant(() => i >= 0 && i <= a.Length && (b == null || b.X >= 0)); Spec.Decreases(() => (long)a.Length - i); if(a[i] != null && a[i].X > 5) b = a[i]; } return b == null ? 0 : b.X; } public sealed class D { public int X; }",
            "C M(int[] a) { Spec.Requires(a != null); Spec.Ensures((C r) => r != null && r.X >= 0 && r.X <= a.Length); var c = new C(); for(int i=0;i<a.Length;i++) { Spec.Invariant(() => i >= 0 && i <= a.Length && c.X >= 0 && c.X <= i); Spec.Decreases(() => (long)a.Length - i); if(a[i]>0) c.X++; } return c; } public int X;",
            "int M(int n) { Spec.Requires(n>=0); Spec.Ensures((int r) => r==n); int i=0; while(i<n) { Spec.Invariant(() => i>=0 && i<=n); Spec.Decreases(() => n-i); i++; } return i; }");

        // issue 579
        Open("`t.Item1 = 1` (assign a new tuple)", "int M((int A, int B) t) { Spec.Ensures((int r) => r == 1); t.Item1 = 1; return t.A; }");
        Open("`Equals` and `ToString` of a tuple (write `==`)", "bool M((int, int) a, (int, int) b) { Spec.Ensures((bool r) => r == (a == b)); return a.Equals(b); }",
            "bool M((int, int) a) { Spec.Ensures((bool r) => r); return a.ToString() != null; }");
        Open("a property of a struct in a tuple (`t.Price.Cents`; take it out first: `var price = t.Price;`)", "long M((Money Price, int N) t) { Spec.Ensures((long r) => r == t.Price.Cents); return t.Price.Cents; } public readonly record struct Money(long Cents);");
        Open("an entry of a list of structs or tuples that no clause names (say something about it in a clause, by its index or with `Any` or `All`)", "bool M(List<(int N, bool B)> xs) { Spec.Requires(xs != null && xs.Count > 1); Spec.Ensures((bool r) => r || !r); return xs[1].B; }", "bool M(List<(int N, bool B)> a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r || a.Count > 0); for (int i = 0; i < a.Count; i++) if (a[i].N <= 0) return false; return true; }");
        Rejected("a local variable that holds a tuple in `Spec.Invariant` (take its parts into variables)", "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); var t = (A: 0, B: 1); while (t.A < n) { Spec.Invariant(() => t.A >= 0 && t.A <= n); Spec.Decreases(() => (long)n - t.A); t = (t.A + 1, 1); } return t.A; }");
        Open("`try`, `using` or `lock` directly inside a `finally` (call a method that has it)",
            "int M(int a) { Spec.Ensures((int r) => r == a); try { return a; } finally { try { Touch(a); } catch(Exception) {} } } static void Touch(int a) { }",
            "int M(int a) { Spec.Ensures((int r) => r == a); try { return a; } finally { using var d = new D(); } } public sealed class D: IDisposable { public void Dispose() {} }",
            "readonly object gate = new(); [Verify] public int M(int a) { Spec.Requires(gate != null); Spec.Ensures((int r) => r == a); try { return a; } finally { lock(gate) {} } }");
        Open("loops in the places named below",
            "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); return Loop(n); } static int Loop(int n) { int i=0; while(i<n) i++; return i; }",
            "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); try { throw new ArgumentException(); } catch(Exception) { int i=0; while(i<n) i++; return i; } }",
            "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); int i=0; try { Touch(); } finally { while(i<n) i++; } return i; } static void Touch() {}");
        Open("loops inside loops", "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); int i=0; while(i<n) { int j=0; while(j<2) j++; i+=j-1; } return i; }");
        // issue 663
        Open("`foreach` over an `IEnumerable<T>`", "int M(IEnumerable<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); int n=0; foreach(int x in a) n = 1; return n; }");
        Open("`foreach` over a list in a program that changes one", "int M(List<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == 0); foreach(int x in a) { Spec.Invariant((int passed) => passed >= 0); a.Add(x); } return 0; }");
        Open("an enumerator used by hand", "int M(List<int> a) { Spec.Requires(a != null && a.Count == 1); Spec.Ensures((int r) => r == a[0]); var e = a.GetEnumerator(); e.MoveNext(); return e.Current; }");
        Open("`foreach` without `Spec.Invariant`", "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Length); int n=0; foreach(int x in a) n++; return n; }");
        Open("loops that make an object in a pass",
            "int M(int n) { Spec.Requires(n >= 0 && n <= 9); Spec.Ensures((int r) => r == n); int s=0; for(int i=0;i<n;i++) { Spec.Invariant(() => i >= 0 && i <= n && s == i); Spec.Decreases(() => (long)n - i); var c = new C(); c.X = 1; s += c.X; } return s; } public int X;");
        Open("loops with a literal text in a pass (`x.Name == \"big\"`; take it into a local variable before the loop)",
            "int M(string[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= -1 && r < a.Length); for(int i=0;i<a.Length;i++) { Spec.Invariant(() => i >= 0 && i <= a.Length); Spec.Decreases(() => (long)a.Length - i); if(a[i] == \"big\") return i; } return -1; }");
        Open("loops that change an object of the caller, or that come after such a change (make the change after the loop)",
            "int M(C c, int n) { Spec.Requires(c != null && n >= 0 && n <= 9); Spec.Ensures((int r) => r == n); c.X = 1; int i=0; for(;i<n;i++) { Spec.Invariant(() => i >= 0 && i <= n); Spec.Decreases(() => (long)n - i); } return i; } public int X;",
            "int M(C c, int n) { Spec.Requires(c != null && n >= 0 && n <= 9); Spec.Ensures((int r) => r == n); int i=0; for(;i<n;i++) { Spec.Invariant(() => i >= 0 && i <= n); Spec.Decreases(() => (long)n - i); c.X = i; } return i; } public int X;");
        Open("recursion", "int M(int n) { Spec.Requires(n >= 0 && n < 1000); Spec.Ensures((int r) => r == n); return n == 0 ? 0 : 1 + M(n-1); }");
        Open("`e.Message` and everything else about a caught exception",
            "int M(int a) { Spec.Ensures((int r) => r >= 0); try { throw new ArgumentException(); } catch(Exception e) { return e.Message.Length; } }");
        Open("a field or a call in `when` (copy it into a local variable before the `try`)",
            "int M(C a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); try { throw new ArgumentException(); } catch(Exception) when(a.X) { return 1; } catch(Exception) { return 0; } } public bool X;",
            "int M(int a) { Spec.Ensures((int r) => r >= 0); try { throw new ArgumentException(); } catch(Exception) when(Test(a)) { return 1; } catch(Exception) { return 0; } } static bool Test(int a) => a>0;");
        Open("`Spec.Throws` or `catch` with an exception class of your own (`catch (Exception)` works)",
            "int M(int a) { Spec.Ensures((int r) => r == a); try { throw new Oops(); } catch(Oops) { return a; } } class Oops : Exception {}");
        Rejected("`Spec.Throws` or `catch` with an exception class of your own (`catch (Exception)` works)",
            "int M(int a) { Spec.Throws<Oops>(a < 0); Spec.Ensures((int r) => r == a); if(a < 0) throw new Oops(); return a; } class Oops : Exception {}");
        Open("an exception class of your own that derives from another one of .NET such as `ApplicationException`",
            "int M(int a) { Spec.Requires(a >= 0); Spec.Ensures((int r) => r == a); if(a < 0) throw new Oops(); return a; } class Oops : ApplicationException {}");
        Open("`using` with a type of .NET", "int M(int a) { Spec.Ensures((int r) => r == a); using var stream = new System.IO.MemoryStream(); return a; }");
        Open("`System.Threading.Lock`", "int M(int a) { Spec.Ensures((int r) => r == a); lock(new System.Threading.Lock()) { return a; } }");
        Works("integer `Math.Min`, `Math.Max` and `Math.Clamp` (also in clauses)",
            "int M(int a) { Spec.Ensures((int r) => r >= 0); return Math.Max(0,a); }",
            "int M(int a) { Spec.Ensures((int r) => r == Math.Min(a,1)); return Math.Min(a,1); }",
            "int M(int a) { Spec.Ensures((int r) => r == Math.Clamp(a,0,1)); return Math.Clamp(a,0,1); }");
        Works("`ArgumentNullException.ThrowIfNull(object, string)`",
            "int M(C a) { Spec.Throws<ArgumentNullException>(a == null); Spec.Ensures((int r) => r == 1); ArgumentNullException.ThrowIfNull(a); return 1; }");
        Open("other calls into .NET (including `Math.Abs` and `ArgumentException.ThrowIfNullOrEmpty`)",
            "int M(int a) { Spec.Requires(a != int.MinValue); Spec.Ensures((int r) => r >= 0); return Math.Abs(a); }",
            "int M(string a) { Spec.Requires(a != null && a.Length > 0); Spec.Ensures((int r) => r == 1); ArgumentException.ThrowIfNullOrEmpty(a); return 1; }");
        Open("for an `int? a`: `a.GetValueOrDefault(b + 1)` with a calculation in it (write `a ?? b + 1`) and assigning to the parameter `a` (copy it first)",
            "int M(int? a,int b) { Spec.Requires(b < 9); Spec.Ensures((int r) => r == (a.HasValue ? a.Value : b + 1)); return a.GetValueOrDefault(b + 1); }",
            "int M(int? a) { Spec.Ensures((int r) => r == 1); a=1; return a.Value; }");
        Open("static fields other than `static readonly` ones with a constant or a new object, or in a type with a field initializer that calls a method or makes an array",
            "int M(int a) { Spec.Ensures((int r) => r >= 0); return X & 1; } public static int X;",
            "int M(int a) { Spec.Ensures((int r) => r == 1); return X; } static readonly int X=One(); static int One()=>1;",
            "int M(int a) { Spec.Ensures((int r) => r == 1); return X.Length; } static readonly int[] X=new int[1];");
        Open("`is` with an interface or a type of .NET",
            "bool M(C a) { Spec.Ensures((bool r) => !r || a != null); return a is IDisposable; }",
            "bool M(C a) { Spec.Ensures((bool r) => !r || a != null); return (object)a is string; }");
        Open("changing a field of a struct in place (make a new one)", "int M(S s) { Spec.Ensures((int r) => r == 1); s.X=1; return s.X; } public struct S { public int X; }");
        Open("a struct in a field", "int M(C a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); return a.Slot.X & 1; } public S Slot; public struct S { public int X; }");
        Open("`==` of two record structs (compare the fields)", "bool M(S a,S b) { Spec.Ensures((bool r) => r == (a.X == b.X)); return a == b; } public record struct S(int X);");

        row = "Method";
        Works("static or instance, or a constructor of a class, at most 16 parameters",
            "int x; [Verify] public C(int a) { Spec.Ensures(() => x == a); x = a; }",
            "[Verify] private static int M(int a) { Spec.Ensures((int r) => r == a); return a; }",
            "int M(int a1,int a2,int a3,int a4,int a5,int a6,int a7,int a8,int a9,int a10,int a11,int a12,int a13,int a14,int a15,int a16) { Spec.Ensures((int r) => r == a1+a2+a3+a4+a5+a6+a7+a8+a9+a10+a11+a12+a13+a14+a15+a16); return a1+a2+a3+a4+a5+a6+a7+a8+a9+a10+a11+a12+a13+a14+a15+a16; }",
            "[Verify] public int M(int a) { Spec.Ensures((int r) => r == a); return a; }");
        Works("`get`, `set` and `init` of a property with a body (`[Verify]` before the accessor)",
            "public static int Value { [Verify] get { Spec.Ensures((int r) => r == 1); return 1; } }",
            "int x; public int X { [Verify] get { Spec.Ensures((int r) => r == x); return x; } }",
            "int x; public int X { [Verify] set { Spec.Ensures(() => x == value); x = value; } }",
            "int x; public int X { [Verify] init { Spec.Ensures(() => x == value); x = value; } }");
        Rejected("operator", "bool operator !(C c) { Spec.Ensures((bool r) => !r); return false; }");
        Rejected("local function", "public int M(int a) { [Verify] static int Local(int x) { Spec.Ensures((int r) => r == x); return x; } return Local(a); }");
        Rejected("lambda", "public Func<int,int> F = [Verify] (int a) => { Spec.Ensures((int r) => r == a); return a; };");
        Rejected("generic", "int M<T>(int a) { Spec.Ensures((int r) => r == a); return a; }");
        Rejected("`async`", "async System.Threading.Tasks.Task<int> M(int a) { Spec.Ensures((int r) => r == a); await System.Threading.Tasks.Task.Yield(); return a; }");
        foreach (var modifier in new[] { "ref", "out", "in" })
        {
            Rejected("`ref`, `out` and `in` parameters", $"int M({modifier} int a) {{ Spec.Ensures((int r) => r == 0); {(modifier == "in" ? "" : "a=0;")} return 0; }}");
        }

        Rejected("instance method of a struct (use a static method that takes the struct)",
            "public struct S { [Verify] public int M(int a) { Spec.Ensures((int r) => r == a); return a; } }");
        Rejected("static method: without parameters (a static getter works)", "int M() { Spec.Ensures((int r) => r == 1); return 1; }");

        return cases;
    }
}
