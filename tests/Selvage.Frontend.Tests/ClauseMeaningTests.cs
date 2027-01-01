using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace Selvage.Frontend.Tests;

/// <summary>
/// Whether a bound clause means what C# says (issue 146). Nothing behind the binder notices a difference: Lean and the search for counterexamples both take the bound clause.
/// The conditions are a product of the lists below, so a failure repeats itself. Each stands once in a clause and once in a compiled method; the evaluator of the contract and
/// the method are asked for the same inputs. What Lean makes of the contract is not compared here.
/// </summary>
[TestClass]
public sealed class ClauseMeaningTests
{
    private const string Declarations = """
        public enum Wide { No, One, Two }
        public enum Small : byte { No, One, Two }
        """;

    /// <summary>A type of a parameter.</summary>
    /// <param name="Type">The type with a value, for a <c>Nullable</c> the one in it.</param>
    /// <param name="Runtime">The name of that type in the model, for an enum of the integer behind it.</param>
    private sealed record Kind(string Name, string Type, string Runtime, IrType Ir, bool Optional)
    {
        public bool IsNumber => Type is not ("bool" or "Wide" or "Small");
        public bool IsEnum => Type is "Wide" or "Small";
        public BigInteger[] Values => Type switch
        {
            "bool" => [0, 1],
            "Wide" => [int.MinValue, -1, 0, 1, 2, int.MaxValue],
            "Small" => [0, 1, 2, byte.MaxValue],
            "sbyte" => [sbyte.MinValue, -1, 0, 1, 2, sbyte.MaxValue],
            "byte" => [0, 1, 2, byte.MaxValue],
            "short" => [short.MinValue, -1, 0, 1, 2, short.MaxValue],
            "ushort" => [0, 1, 2, ushort.MaxValue],
            "int" => [int.MinValue, -1, 0, 1, 2, int.MaxValue],
            "uint" => [0, 1, 2, uint.MaxValue],
            "long" => [long.MinValue, -1, 0, 1, 2, long.MaxValue],
            _ => [0, 1, 2, ulong.MaxValue],
        };
    }

    private static readonly Kind[] Plain =
    [
        new("sbyte", "sbyte", "System.SByte", IrType.Int32, false), new("byte", "byte", "System.Byte", IrType.Int32, false),
        new("short", "short", "System.Int16", IrType.Int32, false), new("ushort", "ushort", "System.UInt16", IrType.Int32, false),
        new("int", "int", "System.Int32", IrType.Int32, false), new("uint", "uint", "System.UInt32", IrType.UInt32, false),
        new("long", "long", "System.Int64", IrType.Int64, false), new("ulong", "ulong", "System.UInt64", IrType.UInt64, false),
        new("Wide", "Wide", "System.Int32", IrType.Int32, false), new("Small", "Small", "System.Byte", IrType.Int32, false), new("bool", "bool", "System.Boolean", IrType.Bool, false),
    ];

    private static readonly Kind[] Kinds = [.. Plain, .. Plain.Select(k => k with { Name = k.Name + "?", Optional = true })];

    /// <summary>One, the largest value and minus one as constants of the class, which mean something else than the literal (issue 131).</summary>
    private static readonly (string Name, string Declaration)[] Named =
    [
        .. from k in Plain.Where(k => k.IsNumber) from v in new[] { ("One", "1"), ("Max", k.Type + ".MaxValue") } select (k.Type + v.Item1, $"private const {k.Type} {k.Type}{v.Item1} = {v.Item2};"),
        .. from k in new[] { "sbyte", "short", "int", "long" } select (k + "Minus", $"private const {k} {k}Minus = -1;"),
        ("charOne", "private const char charOne = (char)1;"), ("charMax", "private const char charMax = char.MaxValue;"),
    ];

    /* The operators and constants. Every list is complete on its own; The tests take their products. */

    private static readonly string[] Literals = ["0", "1", "-1", "2u", "2L", "2UL"];
    private static readonly string[] Compared = ["==", "!=", "<", "<=", ">", ">="];
    private static readonly string[] Calculated = ["+", "-", "*", "/", "%", "&", "|", "^"];

