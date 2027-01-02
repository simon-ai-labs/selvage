namespace Selvage.Backend.Lean;

/// <summary>
/// The exact types the signatures of a program name, each under a number of its own, and which of them converts to which without a cast (ADR-14). The model has no place for
/// them: there <c>Row[]</c> and <c>Cell[]</c> are arrays, and what <c>IEnumerable&lt;Row&gt;</c> holds is an object. Number 0 is a type nothing is known about.
/// </summary>
/// <remarks>
/// What a type of the assembly derives from comes from the DLL, and for one of the core library from the .NET the tool runs on. About the types of other assemblies it knows only that they are <c>object</c>,
/// and says no where it does not know. What it says is trusted.
/// </remarks>
public sealed class ProgramTypes
{
    public const string Sequence = "System.Collections.Generic.IEnumerable`1";
    public const string Comparer = "System.Collections.Generic.IEqualityComparer`1";
    public const string List = "System.Collections.Generic.List`1";
    public const string DefaultComparer = "System.Collections.Generic.EqualityComparer`1";
    public const string Function = "System.Func`";
    public const string Immutable = "System.Collections.Immutable.ImmutableArray`1";
    private const string Collection = "System.Collections.Generic.ICollection`1";
    private const string Indexed = "System.Collections.Generic.IList`1";
    public const string ReadOnlyCollection = "System.Collections.Generic.IReadOnlyCollection`1";
    public const string ReadOnlyIndexed = "System.Collections.Generic.IReadOnlyList`1";
    private const string Array = "[]";

    /// <summary>One of several types, where paths meet.</summary>
    private const string Either = "|";

    /// <summary>How deep type arguments are compared. A class can be a comparer of comparers of itself, and then the question has no end.</summary>
    private const int Depth = 4;

    /// <summary>More base types than this are not looked at. The tables of a DLL can say that a class derives from one of itself, and then there is no end.</summary>
    private const int Most = 200;

    /// <summary>What an array is as well, with the type of its entries.</summary>
    private static readonly string[] OfArray = [Indexed, Collection, ReadOnlyIndexed, ReadOnlyCollection, Sequence];

    /// <summary>What a type derives from, and which of its type arguments goes out (<c>true</c>) or in (<c>false</c>); <c>null</c> where it has to be the same.</summary>
    private sealed record Origin(IReadOnlyList<int> Bases, IReadOnlyList<bool?> Variances);

    /// <param name="Token">For a type of the assembly its token, for a type parameter one of the numbers below 0, otherwise 0.</param>
    private sealed record Named(string Name, int[] Arguments, bool IsReference, int Token);

    private readonly List<Named> types = [];
    private readonly Dictionary<string, int> numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Origin?> origins = new(StringComparer.Ordinal);
    private readonly HashSet<int> classes = [];
    private readonly Dictionary<int, int> queries = [];

    public ProgramTypes()
    {
        Object = Of("System.Object", true);
        Text = Of("System.String", true);
        Texts = ArrayOf(Text);
    }

    public int Count => types.Count;

    public int Object { get; }

    public int Text { get; }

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

    /// <summary>The type of the entries of an array, or 0. Of one of several arrays it is one of the types of their entries.</summary>
    public int EntryOf(int type) => ArgumentOf(type, Array);

    /// <summary>The first type argument of this generic type, or 0 for any other type.</summary>
    public int ArgumentOf(int type, string generic) => type == 0 ? 0 : Members(type).Select(t => types[t - 1] is { Arguments: [var argument, ..] } named && named.Name == generic ? argument : 0).Aggregate(Meet);

    /// <summary>The number of a type of the assembly, or 0 if nothing names it.</summary>
    public int OfClass(int token) => numbers.GetValueOrDefault(OfToken(token));

    /// <summary>For a type of the assembly its token, otherwise 0.</summary>
    public int TokenOf(int type) => types[type - 1].Token is var token && token >> 24 == (int)HandleKind.TypeDefinition ? token : 0;

    /// <summary>The name of a type as a signature writes it, without the assembly it comes from.</summary>
    /// <param name="own">The name of a type of the assembly by its token.</param>
    public string NameOf(int type, Func<int, string> own)
    {
        ArgumentNullException.ThrowIfNull(own);
        var named = types[type - 1];
        var arguments = named.Arguments.Select(a => NameOf(a, own)).ToList();
        return named.Token > 0 ? own(named.Token)
            : named.Name.StartsWith('[') ? arguments[0] + (named.Name == Array ? Array : $"[{new string(',', int.Parse(named.Name[1..^1], CultureInfo.InvariantCulture) - 1)}]")
            : named.Name[(named.Name.IndexOf(' ', StringComparison.Ordinal) + 1)..] + (arguments.Count == 0 ? "" : $"<{string.Join(',', arguments)}>");
    }

    /// <summary>The type parameter at this position of the generic type for which <see cref="Derives"/> is called.</summary>
    public int OfParameter(int at) => Of(-1 - at, true);

    /// <summary>What a type of the assembly derives from and which interfaces it names.</summary>
    /// <param name="variances">For a generic one what holds for each of its parameters.</param>
    public void Derives(int type, IReadOnlyList<int> from, bool isClass, params IReadOnlyList<bool?> variances)
    {
        origins[types[type - 1].Name] = new Origin(from, variances);
        if (isClass)
        {
            classes.Add(type);
        }
    }

