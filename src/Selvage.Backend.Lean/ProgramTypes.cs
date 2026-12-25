namespace Selvage.Backend.Lean;

/// <summary>
/// The exact types the signatures of a program name, each under a number of its own, and which of them converts to which without a cast (ADR-14). The model has no place for
/// them: there <c>Row[]</c> and <c>Cell[]</c> are arrays, and what <c>IEnumerable&lt;Row&gt;</c> holds is an object. Number 0 is a type nothing is known about.
/// </summary>
/// <remarks>
/// It says no where it does not know: about the classes of other assemblies it knows only that they are <c>object</c>. What it says is trusted.
/// </remarks>
public sealed class ProgramTypes
{
    public const string Sequence = "System.Collections.Generic.IEnumerable`1";
    public const string Comparer = "System.Collections.Generic.IEqualityComparer`1";
    public const string List = "System.Collections.Generic.List`1";
    public const string DefaultComparer = "System.Collections.Generic.EqualityComparer`1";
    public const string Function = "System.Func`";
    private const string Collection = "System.Collections.Generic.ICollection`1";
    private const string Indexed = "System.Collections.Generic.IList`1";
    private const string ReadOnlyCollection = "System.Collections.Generic.IReadOnlyCollection`1";
    private const string ReadOnlyIndexed = "System.Collections.Generic.IReadOnlyList`1";
    private const string Array = "[]";

    /// <summary>One of several types, where paths meet.</summary>
    private const string Either = "|";

    /// <summary>How deep type arguments are compared. A class can be a comparer of comparers of itself, and then the question has no end.</summary>
    private const int Depth = 4;

    /// <summary>What an object of these types is as well, with the same type argument (sources of the runtime). An array is all of the first one.</summary>
    private static readonly Dictionary<string, string[]> Interfaces = new(StringComparer.Ordinal)
    {
        [List] = [Indexed, Collection, ReadOnlyIndexed, ReadOnlyCollection, Sequence],
        [Indexed] = [Collection, Sequence],
        [Collection] = [Sequence],
        [ReadOnlyIndexed] = [ReadOnlyCollection, Sequence],
        [ReadOnlyCollection] = [Sequence],
        [Sequence] = [],
        [DefaultComparer] = [Comparer],
        [Comparer] = [],
    };

    /// <param name="Token">For a type of the assembly its token, otherwise 0.</param>
    private sealed record Named(string Name, int[] Arguments, bool IsReference, int Token);

    private readonly List<Named> types = [];
    private readonly Dictionary<string, int> numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<int, IReadOnlyList<int>> bases = [];
    private readonly HashSet<int> classes = [];
    private readonly HashSet<int> delegates = [];

    public ProgramTypes()
    {
        Object = Of("System.Object", true);
        Texts = ArrayOf(Of("System.String", true));
    }

    public int Count => types.Count;

    public int Object { get; }

    /// <summary>The array of strings.</summary>
    public int Texts { get; }

    /// <summary>The number of a type of another assembly or of a primitive one. A generic one has no arguments yet.</summary>
    public int Of(string name, bool isReference) => Add(new Named(name, [], isReference, 0));

    /// <summary>The number of a type of the assembly.</summary>
    public int Of(int token, bool isReference) => Add(new Named(OfToken(token), [], isReference, token));

    /// <summary>The generic type with these arguments.</summary>
    public int Of(int generic, IEnumerable<int> arguments) => generic == 0 ? 0 : Add(types[generic - 1] with { Arguments = [.. arguments], Token = 0 });

    public int Of(string generic, params int[] arguments) => Add(new Named(generic, arguments, true, 0));

    public int ArrayOf(int entry) => Of(Array, entry);

    /// <summary>The type of the entries of an array, or 0.</summary>
    public int EntryOf(int type) => type > 0 && types[type - 1] is { Name: Array } array ? array.Arguments[0] : 0;

    /// <summary>The number of a type of the assembly, or 0 if nothing names it.</summary>
    public int OfClass(int token) => numbers.GetValueOrDefault(OfToken(token));

    /// <summary>For a type of the assembly its token, otherwise 0.</summary>
    public int TokenOf(int type) => types[type - 1].Token;

    /// <summary>What a type of the assembly derives from and which interfaces it names.</summary>
    public void Derives(int type, IReadOnlyList<int> from, bool isClass, bool isDelegate)
    {
        bases[type] = from;
        if (isClass)
        {
            classes.Add(type);
        }

        if (isDelegate)
        {
            delegates.Add(type);
        }
    }

    /// <summary>A value that has one of the two types.</summary>
    public int Meet(int one, int other) => one == other ? one
        : one == 0 || other == 0 ? 0 : Add(new Named(Either, [.. Members(one).Union(Members(other)).Order()], true, 0));