    /// <param name="Operator">What of the table <see cref="Supported"/> it is a case of.</param>
    private sealed record Condition(string Text, string Operator, Kind A, Kind B)
    {
        public override string ToString() => $"({A.Name} a, {B.Name} b) => {Text}";
    }

    public static IEnumerable<object[]> LeftTypes => Kinds.Select(k => new object[] { k.Name });

    [TestMethod]
    [DynamicData(nameof(LeftTypes))]
    public void ConditionOnTwoParametersMeansWhatCSharpSays(string left)
    {
        var a = Kinds.Single(k => k.Name == left);
        var other = 0;
        // Every pair of types with every operator once. Whether a calculation is checked alternates, because every operator meets every type often.
        Check(a, Kinds.SelectMany(b => Compared.Select(op => new Condition($"a {op} b", op, a, b))
            .Concat(Calculated.Select(op => new Condition(op is "&" or "|" or "^" ? $"(a {op} b) == (b {op} a)" : $"{(++other % 3 == 0 ? "unchecked" : "checked")}(a {op} b) >= 0", op, a, b)))
            .Concat(a.Type == "bool" && b.Type == "bool" ? Calculated[5..].Select(op => new Condition($"(a {op} b) == true", op, a, b)) : [])));
    }

    [TestMethod]
    [DynamicData(nameof(LeftTypes))]
    public void ConditionWithAConstantMeansWhatCSharpSays(string left)
    {
        var a = Kinds.Single(k => k.Name == left);
        var b = Kinds.Single(k => k.Name == "int");
        var swapped = false;
        IEnumerable<Condition> Of(string constant)
        {
            swapped = !swapped;
            string Sides(string op) => swapped ? $"{constant} {op} a" : $"a {op} {constant}";
            return [new(Sides("<"), "<", a, b), new(Sides("=="), "==", a, b), new($"checked({Sides("-")}) >= 0", "-", a, b), new($"unchecked({Sides("-")}) >= 0", "-", a, b)];
        }

        Check(a, Literals.Concat(Named.Select(n => n.Name)).SelectMany(Of)
            .Concat(a.IsEnum ? Compared.SelectMany(op => new[] { new Condition($"a {op} {a.Type}.One", op, a, b), new Condition($"{a.Type}.Two {op} a", op, a, b) }) : [])
            .Concat(a.Type == "bool" ? [new("a == true", "==", a, b), new("false != a", "!=", a, b)] : []));
    }

    [TestMethod]
    [DynamicData(nameof(LeftTypes))]
    public void ConditionWithOneOperandOrAPartThatIsNotEvaluatedMeansWhatCSharpSays(string left)
    {
        var a = Kinds.Single(k => k.Name == left);
        var b = Kinds.Single(k => k.Name == "int");
        // Every one of them throws for b = 0, but only where C# comes to it.
        var test = a.Type == "bool" ? (a.Optional ? "a == true" : "a") : a.IsEnum ? $"a == {a.Type}.One" : "a > 0";
        List<Condition> all =
        [
            new($"{test} && 5 / b > 1", "&&", a, b), new($"{test} || 5 / b > 1", "||", a, b), new($"5 / b > 1 && {test}", "&&", a, b), new($"5 / b > 1 || {test}", "||", a, b),
            new($"({test} ? 5 / b : b) >= 2", "?:", a, b), new($"({test} ? b : 5 / b) >= 2", "?:", a, b), new($"(5 / b > 1 ? {test} : b > 0)", "?:", a, b),
            new($"!({test})", "!", a, b), new($"!({test} && 5 / b > 1)", "!", a, b),
            .. Plain.Where(k => k.IsNumber).SelectMany(k => new[]
            {
                new Condition($"checked(({k.Type}{(a.Optional ? "?" : "")})a) >= 0", "cast", a, b), new Condition($"unchecked(({k.Type}{(a.Optional ? "?" : "")})a) >= 0", "cast", a, b),
            }),
        ];
        if (a.IsNumber)
        {
            all.AddRange([new("checked(-a) >= 0", "unary -", a, b), new("unchecked(-a) >= 0", "unary -", a, b), new("~a >= 0", "~", a, b), new("+a >= 0", "unary +", a, b)]);
        }

        if (a.Optional)
        {
            var (some, more) = a.Type == "bool" ? ("true", "b / b == 1") : a.IsEnum ? ($"{a.Type}.Two", $"({a.Type})(5 / b)") : ("(" + a.Type + ")2", $"unchecked(({a.Type})(5 / b))");
            all.AddRange(
            [
                new("a.HasValue", "HasValue", a, b), new("!a.HasValue", "HasValue", a, b), new("a == null", "HasValue", a, b), new("a is not null", "HasValue", a, b),
                new($"a.Value == {some}", "Value", a, b), new($"a.HasValue && a.Value != {some}", "Value", a, b),
                new($"a.GetValueOrDefault() == {some}", "GetValueOrDefault", a, b), new($"a.GetValueOrDefault({some}) == {some}", "GetValueOrDefault", a, b), new($"a.GetValueOrDefault({more}) == {some}", "GetValueOrDefault", a, b),
                new($"(a ?? {some}) == {some}", "??", a, b), new($"(a ?? {more}) == {some}", "??", a, b),
            ]);
            if (a.IsNumber && a.Type != "ulong")
            {
                all.AddRange([new("a < 5 / b", "<", a, b), new("5 / b == a", "==", a, b), new("a < checked(b + 1)", "<", a, b), new("(a + 5 / b).HasValue", "HasValue", a, b)]);
            }
        }

        Check(a, all);
    }

