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

        Rejected("tuples and other structs of .NET", Parameter("(int, int)"), Parameter("TimeSpan"));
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
        Works("an `int` as text with `n.ToString(CultureInfo.InvariantCulture)` and an enum of the project with `state.ToString()`, in the method and in clauses (`r == \"R-\" + n.ToString(CultureInfo.InvariantCulture)`)",
            "string M(int n) { Spec.Ensures((string r) => r == \"R-\" + n.ToString(CultureInfo.InvariantCulture)); return \"R-\" + n.ToString(CultureInfo.InvariantCulture); }",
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
        Open("`ToString()` of a number without a culture, with a format or of `long`",
            LengthOf("s.Length.ToString()"), LengthOf("s.Length.ToString(\"X\", CultureInfo.InvariantCulture)"), LengthOf("((long)s.Length).ToString(CultureInfo.InvariantCulture)"));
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
        Works("`Count` and `list[0]` with constant indices of a `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>` (this one has only `Count`) of `int`, `long`, enums over them, strings or sealed classes, as parameter or field, in the method and in clauses",
            "int M(List<int> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((int r) => r == a[0]); return a.Count > 0 ? a[0] : 0; }",
            "long M(IReadOnlyList<long> a) { Spec.Requires(a != null && a.Count > 1); Spec.Ensures((long r) => r == a[1]); return a[1]; }",
            "string M(IReadOnlyList<string> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((string r) => r == a[0]); return a[0]; }",
            "E M(List<E> a) { Spec.Requires(a != null && a.Count > 0); Spec.Ensures((E r) => r == a[0]); return a[0]; } public enum E { A, B }",
            "readonly List<Leaf> x = []; [Verify] public int M() { Spec.Requires(x != null && x.Count > 0 && x[0] != null); Spec.Ensures((int r) => r == x[0].N); return x[0].N; } public sealed class Leaf { public int N; }",
            "int M(IReadOnlyCollection<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count); return a.Count; }");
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
        Rejected("a clause with an entry at a variable index", "int M(int[] x, int i) { Spec.Requires(x != null && i >= 0 && i < x.Length); Spec.Ensures((int r) => r == x[i]); return x[i]; }");
        Open("that `xs[i]` and `xs[j]` are the same because `i == j`", "bool M(int[] x, int i, int j) { Spec.Requires(x != null && i >= 0 && i < x.Length && i == j); Spec.Ensures((bool r) => r); return x[i] == x[j]; }");
        foreach (var op in new[] { "==", "!=", ">" })
        {
            Open("`xs.Length == 0`, `!= 0` or `> 0` in the method (write `xs.Length < 1` or `xs.Length >= 1`; in clauses all work)",
                $"bool M(int[] xs) {{ Spec.Requires(xs != null); Spec.Ensures((bool r) => r == (xs.Length {op} 0)); return xs.Length {op} 0; }}");
        }

        Open("`Spec.Throws` for a store outside an array or for an index outside an `IReadOnlyList<T>` (state the length in `Spec.Requires`)",
            "int M(int a) { Spec.Throws<IndexOutOfRangeException>(true); var x = new int[1]; x[1] = a; return 1; }",
            "int M(IReadOnlyList<int> a) { Spec.Requires(a != null); Spec.Throws<ArgumentOutOfRangeException>(a.Count < 1); Spec.Ensures((int r) => r == a[0]); return a[0]; }");
        Alone(false, "`IReadOnlyList<T>` and `IReadOnlyCollection<T>` in an assembly with a class that implements one of them",
            "int M(IReadOnlyCollection<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Count); return a.Count; } " + Implements("IReadOnlyCollection<int>", "public int Count => 1; public IEnumerator<int> GetEnumerator() => null!;"));
        Open("`a.SequenceEqual(b, …)` on two arrays (C# takes a method for spans; write `Enumerable.SequenceEqual`)",
            "bool M(int[] a, int[] b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == Spec.SameValues(a,b)); return a.SequenceEqual(b, EqualityComparer<int>.Create(Same)); } static bool Same(int a,int b) => a==b;");
        Open("`SequenceEqual` on a new array", "bool M(int a) { Spec.Ensures((bool r) => r); return Enumerable.SequenceEqual(new[]{a},new[]{a},EqualityComparer<int>.Create(Same)); } static bool Same(int a,int b) => a==b;");
        Open("handing a `string[]` on as another type where the program also reads entries of an array of objects",
            "bool M(string[] a, Leaf[] b) { Spec.Requires(a != null && b != null && b.Length > 0); Spec.Ensures((bool r) => !r || a.Length > 0); return Any(a) && b[0] != null; } static bool Any(object[] x) => x.Length >= 1; public sealed class Leaf {}");
        Open("everything else about arrays, `List<T>` and the rest of LINQ, also a list as result, changing a list of the caller and `foreach` without an invariant",
            "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Length); Array.Reverse(a); return a.Length; }",
            "int M(List<int> a) { Spec.Requires(a != null && a.Count < 9); Spec.Ensures((int r) => r >= 0); a.Add(1); return a.Count; }",
            "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); return a.Where(x => x > 0).Count(); }",
            "int M(List<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); int n=0; foreach(int x in a) n++; return n; }");

        // issue 573
        row = "Lists made in the method";
        static string Makes(string ensures, string body, string parameters = "int a", string type = "int") => $"{type} M({parameters}) {{ Spec.Requires(a < 9); Spec.Ensures(({type} r) => {ensures}); {body} }}";
        Works("`new List<T>()`, `new List<T>(n)` and `new List<T> { a, b }` with the same entries as above",
            Makes("r == 0", "var x = new List<int>(); return x.Count;"), Makes("r == 1", "List<E> x = []; x.Add(E.B); return x.Count;") + " public enum E { A, B }",
            Makes("r == a", "var x = new List<long>(4); x.Add(a); return x[0];", "long a", "long"), Makes("r == null", "var x = new List<string?> { \"\", null }; return x[1];", type: "string"),
            Makes("r == a", "var x = new List<Leaf?> { null, new Leaf { N = a } }; return x[1]!.N;") + " public sealed class Leaf { public int N; }");
        Works("`Add`, `Count`, and `list[0]` with constant indices, also to replace an entry", Makes("r == a + 2", "var x = new List<int> { 1, 2 }; x.Add(7); x[2] = a; x[0]++; return x[2] + x[0];"));
        Works("Read from the list what the rule is about: `Spec.Ensures((int r) => r == a + 2)` for `list[0] + list.Count`", Makes("r == a + 2", "var x = new List<int>(); x.Add(a); x.Add(5); return x[0] + x.Count;"));
        Works("Two variables for one list see the same entries, also through a field, a lambda or a call within the assembly",
            Makes("r == a", "var x = new List<int> { 1 }; var y = x; y[0] = a; return x[0];"), Makes("r == 1", "var c = new Box(); var x = new List<int>(); c.Row = x; x.Add(a); return c.Row.Count;") + " public sealed class Box { public List<int>? Row; }",
            Makes("r == 1", "var x = new List<int>(); Action f = () => x.Add(a); f(); return x.Count;"), Makes("r == a", "var x = new List<int>(); Put(x, a); return x[0];") + " static void Put(List<int> x, int a) => x.Add(a);");
        Works("`Spec.Throws<ArgumentOutOfRangeException>` for a negative capacity and for an index outside",
            "int M(int n) { Spec.Throws<ArgumentOutOfRangeException>(n < 0); Spec.Requires(n < 9); Spec.Ensures((int r) => r == 0); var x = new List<int>(n); return x.Count; }",
            "int M(int i) { Spec.Requires(i < 0 || i > 1); Spec.Throws<ArgumentOutOfRangeException>(true); var x = new List<int> { 1, 2 }; x[i] = 3; return 0; }",
            "int M(int a) { Spec.Throws<ArgumentOutOfRangeException>(true); var x = new List<int> { a }; return x[1]; }");
        static string Fills(string ensures, string invariant, string added, string returned, string limit = "n <= 1000000")
            => $"int M(int a, int n) {{ Spec.Requires(n >= 1 && {limit}); Spec.Ensures((int r) => {ensures}); var list = new List<{(added[0] == 'n' ? "Leaf" : "int")}>(); for (var i = 0; i < n; i++) {{ Spec.Invariant(() => i >= 0 && i <= n{invariant}); Spec.Decreases(() => n - i); list.Add({added}); }} return {returned}; }} public sealed class Leaf {{ public int N; }}";
        Works("`Add` in a loop, if an invariant says how long the list is and `Spec.Requires` limits that: `Spec.Invariant(() => i >= 0 && i <= n && list.Count == i)` with `n <= 1000000`", Fills("r == n", " && list.Count == i", "i", "list.Count"));
        Works("`list[0]` to `list[7]` in an invariant too (`i == 0 \\|\\| list[0] == a`)", Fills("r == a", " && list.Count == i && (i == 0 || list[0] == a)", "i == 0 ? a : i", "list[0]"),
            Fills("n < 8 || r == 7", " && list.Count == i && (i <= 7 || list[7] == 7)", "i", "n < 8 ? 0 : list[7]"));
        Open("`Add` in a loop without a clause about `Count`, or with a `Count` that may reach 2147483591", Fills("r == n", "", "i", "list.Count"), Fills("r == n", " && list.Count == i", "i", "list.Count", "n <= int.MaxValue"));
        Open("`Add(new Item())` in a loop", Fills("r == n", " && list.Count == i", "new Leaf()", "list.Count"));
        Open("`Add` in a loop to a list that a lambda captures (an invariant cannot name it; pass the list to a method instead)", "int M(int n) { Spec.Requires(n >= 1 && n <= 9); Spec.Ensures((int r) => r == n); var x = new List<int>(); Action<int> add = v => x.Add(v); for (var i = 0; i < n; i++) { Spec.Invariant(() => i >= 0 && i <= n && x.Count == i); Spec.Decreases(() => n - i); add(i); } return x.Count; }");
        Open("`list[0] == xs[0]` for a list filled from `xs`", "int M(int[] xs) { Spec.Requires(xs != null && xs.Length >= 1 && xs.Length <= 9); Spec.Ensures((int r) => r == xs[0]); var x = new List<int>(); foreach (var v in xs) { Spec.Invariant((int passed) => x.Count == passed && (passed == 0 || x[0] == xs[0])); x.Add(v); } return x[0]; }");
        Open("a statement about every entry", Fills("r == n - 1", " && list.Count == i", "i", "list[n - 1]"));
        Open("an entry at a variable index", "int M(int i) { Spec.Requires(i >= 0 && i < 2); Spec.Ensures((int r) => r == 1); var x = new List<int> { 1, 1 }; return x[i]; }");
        Open("`new List<int>().Count` without a variable", Makes("r == 0", "return new List<int>().Count;"));
        Open("a collection expression with entries (`[a, b]`; write `new List<int> { a, b }`)", Makes("r == 2", "List<int> x = [a, a]; return x.Count;"));
        Open("`Contains` next to `Add` on lists of the same type", Makes("r || !r", "var x = new List<int>(); x.Add(a); return x.Contains(a);", type: "bool"));
        Open("every other member such as `Insert`, `Remove`, `Clear`, `AddRange`, `Sort` or `Capacity`",
            [.. new[] { "x.Insert(0, a)", "x.Remove(a)", "x.Clear()", "x.AddRange(new[] { a })", "x.Sort()", "x.Capacity = 9" }.Select(change => Makes("r >= 0", $"var x = new List<int>(); x.Add(a); {change}; return x.Count;"))]);

        row = "`Any` and `All`";
        const string Lines = "public enum E { A, B } public sealed class Line { public int Units; public string? Name; }";
        static string Of(string type, string source, string condition, string code = "") => $"bool M({type} lines) {{ Spec.Requires(lines != null); Spec.Ensures((bool r) => r == lines.{source}({condition})); return lines.{source}({(code == "" ? condition : code)}); }} ";
        Works("with a condition over an array or list of `int`, `long`, enums over them or a sealed class of the assembly, in the method and in clauses: `Spec.Ensures((bool r) => r == lines.All(l => l != null && l.Units > 0))`",
            Of("Line[]", "All", "l => l != null && l.Units > 0") + Lines, Of("List<Line>", "Any", "l => l != null && l.Units > 0") + Lines,
            Of("int[]", "Any", "x => x > 3"), Of("List<long>", "All", "x => x > 3"), Of("List<E>", "All", "x => x == E.B") + Lines);
        const string Two = "bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == (a.Any(x => x > 3) && a.All(x => x < 9))); return a.Any(x => x > 3) && a.All(x => x < 9); }";
        Works("In a clause the source is a parameter, and the condition is a lambda with one expression about its entry that asks for null before it reads a field", Of("Line[]", "Any", "l => l != null && l.Units > 0") + Lines);
        Works("Require that the source is not null", Of("int[]", "All", "x => x > 3"));
        Rejected("a second, different condition in the same rule, also next to `Spec.SameValues`", Two,
            "bool M(int[] a, int[] b) { Spec.Requires(a != null && b != null); Spec.Ensures((bool r) => r == (a.Any(x => x > 3) && Spec.SameValues(a, b))); return false; }");
        Rejected("a condition in a clause that names another parameter, a field of `this` or the result",
            "bool M(int[] a, int b) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.Any(x => x > b)); return a.Any(x => x > b); }",
            "int f; [Verify] public bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.Any(x => x > f)); return a.Any(x => x > f); }",
            "bool M(int[] a) { Spec.Requires(a != null); Spec.Ensures((bool r) => a.All(x => r)); return true; }");
        Open("`Spec.Throws` or `Spec.Invariant` next to it",
            "bool M(int[] a, int b) { Spec.Requires(a != null); Spec.Throws<ArgumentException>(b < 0); Spec.Ensures((bool r) => r == a.Any(x => x > 3)); if (b < 0) throw new ArgumentException(); return a.Any(x => x > 3); }",
            "bool M(int[] a, int b) { Spec.Requires(a != null && b < 9); Spec.Ensures((bool r) => r == a.Any(x => x > 3)); int i = 0; while (i < b) { Spec.Invariant(() => i <= 9); Spec.Decreases(() => 9 - i); i++; } return a.Any(x => x > 3); }");
        Rejected("strings as entries", Of("string[]", "Any", "x => x == \"a\""));
        Open("a string literal in the condition of the method (`l.Name == \"big\"`)", Of("Line[]", "Any", "l => l != null && l.Name == \"big\"") + Lines);
        Open("`Any()` (write `xs.Count > 0`)", "bool M(List<int> a) { Spec.Requires(a != null); Spec.Ensures((bool r) => r == a.Count > 0); return a.Any(); }".Replace("r == a.Count > 0", "r == (a.Count > 0)", StringComparison.Ordinal));
        foreach (var (name, call) in new[] { ("Count", "a.Count(x => x > 3)"), ("First", "a.First(x => x > 3)"), ("FirstOrDefault", "a.FirstOrDefault(x => x > 3)"), ("Where", "a.Where(x => x > 3).ToArray().Length"), ("Select", "a.Select(x => x).ToArray().Length"), ("Sum", "a.Sum()") })
        {
            Open($"`{name}`", $"int M(int[] a) {{ Spec.Requires(a != null); Spec.Ensures((int r) => r >= int.MinValue); return {call}; }}");
        }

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

        Open("`try`, `using` or `lock` directly inside a `finally` (call a method that has it)",
            "int M(int a) { Spec.Ensures((int r) => r == a); try { return a; } finally { try { Touch(a); } catch(Exception) {} } } static void Touch(int a) { }",
            "int M(int a) { Spec.Ensures((int r) => r == a); try { return a; } finally { using var d = new D(); } } public sealed class D: IDisposable { public void Dispose() {} }",
            "readonly object gate = new(); [Verify] public int M(int a) { Spec.Requires(gate != null); Spec.Ensures((int r) => r == a); try { return a; } finally { lock(gate) {} } }");
        Open("loops in the places named below",
            "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); return Loop(n); } static int Loop(int n) { int i=0; while(i<n) i++; return i; }",
            "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); try { throw new ArgumentException(); } catch(Exception) { int i=0; while(i<n) i++; return i; } }",
            "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); int i=0; try { Touch(); } finally { while(i<n) i++; } return i; } static void Touch() {}");
        Open("loops inside loops", "int M(int n) { Spec.Requires(n >= 0); Spec.Ensures((int r) => r == n); int i=0; while(i<n) { int j=0; while(j<2) j++; i+=j-1; } return i; }");
        Rejected("`foreach` over an `IEnumerable<T>`", "int M(IEnumerable<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); int n=0; foreach(int x in a) n = 1; return n; }");
        Open("`foreach` over a list in a program that replaces an entry of one (`list[0] = 5`; `Add` is fine, to the same list it ends in `InvalidOperationException` as in .NET)",
            "int M(List<int> a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == 0); var b = new List<int> { 1 }; foreach(int x in a) { Spec.Invariant((int passed) => passed >= 0); b[0] = 5; } return 0; }");
        Open("`foreach` over a list the method made", "int M(int a) { Spec.Ensures((int r) => r == 1); var x = new List<int> { a }; var n = 0; foreach (var v in x) { Spec.Invariant((int passed) => n == passed && x.Count == 1); n++; } return n; }");
        Open("an enumerator used by hand", "int M(List<int> a) { Spec.Requires(a != null && a.Count == 1); Spec.Ensures((int r) => r == a[0]); var e = a.GetEnumerator(); e.MoveNext(); return e.Current; }");
        Open("`foreach` without `Spec.Invariant`", "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r == a.Length); int n=0; foreach(int x in a) n++; return n; }");
        Open("loops that make an object in a pass",
            "int M(int n) { Spec.Requires(n >= 0 && n <= 9); Spec.Ensures((int r) => r == n); int s=0; for(int i=0;i<n;i++) { Spec.Invariant(() => i >= 0 && i <= n && s == i); Spec.Decreases(() => (long)n - i); var c = new C(); c.X = 1; s += c.X; } return s; } public int X;");
        Open("loops with a literal text in a pass (`x.Name == \"big\"`; take it into a local variable before the loop)",
            "int M(string[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= -1 && r < a.Length); for(int i=0;i<a.Length;i++) { Spec.Invariant(() => i >= 0 && i <= a.Length); Spec.Decreases(() => (long)a.Length - i); if(a[i] == \"big\") return i; } return -1; }");
        Open("loops that change an object of the caller",
            "int M(C c, int n) { Spec.Requires(c != null && n >= 0 && n <= 9); Spec.Ensures((int r) => r == n); int i=0; for(;i<n;i++) { Spec.Invariant(() => i >= 0 && i <= n); Spec.Decreases(() => (long)n - i); c.X = i; } return i; } public int X;");
        Open("a clause about every entry the loop has passed",
            "int M(int[] a) { Spec.Requires(a != null); Spec.Ensures((int r) => r >= 0); int b=0; for(int i=0;i<a.Length;i++) { Spec.Invariant(() => i >= 0 && i <= a.Length && a.All(x => x <= b)); Spec.Decreases(() => (long)a.Length - i); if(a[i]>b) b=a[i]; } return b; }");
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
