using System.Reflection.Emit;

namespace Selvage.Tests;

/// <summary>
/// The bodies of the trial <c>proofs/Selvage/Program/ConformanceSequences.lean</c> (ADR-70) on the .NET runtime beside <c>System.Linq</c>. Lean proves what these bytes
/// do in the model; that they do what LINQ does is an assumption, and this is its check.
/// </summary>
[TestClass]
public sealed partial class SequenceTrialTests // issue 566
{
    /// <summary>The object the described <c>Where</c> makes.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1051", Justification = "The described IL reads and writes these fields.")]
    public sealed class Query(int[]? source, Func<int, bool>? condition)
    {
        public int[]? Source = source;
        public Func<int, bool>? Condition = condition;
    }

    private static readonly string Library = Path.Combine(Repo.Root, "proofs", "Selvage", "Program");

    private static readonly Dictionary<int, OpCode> Codes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => (int)(ushort)o.Value);

    private static readonly Func<List<int>?, Func<int, bool>?, int> Count = Load<Func<List<int>?, Func<int, bool>?, int>>("countBody", typeof(int), typeof(int), typeof(int));

    private static readonly Func<int[]?, Func<int, bool>?, Query> Where = Load<Func<int[]?, Func<int, bool>?, Query>>("whereBody");

    private static readonly Func<Query, int[]> ToArray = Load<Func<Query, int[]>>("toArrayBody",
        typeof(int[]), typeof(Func<int, bool>), typeof(int), typeof(int), typeof(int), typeof(int[]), typeof(int[]), typeof(int));

    [GeneratedRegex(@"def (\w+Body) : List Nat := \[([^\]]*)\]")]
    private static partial Regex Bodies();

    /// <summary>The bytes of a body as Lean has them; only the tokens become those of the real methods.</summary>
    private static T Load<T>(string name, params Type[] locals)
        where T : Delegate
    {
        var text = File.ReadAllText(Path.Combine(Library, "ConformanceSequences.lean"));
        var bytes = Bodies().Matches(text).Single(m => m.Groups[1].Value == name).Groups[2].Value.Split(',')
            .Select(b => byte.Parse(b.Trim().AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        var invoke = typeof(T).GetMethod("Invoke")!;
        var method = new DynamicMethod(name, invoke.ReturnType, invoke.GetParameters().Select(p => p.ParameterType).ToArray(), typeof(SequenceTrialTests).Module, true);
        var info = method.GetDynamicILInfo();
        var code = bytes[((bytes[0] & 3) == 2 ? 1 : 12)..];
        for (var at = 0; at < code.Length;)
        {
            var op = Codes[code[at] == 0xFE ? 0xFE00 | code[at + 1] : code[at]];
            at += op.Size;
            if (op.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType)
            {
                BitConverter.TryWriteBytes(code.AsSpan(at), Token(info, BitConverter.ToInt32(code, at)));
            }

            at += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineVar => 1,
                OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType => 4,
                _ => throw new InvalidDataException($"{op} is not expected in {name}."),
            };
        }

        var signature = SignatureHelper.GetLocalVarSigHelper();
        signature.AddArguments(locals, null, null);
        info.SetLocalSignature(signature.GetSignature());
        info.SetCode(code, 8);
        return method.CreateDelegate<T>();
    }

    private static int Token(DynamicILInfo info, int token) => token switch
    {
        5 => info.GetTokenFor(typeof(Query).GetConstructors().Single().MethodHandle),
        31 => info.GetTokenFor(typeof(Func<int, bool>).GetMethod("Invoke")!.MethodHandle, typeof(Func<int, bool>).TypeHandle),
        32 => info.GetTokenFor(typeof(ArgumentNullException).GetConstructor([])!.MethodHandle),
        33 => info.GetTokenFor(typeof(List<int>).GetProperty("Count")!.GetMethod!.MethodHandle, typeof(List<int>).TypeHandle),
        34 => info.GetTokenFor(typeof(List<int>).GetProperty("Item")!.GetMethod!.MethodHandle, typeof(List<int>).TypeHandle),
        40 => info.GetTokenFor(typeof(int).TypeHandle),
        41 => info.GetTokenFor(typeof(Array).GetMethod("Empty")!.MakeGenericMethod(typeof(int)).MethodHandle),
        51 => info.GetTokenFor(typeof(Query).GetField("Source")!.FieldHandle),
        52 => info.GetTokenFor(typeof(Query).GetField("Condition")!.FieldHandle),
        _ => throw new InvalidDataException($"Token {token} is not known."),
    };

    /// <summary>Everything a caller can see: the calls of the condition in their order, the result or the exception, and the source afterwards.</summary>
    private static string See<TSource>(TSource? source, string condition, Func<TSource?, Func<int, bool>?, object> run)
        where TSource : class, IList<int>
    {
        var calls = new List<int>();
        Func<int, bool> Noted(Func<int, bool> answer) => x =>
        {
            calls.Add(x);
            return answer(x);
        };
        bool Change(int x)
        {
            source![source.Count - 1] = -1;
            return x > 0;
        }

        Func<int, bool>? asked = condition switch
        {
            "null" => null,
            "positive" => Noted(x => x > 0),
            "throws" => Noted(x => x > 0 ? true : throw new InvalidOperationException()),
            _ => Noted(Change),
        };
        string end;
        try
        {
            end = run(source, asked) is var value && value is int[] array ? $"[{string.Join(", ", array)}]{(ReferenceEquals(array, Array.Empty<int>()) ? " empty" : "")}" : $"{value}";
        }
        catch (Exception e) when (e is ArgumentNullException or InvalidOperationException)
        {
            end = e.GetType().Name;
        }

        return $"called {string.Join(", ", calls)}; {end}; source {(source is null ? "null" : string.Join(", ", source))}";
    }

    private static readonly int[]?[] Sources = [null, [], [1], [-1], [3, -1, 4], [1, 2, 3], [-5, 0, int.MinValue], [int.MaxValue, 1, -1, 1, 1]];

    private static readonly string[] Conditions = ["null", "positive", "throws", "writes"];

    private static void Alike<TSource>(Func<int[], TSource> make, Func<TSource?, Func<int, bool>?, object> trial, Func<TSource?, Func<int, bool>?, object> linq)
        where TSource : class, IList<int>
    {
        foreach (var source in Sources)
        {
            foreach (var condition in Conditions)
            {
                Assert.AreEqual(See(source is null ? null : make(source), condition, linq), See(source is null ? null : make(source), condition, trial),
                    $"[{(source is null ? "null" : string.Join(", ", source))}], {condition}");
            }
        }
    }

    [TestMethod]
    public void CountOfAListIsCountOfLinq() => Alike(s => s.ToList(), (s, c) => Count(s, c), (s, c) => s!.Count(c!));

    [TestMethod]
    public void WhereAndToArrayOfAnArrayAreThoseOfLinq()
        => Alike(s => s.ToArray(), (s, c) => ToArray(Where(s, c)), (s, c) => s!.Where(c!).ToArray());

    /// <summary>A query that is not read calls nothing; one that is read twice calls twice, and the second reading sees the source as it is then.</summary>
    [TestMethod]
    public void AQueryCallsTheConditionWhenItIsRead()
    {
        static string Read(Func<int[], Func<int, bool>, Func<int[]>> make)
        {
            var calls = new List<int>();
            int[] source = [1, -1];
            var read = make(source, x => { calls.Add(x); return x > 0; });
            var before = calls.Count;
            var first = read();
            source[1] = 5;
            return $"{before}; {string.Join(", ", first)}; {string.Join(", ", read())}; {string.Join(", ", calls)}";
        }

        Assert.AreEqual("0; 1; 1, 5; 1, -1, 1, 5", Read((s, c) => s.Where(c).ToArray));
        Assert.AreEqual("0; 1; 1, 5; 1, -1, 1, 5", Read((s, c) =>
        {
            var query = Where(s, c);
            return () => ToArray(query);
        }));
    }

    [TestMethod]
    public void TheConstructorOfTheQueryStoresBoth()
    {
        var query = new Query(null, null);
        int[] source = [1];
        Func<int, bool> condition = x => x > 0;
        Load<Action<Query, int[], Func<int, bool>>>("queryBody")(query, source, condition);
        Assert.AreSame(source, query.Source);
        Assert.AreSame(condition, query.Condition);
    }

    /// <summary>CI compiles the trial, and no project of a user does: the packages leave out every file named <c>Conformance*</c>, and no file of the library imports one.</summary>
    [TestMethod]
    public void CiCompilesTheTrialAndNoUserDoes()
    {
        const string import = "import Selvage.Program.ConformanceSequences";
        var importing = Directory.EnumerateFiles(Path.Combine(Repo.Root, "proofs", "Selvage"), "*.lean", SearchOption.AllDirectories)
            .Append(Path.Combine(Repo.Root, "proofs", "Selvage.lean")).Where(f => File.ReadLines(f).Contains(import)).Select(Path.GetFileName);
        Assert.AreEqual("Conformance.lean", string.Join(", ", importing));
        Assert.Contains("Selvage.Program.Conformance", File.ReadAllText(Path.Combine(Repo.Root, "eng", "acceptance", "run.sh")));
    }
}