    /// <summary>
    /// Whether the language of the contracts has an operator for a type on its left. Of every such pair a condition has to be bound: a binder that refuses everything would agree with C# too.
    /// Of the others none may be, so that the table stays true.
    /// </summary>
    private static bool Supported(string op, Kind a) => op switch
    {
        "unary +" => false,
        // They evaluate both sides; a contract has && and ||.
        "&" or "|" or "^" when a.Type == "bool" => false,
        // The result would be a byte again.
        "+" or "-" when a.Type == "Small" => false,
        "unary -" or "~" => !a.Optional,
        _ => true,
    };

    private static void Check(Kind left, IEnumerable<Condition> generated)
    {
        var conditions = Valid(generated.Distinct().ToList());
        var source = new StringBuilder(Declarations).Append("\npublic static class T\n{\n").AppendJoin('\n', Named.Select(n => n.Declaration)).Append('\n');
        for (var i = 0; i < conditions.Count; i++)
        {
            var (text, _, a, b) = conditions[i];
            source.Append(CultureInfo.InvariantCulture, $"public static bool E{i}({a.Name} a, {b.Name} b) => {text};\n")
                .Append(CultureInfo.InvariantCulture, $"[Selvage.Verify] public static bool V{i}({a.Name} a, {b.Name} b) {{ Selvage.Spec.Ensures((bool r) => {text}); return true; }}\n");
        }

        var compilation = TestSources.Compile(source.Append('}').ToString());
        using var image = new MemoryStream();
        Assert.IsTrue(compilation.Emit(image).Success);
        var compiled = Assembly.Load(image.ToArray());
        var bound = ContractBinder.Bind(compilation);
        var rules = bound.Rules.ToDictionary(r => r.TargetSymbol.Name, r => r.Rule);
        var refused = bound.Diagnostics.GroupBy(d => compilation.SyntaxTrees.Single().GetText().Lines[d.Location.GetLineSpan().StartLinePosition.Line].ToString().Split("public static bool ")[1].Split('(')[0])
            .ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToList());

        var wrong = new List<string>();
        var seen = new HashSet<string>();
        for (var i = 0; i < conditions.Count; i++)
        {
            if (!rules.TryGetValue("V" + i, out var rule))
            {
                if (!refused.TryGetValue("V" + i, out var codes) || codes.Any(c => c is not ("SEL1001" or "SEL1002" or "SEL1004" or "SEL1006")))
                {
                    wrong.Add($"{conditions[i]}: neither bound nor refused as outside the language: {string.Join(", ", codes ?? [])}");
                }

                continue;
            }

            seen.Add(conditions[i].Operator);
            wrong.AddRange(Compare(conditions[i], rule, compiled.GetType("T")!.GetMethod("E" + i)!).Take(1));
        }