    /// <summary>
    /// Whether every use of the type is followed: an array, a list, an interface or a comparer of <see cref="Interfaces"/>, a type of the assembly that is one of these, and a delegate.
    /// A variable of any other type can hold anything, and nothing is known about what is read from it.
    /// </summary>
    public bool IsFollowed(int type) => type > 0 && (Interfaces.ContainsKey(types[type - 1].Name) || types[type - 1].Name is Array or Either || delegates.Contains(type)
        || VarianceOf(types[type - 1], 0) is not null
        || (bases.ContainsKey(type) && All(type).Any(t => Interfaces.ContainsKey(types[t - 1].Name))));

    /// <summary>Whether a method that takes the one type can get the other: no unless both are known, if it takes a class of the assembly.</summary>
    public bool Takes(int parameter, int given) => !classes.Contains(parameter) || Converts(given, parameter);

    /// <summary>Whether a value of the one type is known to be one of the other (ECMA-335 I.8.7, sources of the runtime).</summary>
    public bool Converts(int from, int to) => from > 0 && to > 0 && Members(from).All(f => Converts(f, to, Depth, maybe: false));

    /// <summary>
    /// Whether it may be one: C# knows the classes of other assemblies and converts some for which <see cref="Converts(int, int)"/> says no, such as a <c>HashSet</c> to one of its interfaces. No is an answer
    /// only where all types are known.
    /// </summary>
    public bool MayConvert(int from, int to) => from == 0 || to == 0 || Members(from).All(f => Converts(f, to, Depth, maybe: true));

    /// <param name="maybe">What to say where the types do not tell.</param>
    private bool Converts(int from, int to, int depth, bool maybe) => from == to || (types[from - 1].IsReference && (depth == 0 ? maybe
        : to == Object || All(from).Any(t => t == to || (maybe && !(IsKnown(t) && IsKnown(to))) || Varies(types[t - 1], types[to - 1], depth - 1, maybe))));

    /// <summary>Whether everything the type converts to is known, apart from its type arguments.</summary>
    private bool IsKnown(int type) => type == Object || bases.ContainsKey(type) || Interfaces.ContainsKey(types[type - 1].Name) || types[type - 1].Name == Array || VarianceOf(types[type - 1], 0) is not null;

    /// <summary>The same generic type with other arguments, or an array as one of its interfaces: that of a derived class is also one of the class.</summary>
    private bool Varies(Named from, Named to, int depth, bool maybe)
    {
        var ofArray = from.Name == Array && (to.Name == Array || Interfaces[List].Contains(to.Name));
        return (ofArray || from.Name == to.Name) && from.Arguments.Length == to.Arguments.Length && from.Arguments.Zip(to.Arguments).Select((a, at) => (a.First, a.Second, At: at)).All(a => a.First == a.Second
            || ((ofArray || VarianceOf(from, a.At) == true) && Converts(a.First, a.Second, depth, maybe))
            || (!ofArray && VarianceOf(from, a.At) == false && Converts(a.Second, a.First, depth, maybe)));
    }

    /// <summary>Whether a type argument goes out (<c>true</c>) or in (<c>false</c>); <c>null</c> where it has to be the same.</summary>
    private static bool? VarianceOf(Named type, int at)
        => type.Name.StartsWith(Function, StringComparison.Ordinal) ? at == type.Arguments.Length - 1
            : type.Name.StartsWith("System.Action", StringComparison.Ordinal) || type.Name == Comparer ? false
            : type.Name is Sequence or ReadOnlyCollection or ReadOnlyIndexed ? true : null;

    /// <summary>The type and all it derives from. The table of an assembly can name a type as its own base, so each one counts once.</summary>
    private List<int> All(int type)
    {
        List<int> all = [type];
        for (var at = 0; at < all.Count; at++)
        {
            var from = types[all[at] - 1];
            all.AddRange(bases.GetValueOrDefault(all[at], []).Concat(Interfaces.GetValueOrDefault(from.Name, []).Select(i => Of(i, from.Arguments))).Where(t => t > 0).Except(all).ToList());
        }

        return all;
    }

    private int[] Members(int type) => types[type - 1].Name == Either ? types[type - 1].Arguments : [type];

    private static string OfToken(int token) => token.ToString("X8", CultureInfo.InvariantCulture);

    private int Add(Named type)
    {
        if (type.Arguments.Contains(0))
        {
            return 0;
        }

        var key = $"{(type.IsReference ? "" : "value ")}{type.Name}<{string.Join(',', type.Arguments)}>";
        if (numbers.TryAdd(type.Token == 0 ? key : type.Name, types.Count + 1))
        {
            types.Add(type);
        }

        return numbers[type.Token == 0 ? key : type.Name];
    }
}