    /// <summary>The class that stands for the queries with such a sequence as their type (ADR-75).</summary>
    public void Query(int type, int sequence)
    {
        Derives(type, [sequence], true);
        queries[sequence] = type;
    }

    /// <summary>What a place for such a sequence holds once a query was put there, or 0 if the program has no query of this type.</summary>
    public int WithQuery(int sequence) => queries.TryGetValue(sequence, out var query) ? Meet(query, sequence) : 0;

    /// <summary>Whether a value of the type can be a query.</summary>
    public bool IsQuery(int type) => type > 0 && Members(type).Any(t => SyntheticTokens.IsOfQuery(types[t - 1].Token));

    /// <summary>A value that has one of the two types.</summary>
    public int Meet(int one, int other) => one == other ? one
        : one == 0 || other == 0 ? 0 : Add(new Named(Either, [.. Members(one).Union(Members(other)).Order()], true, 0));

    /// <summary>Whether it is a class of the assembly, and no struct, interface or delegate.</summary>
    public bool IsClass(int type) => classes.Contains(type);

    /// <summary>Whether a value of the one type is known to be one of the other (ECMA-335 I.8.7, sources of the runtime).</summary>
    public bool Converts(int from, int to) => from > 0 && to > 0 && Members(from).All(f => Converts(f, to, Depth, maybe: false));

    /// <summary>
    /// Whether it may be one: C# knows the classes of other assemblies and converts some for which <see cref="Converts(int, int)"/> says no. No is an answer only where everything the value is one of is known.
    /// An array is one of the interfaces of .NET, and a DLL can name them under an assembly that is not looked at here.
    /// </summary>
    public bool MayConvert(int from, int to) => from == 0 || to == 0 || Members(from).All(f => Converts(f, to, Depth, maybe: true));

    /// <param name="maybe">What to say where the types do not tell.</param>
    private bool Converts(int from, int to, int depth, bool maybe) => from == to || (types[from - 1].IsReference && (depth == 0 ? maybe
        : to == Object || All(from).Any(t => t == to || (maybe && (OriginOf(types[t - 1].Name) is null || (types[t - 1].Name == Array && OriginOf(types[to - 1].Name) is null))) || Varies(types[t - 1], types[to - 1], depth - 1, maybe))));

    /// <summary>The same generic type with other arguments, or an array as one of its interfaces: that of a derived class is also one of the class.</summary>
    private bool Varies(Named from, Named to, int depth, bool maybe)
    {
        var ofArray = from.Name == Array && (to.Name == Array || OfArray.Contains(to.Name));
        bool? Out(int at) => ofArray ? true : OriginOf(from.Name)?.Variances.ElementAtOrDefault(at);
        return (ofArray || from.Name == to.Name) && from.Arguments.Length == to.Arguments.Length && from.Arguments.Zip(to.Arguments).Select((a, at) => (a.First, a.Second, Out: Out(at))).All(a => a.First == a.Second
            || (a.Out == true && Converts(a.First, a.Second, depth, maybe)) || (a.Out == false && Converts(a.Second, a.First, depth, maybe)));
    }

    /// <summary>What is known of the type with this name, whatever its arguments are; <c>null</c> for one of another assembly.</summary>
    private Origin? OriginOf(string name)
    {
        if (!origins.TryGetValue(name, out var origin))
        {
            origins[name] = origin = name.StartsWith('[') ? new Origin([Of("System.Array", true)], []) : OfCore(name);
        }

        return origin;
    }

    /// <summary>A type of the core library. The name of one of another assembly has a space in it, and any other name can stand in a DLL.</summary>
    private Origin? OfCore(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '`') && typeof(object).Assembly.GetType(name) is { } type
        ? new Origin([.. type.GetInterfaces().Append(type.BaseType).OfType<Type>().Select(Of)], [.. type.GetGenericArguments().Select(a => (a.GenericParameterAttributes & GenericParameterAttributes.VarianceMask) switch
        {
            GenericParameterAttributes.Covariant => true,
            GenericParameterAttributes.Contravariant => false,
            _ => (bool?)null,
        })]) : null;

    private int Of(Type type) => type.IsGenericParameter ? OfParameter(type.GenericParameterPosition) : type.IsArray ? ArrayOf(Of(type.GetElementType()!))
        : Of(Of((type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName!, !type.IsValueType), type.GetGenericArguments().Select(Of));

    /// <summary>The type and all it derives from. The table of an assembly can name a type as its own base, so each one counts once.</summary>
    private List<int> All(int type)
    {
        List<int> all = [type];
        for (var at = 0; at < all.Count && all.Count < Most; at++)
        {
            var from = types[all[at] - 1];
            all.AddRange((OriginOf(from.Name)?.Bases ?? []).Select(b => With(b, from.Arguments)).Where(t => t > 0).Except(all).ToList());
        }

        return all;
    }

    /// <summary>The type with these arguments in the place of the type parameters.</summary>
    private int With(int type, int[] arguments) => type == 0 ? 0 : types[type - 1] is var named && named.Token < 0
        ? arguments.ElementAtOrDefault(-1 - named.Token)
        : named.Arguments.Length == 0 ? type : Of(type, named.Arguments.Select(a => With(a, arguments)));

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