        foreach (var op in conditions.Select(c => c.Operator).Distinct().Where(op => seen.Contains(op) != Supported(op, left)))
        {
            wrong.Add($"{op} of {left.Name}: {(seen.Contains(op) ? "bound, but the table says that it is outside the language" : "in the language, but no condition with it is bound")}");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} of {conditions.Count} conditions:\n" + string.Join("\n", wrong));
    }

    /// <summary>Those that the C# compiler accepts. The others say nothing about a contract.</summary>
    private static List<Condition> Valid(List<Condition> all)
    {
        const string Marker = "public static bool C";
        var source = new StringBuilder(Declarations).Append("\npublic static class T\n{\n").AppendJoin('\n', Named.Select(n => n.Declaration)).Append('\n');
        for (var i = 0; i < all.Count; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"{Marker}{i}({all[i].A.Name} a, {all[i].B.Name} b) => {all[i].Text};\n");
        }

        var compilation = TestSources.Compile(source.Append('}').ToString(), valid: false);
        var lines = compilation.SyntaxTrees.Single().GetText().Lines;
        var invalid = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => lines[d.Location.GetLineSpan().StartLinePosition.Line].ToString()).ToHashSet();
        return all.Where((c, i) => !invalid.Any(l => l.StartsWith($"{Marker}{i}(", StringComparison.Ordinal))).ToList();
    }

    private static IEnumerable<string> Compare(Condition condition, IrRule rule, MethodInfo compiled)
    {
        var types = compiled.GetParameters().Select(p => Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType).ToArray();
        foreach (var a in Inputs(condition.A))
        {
            foreach (var b in Inputs(condition.B))
            {
                var expected = Answer(compiled, [Real(types[0], a), Real(types[1], b)]);
                var arguments = new[] { Model(condition.A, a), Model(condition.B, b) };
                var result = IrValue.Of(true);
                var actual = IrEvaluator.Evaluate(rule.Ensures, rule.Observed.Count == 0 ? arguments.Cast<IrValue>().ToList() : IrCall.Returned(arguments, arguments, result).Read(rule), result);
                if (!actual.Equals(expected is { } e ? IrValue.Of(e) : IrValue.Overflow))
                {
                    yield return $"{condition} with a = {a?.ToString(CultureInfo.InvariantCulture) ?? "null"}, b = {b?.ToString(CultureInfo.InvariantCulture) ?? "null"}: C# {(expected is { } says ? "says " + says : "throws")}, the contract says {actual}";
                }
            }
        }
    }

    private static IEnumerable<BigInteger?> Inputs(Kind kind) => kind.Values.Select(v => (BigInteger?)v).Concat(kind.Optional ? [null] : []);

    private static object? Real(Type type, BigInteger? value) => value is not { } v ? null : type == typeof(bool) ? !v.IsZero
        : type.IsEnum ? Enum.ToObject(type, (int)v) : type == typeof(ulong) ? (ulong)v : Convert.ChangeType((decimal)v, type, CultureInfo.InvariantCulture);

    private static object? Model(Kind kind, BigInteger? value)
    {
        if (value is not { } v)
        {
            return null;
        }

        var number = kind.Ir == IrType.Bool ? IrValue.Of(!v.IsZero) : IrValue.Of(kind.Ir, v);
        var holder = "System.Nullable`1<" + kind.Runtime + ">";
        return kind.Optional ? new IrObject(0, holder) { Fields = { [new IrField(holder, "value")] = number } } : number;
    }

    /// <summary>What the compiled condition returns, or null where it throws.</summary>
    private static bool? Answer(MethodInfo condition, object?[] arguments)
    {
        try
        {
            return (bool)condition.Invoke(null, arguments)!;
        }
        catch (TargetInvocationException e) when (e.InnerException is DivideByZeroException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }
}
