namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the runtime can load a type together with what is in the types of other assemblies it is built on (ADR-14, decision 10). A later version of a library can have one more abstract method, a method that is sealed now
/// or another constraint; the DLL is the same, and every call that needs its type throws.
/// </summary>
/// <remarks>
/// The rules are those of the loader (sources of .NET 11.0.0: <c>methodtablebuilder.cpp</c>, <c>methodtable.cpp</c>, <c>typedesc.cpp</c>, <c>siginfo.cpp</c>, <c>class.cpp</c>). The methods of a generic type are looked at once, with its
/// type parameters in the place of the arguments; whatever they stand for meets the constraints they have. What it is built on, its interfaces and what its structs hold are looked at again with every arguments it stands with.
/// The types of .NET itself count as loaded, the arguments they stand with do not.
/// </remarks>
internal sealed partial class ReferencedAssemblies
{
    /// <summary>More base classes and interfaces than any type has. The tables can name a type as its own base, with ever larger type arguments.</summary>
    private const int MostParents = 1000;

    /// <summary>The most dimensions an array can have.</summary>
    private const int MostDimensions = 32;

    /// <summary>How deep the type arguments are compared when one type is looked for among the interfaces of another one.</summary>
    private const int MostDepth = 20;

    /// <summary>How often a generic type can need itself with ever larger type arguments.</summary>
    private const int MostOfAType = 8;

    /// <summary>
    /// The most types that need each other in a row. The runtime loads the class in a type argument inside of the type with the argument, too. .NET 11.0.1 loaded 20 000 of them on a stack of 8 MB, and
    /// 1000 on one of 1 MB, as a thread can have it, where it ended the process with 3000. Structs and interfaces need more of it, see <see cref="MostNestedInARow"/>; base classes too, but there are fewer than <see cref="MostSteps"/>.
    /// </summary>
    private const int MostInARow = 1000;

    /// <summary>
    /// How many structs and interfaces of the DLL and of libraries can be among them, structs also by way of static fields and type arguments. The runtime loads each of them inside the one before. On a stack of 1 MB, .NET 11.0.1 loaded
    /// 300 structs, or 465 interfaces with the next one as their base interface, and ended the process with 480. A generic struct that names itself with its five type parameters in all their orders needs 120. For fields of an object,
    /// where it lays one out inside the other, <see cref="MostSteps"/> counts.
    /// </summary>
    private const int MostNestedInARow = 200;

    /// <summary>From how many types one can be put together, as <c>List&lt;int[]&gt;</c> is from three. Its name is written out to compare it, and a few classes that double a type argument make it longer than the memory.</summary>
    private const int MostInOne = 1000;

    /// <summary>How many types a method can need, those counted twice that are looked at twice. A few structs that name each other with their type parameters in other orders make more of them than fit into the memory.</summary>
    private const int MostOfAMethod = 5000;

    private const MethodAttributes VirtualStatic = MethodAttributes.Virtual | MethodAttributes.Static;

    /// <summary>The way out as soon as something speaks against a type: its name and why, as the end of a sentence.</summary>
    private sealed class NotLoaded(string reason) : Exception(reason);

    /// <summary>A type with its type arguments, the same wherever it is written.</summary>
    /// <param name="Form">What tells it from other types, but for its parts.</param>
    /// <param name="Parts">The type arguments, or what an array or an address is made of.</param>
    private sealed record Shape(string Form, ImmutableArray<Shape> Parts)
    {
        /// <summary>The type an assembly declares; none for an array, an address or a type parameter.</summary>
        public Declared? Type { get; init; }

        /// <summary>The type parameter it is.</summary>
        public (Module Module, GenericParameterHandle Handle)? Variable { get; init; }

        /// <summary>How many types it is put together from. This stands in front of the key: a type that is too large gets none.</summary>
        public int Count { get; } = Counted(Parts);

        /// <summary>Two shapes with the same key are the same type.</summary>
        public string Key { get; } = Parts.IsEmpty ? Form : $"{Form}<{string.Join(", ", Parts.Select(p => p.Key))}>";

        public TypeDefinition Definition => Type!.Value.Definition;

        public Module Module => Type!.Value.Module;

        public MetadataReader Md => Module.Md;

        public bool IsInterface => Type is { } type && (type.Definition.Attributes & TypeAttributes.Interface) != 0;

        public bool IsAbstract => Type is { } type && (type.Definition.Attributes & TypeAttributes.Abstract) != 0;

        public bool IsValue => Type is { } type && ReferencedAssemblies.IsValue(type);

        public override string ToString() => Type is { } type ? Name(type) : Variable is { } at ? at.Module.Md.GetString(at.Module.Md.GetGenericParameter(at.Handle).Name) : Form[0] == '[' ? $"{Parts[0]}{Form.Split(';')[0]}" : Parts.IsEmpty ? Form : $"{Form}<{string.Join(", ", Parts)}>";

        private static int Counted(ImmutableArray<Shape> parts)
            => 1 + parts.Sum(p => (long)p.Count) is var count && count <= MostInOne ? (int)count : throw new NotLoaded($"a type that is put together from more than {MostInOne} types");
    }

    /// <summary>What the type parameters in a signature stand for.</summary>
    /// <param name="OfMethod">Those of the method; none where only their number counts.</param>
    private readonly record struct Place(ImmutableArray<Shape> OfType, ImmutableArray<Shape> OfMethod);

    /// <summary>A virtual method in the class or interface it stands in.</summary>
    private readonly record struct Slot(Shape Owner, MethodDefinitionHandle Handle)
    {
        public MethodDefinition Method => Owner.Md.GetMethodDefinition(Handle);

        public MethodAttributes Attributes => Method.Attributes;

        public bool Has(MethodAttributes flag) => (Attributes & flag) != 0;

        public string Name => Owner.Md.GetString(Method.Name);

        public string Key => $"{Owner.Key}::{MetadataTokens.GetRowNumber(Handle)}";

        public override string ToString() => $"{Owner}::{Name}";
    }

    /// <summary>What two methods in one place have in common: all but the result, and the result.</summary>
    private readonly record struct Signed(string Parameters, Shape Returns)
    {
        public bool IsSame(Signed other) => Parameters == other.Parameters && Returns.Key == other.Returns.Key;
    }

    /// <summary>A row of the table <c>MethodImpl</c> (ECMA-335 II.22.27): the method of the type, and the one in whose place it stands.</summary>
    private readonly record struct Row(Slot Body, Slot Declaration);

    /// <summary>A place for a virtual method in a class.</summary>
    /// <param name="Named">The last method that took it by its name. Its attributes say who can override it.</param>
    /// <param name="Built">The one in it when the runtime asks whether every method has code.</param>
    /// <param name="Runs">The one that runs in the end.</param>
    private readonly record struct Entry(Slot Named, Slot Built, Slot Runs);

    /// <summary>What is known to load, by its key, with how many types at most need each other in a row from there on, itself included, and how many of them are structs or interfaces of the DLL or of a library.</summary>
    private readonly Dictionary<string, (int Types, int Nested)> loaded = [];

    /// <summary>The structs of which it is known that they do not need themselves, with how many of them hold each other.</summary>
    private readonly Dictionary<string, int> ended = [];

    /// <summary>What the definitions of the types of the DLL and of libraries need, by their place.</summary>
    private readonly Dictionary<string, (List<Shape> Once, List<Shape> Always)> defined = [];
    private readonly Dictionary<string, (Shape? Base, List<Shape> Interfaces)> parents = [];
    private readonly Dictionary<string, List<Shape>> interfaces = [];
    private readonly Dictionary<string, ILookup<string, Slot>> virtuals = [];
    private readonly Dictionary<string, List<Row>> rows = [];
    private readonly Dictionary<string, List<Entry>> tables = [];

    /// <summary>The place a virtual method has in the class that declares it, and in all below. A row gives it further ones.</summary>
    private readonly Dictionary<(string Class, MethodDefinitionHandle Method), int> firsts = [];

    private readonly Dictionary<string, Signed> signatures = [];

    /// <summary>How many types were looked at for the current question.</summary>
    private int looked;

    /* Questions */

    /// <summary>Why the runtime cannot load a type of the DLL: the name of a type and what is wrong with it; null if nothing speaks against it.</summary>
    public string? Unloaded(TypeDefinitionHandle type) => Ask(r => r.Unloaded(() => [Open(new(r.own, type, null))]));

    /// <summary>The same for all types that a method of the DLL names: in its signature and its variables, and with the instructions.</summary>
    /// <param name="locals">The token for the variables; 0 for none.</param>
    /// <param name="tokens">The types and members that the instructions and handlers name.</param>
    public string? Unloaded(MethodDefinitionHandle method, int locals, IEnumerable<EntityHandle> tokens)
        => Ask(r => r.Unloaded(() => r.Named(method).Concat(locals == 0 ? [] : r.md.GetStandaloneSignature((StandaloneSignatureHandle)MetadataTokens.EntityHandle(locals)).DecodeLocalSignature(new Shapes(r, r.own), default))
            .Concat(tokens.SelectMany(r.Named))));

    private string? Unloaded(Func<IEnumerable<Shape>> needed)
    {
        var needs = new Dictionary<string, (Shape Type, List<Shape> Next)>();
        looked = 0;
        try
        {
            var first = needed().ToList();
            var open = new Stack<(Shape Type, ImmutableDictionary<string, Growth> Around)>(first.Select(t => (t, ImmutableDictionary<string, Growth>.Empty)));
            while (open.TryPop(out var at))
            {
                if (!loaded.ContainsKey(at.Type.Key) && !needs.ContainsKey(at.Type.Key))
                {
                    var around = at.Around.SetItem(at.Type.Form, at.Around.GetValueOrDefault(at.Type.Form).With(at.Type));
                    if (around[at.Type.Form].Times > MostOfAType)
                    {
                        throw new NotLoaded($"{at.Type}, which needs itself with ever larger type arguments");
                    }

                    RequireFew();
                    needs[at.Type.Key] = (at.Type, Load(at.Type));
                    needs[at.Type.Key].Next.ForEach(t => open.Push((t, around)));
                }
            }

            RequireShort(first, needs);
        }
        catch (NotLoaded e)
        {
            return e.Message;
        }

        return null;
    }

    /// <summary>Counts a further type and requires that they are not too many.</summary>
    private void RequireFew()
    {
        if (++looked > MostOfAMethod)
        {
            throw new NotLoaded($"more than {MostOfAMethod} types");
        }
    }

    /// <summary>
    /// Requires that not too many types need each other in a row, by the longest way from one to the next, whatever the runtime loads first. Those that need each other in a circle all count (the algorithm of Tarjan: they are found
    /// together, after everything behind them).
    /// </summary>
    /// <param name="needs">All types that are not known to load yet, with those that each one needs. Afterwards they are.</param>
    private void RequireShort(List<Shape> first, Dictionary<string, (Shape Type, List<Shape> Next)> needs)
    {
        var numbers = new Dictionary<string, int>();
        var found = new Stack<string>();

        // Gives back the lowest number of a type that this one leads back to, if it is not known to load.
        int Visit(Shape type, int before)
        {
            if (loaded.ContainsKey(type.Key))
            {
                return int.MaxValue;
            }

            if (numbers.TryGetValue(type.Key, out var number))
            {
                return number;
            }

            if (before == MostInARow)
            {
                throw new NotLoaded($"{type}, which belongs to a chain of more than {MostInARow} types");
            }

            numbers[type.Key] = number = numbers.Count;
            found.Push(type.Key);
            var lowest = number;
            foreach (var next in needs[type.Key].Next)
            {
                lowest = Math.Min(lowest, Visit(next, before + 1));
            }

            if (lowest == number)
            {
                List<string> circle = [];
                do
                {
                    circle.Add(found.Pop());
                }
                while (circle[^1] != type.Key);
                var behind = circle.SelectMany(k => needs[k].Next).Select(t => loaded.GetValueOrDefault(t.Key)).ToList();
                var (types, nested) = (circle.Count + behind.Select(b => b.Types).DefaultIfEmpty().Max(), circle.Count(k => needs[k].Type is var member && (member.IsValue || member.IsInterface) && IsLookedAt(member)) + behind.Select(b => b.Nested).DefaultIfEmpty().Max());
                if (nested > MostNestedInARow)
                {
                    throw new NotLoaded($"{type}, which belongs to a chain of more than {MostNestedInARow} structs or interfaces");
                }

                circle.ForEach(k => loaded[k] = types <= MostInARow ? (types, nested) : throw new NotLoaded($"{type}, which belongs to a chain of more than {MostInARow} types"));
            }

            return lowest;
        }

        first.ForEach(t => Visit(t, 0));
    }

    /// <summary>Whether what the type needs is looked at. The types of .NET count as loaded.</summary>
    private static bool IsLookedAt(Shape type) => type.Type is { } declared && declared.Module.Where != OfNet;

    /// <summary>
    /// How often a type with the same name came on the way with more type arguments in it than ever before. If that never ends, the runtime loads them until its memory or its stack ends. Many different types can each stand in the same
    /// generic one without that.
    /// </summary>
    private readonly record struct Growth(int Times, long Largest)
    {
        public Growth With(Shape type) => type.Count > Largest ? new(Times + 1, type.Count) : this;
    }

    /// <summary>Looks at a type and gives back those that have to load with it.</summary>
    private List<Shape> Load(Shape type)
    {
        List<Shape> needed = [.. type.Parts];
        if (type.Type is not null)
        {
            RequireSatisfied(type);
            if (IsLookedAt(type))
            {
                needed.AddRange(Needed(type));
                RequirePlaces(type);
            }

            RequireFit(type);
        }
        else if (type.Form.StartsWith('['))
        {
            // One dimension more than commas, between two brackets.
            if (type.Form.Split(';')[0].Length > MostDimensions + 1)
            {
                throw new NotLoaded($"an array with more than {MostDimensions} dimensions");
            }

            if (Plain(type.Parts[0]) is var entry && IsRefStruct(entry))
            {
                throw new NotLoaded($"{type}, an array of {entry}, which is a ref struct in {entry.Module.Where}");
            }
        }

        return needed;
    }

    /// <summary>What a type of the DLL or of a library needs: what its definition does, with its type arguments and with its own type parameters.</summary>
    private IEnumerable<Shape> Needed(Shape type)
    {
        if (!defined.TryGetValue(type.Form, out var known))
        {
            defined[type.Form] = known = Define(Open(type.Type!.Value));
        }

        RequireApart(type);
        RequireEnd(type, []);
        // The definition is looked at before, as the last ones here: a message that names type parameters says more.
        return known.Always.Select(n => Put(n, type)).Concat(known.Once).Concat(known.Always);
    }

    /// <summary>The types a token of an instruction names. No method of the DLL that is looked at has type parameters, and none stands in a generic type.</summary>
    private IEnumerable<Shape> Named(EntityHandle token)
    {
        var shapes = new Shapes(this, own);
        static IEnumerable<Shape> Signed(MethodSignature<Shape> signature) => signature.ParameterTypes.Append(signature.ReturnType);
        switch (token.Kind)
        {
            case HandleKind.MethodDefinition:
                var method = md.GetMethodDefinition((MethodDefinitionHandle)token);
                return Signed(method.DecodeSignature(shapes, new(Open(new(own, method.GetDeclaringType(), null)).Parts, []))).Prepend(Open(new(own, method.GetDeclaringType(), null)));
            case HandleKind.FieldDefinition:
                var field = md.GetFieldDefinition((FieldDefinitionHandle)token);
                return [Open(new(own, field.GetDeclaringType(), null)), field.DecodeSignature(shapes, default)];
            case HandleKind.MethodSpecification:
                var specification = md.GetMethodSpecification((MethodSpecificationHandle)token);
                return Named(specification.Method).Concat(specification.DecodeSignature(shapes, default));
            case HandleKind.MemberReference:
                var member = md.GetMemberReference((MemberReferenceHandle)token);
                // For a method with a variable number of arguments.
                var parent = member.Parent.Kind == HandleKind.MethodDefinition ? Open(new(own, md.GetMethodDefinition((MethodDefinitionHandle)member.Parent).GetDeclaringType(), null)) : Of(own, member.Parent, default);
                var place = new Place(parent.Type is null ? [] : parent.Parts, []);
                return (member.GetKind() == MemberReferenceKind.Field ? [member.DecodeFieldSignature(shapes, place)] : Signed(member.DecodeMethodSignature(shapes, place))).Prepend(parent);
            default:
                return [Of(own, token, default)];
        }
    }

    /* Types */

    private static string Name(Declared type)
    {
        var (reader, definition) = (type.Module.Md, type.Definition);
        var name = reader.GetString(definition.Name);
        return !definition.GetDeclaringType().IsNil ? $"{Name(type with { Type = definition.GetDeclaringType() })}/{name}" : definition.Namespace.IsNil ? name : $"{reader.GetString(definition.Namespace)}.{name}";
    }

    private static Shape Of(Declared type, ImmutableArray<Shape> arguments) => new($"{type.Module.Number}#{MetadataTokens.GetRowNumber(type.Type)}", arguments) { Type = type };

    /// <summary>The type with its own type parameters as the arguments.</summary>
    private static Shape Open(Declared type) => Of(type, Variables(type.Module, type.Definition.GetGenericParameters()));

    private static ImmutableArray<Shape> Variables(Module module, GenericParameterHandleCollection parameters)
        => [.. parameters.Select(p => new Shape($"!{module.Number}#{MetadataTokens.GetRowNumber(p)}", []) { Variable = (module, p) })];

    /// <summary>What stands in the definition of a type, with the arguments of the type in the place of its own type parameters.</summary>
    private static Shape Put(Shape inside, Shape type)
    {
        if (type.Parts.IsEmpty || inside.Parts.IsEmpty)
        {
            // The number in the row can be another one in a changed DLL, which is refused with the type itself.
            var place = inside.Variable is { } at && at.Module == type.Module ? type.Definition.GetGenericParameters().ToList().IndexOf(at.Handle) : -1;
            return place >= 0 && place < type.Parts.Length ? type.Parts[place] : inside;
        }

        return new(inside.Form, [.. inside.Parts.Select(p => Put(p, type))]) { Type = inside.Type };
    }

    private Shape Of(Module module, EntityHandle type, Place place) => type.Kind switch
    {
        HandleKind.TypeDefinition => new Shapes(this, module).GetTypeFromDefinition(module.Md, (TypeDefinitionHandle)type, 0),
        HandleKind.TypeReference => new Shapes(this, module).GetTypeFromReference(module.Md, (TypeReferenceHandle)type, 0),
        HandleKind.TypeSpecification => module.Md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(new Shapes(this, module), place),
        _ => throw new NotLoaded("a member of something that is no type"),
    };

    /// <summary>A type of the core library that signatures write as a number of their own.</summary>
    private static Shape Core(string name) => Core().Find("System", name) is { Kind: HandleKind.TypeDefinition } type ? Of(new Declared(Core(), (TypeDefinitionHandle)type, null), []) : throw new NotLoaded($"System.{name}, which .NET does not have");

    private static Module Core() => Framework.Value["System.Private.CoreLib"].Value;

    private static bool IsCore(Shape type, string name) => type.Type is { } declared && declared.Module == Core() && Core().Md.StringComparer.Equals(declared.Definition.Name, name) && Core().Md.StringComparer.Equals(declared.Definition.Namespace, "System");

    /// <summary>The type without what a compiler wrote around it for itself, such as the mark of <c>unmanaged</c>.</summary>
    private static Shape Plain(Shape type) => type.Form.StartsWith("mod", StringComparison.Ordinal) && type.Type is null ? Plain(type.Parts[1]) : type;

    /// <summary>The base class and the interfaces that the type itself names.</summary>
    private (Shape? Base, List<Shape> Interfaces) Parents(Shape type)
    {
        if (!parents.TryGetValue(type.Key, out var known))
        {
            var place = new Place(type.Parts, []);
            known = (type.Definition.BaseType.IsNil ? null : Of(type.Module, type.Definition.BaseType, place),
                [.. type.Definition.GetInterfaceImplementations().Select(i => Of(type.Module, type.Md.GetInterfaceImplementation(i).Interface, place))]);
            parents[type.Key] = known;
        }

        return known;
    }

    /// <summary>The class and those above it, the lowest first.</summary>
    private List<Shape> Classes(Shape type)
    {
        List<Shape> classes = [type];
        while (Parents(classes[^1]).Base is { } above)
        {
            classes.Add(above.Type is not null && classes.Count < MostSteps ? above : throw new NotLoaded($"{type}, whose base classes have no end"));
        }

        return classes;
    }

    /// <summary>All interfaces of a type, those of its base classes and of its interfaces included, and the type itself if it is one.</summary>
    private List<Shape> Interfaces(Shape type)
    {
        if (!interfaces.TryGetValue(type.Key, out var known))
        {
            var open = new Queue<Shape>(type.IsInterface ? [type] : Classes(type).SelectMany(c => Parents(c).Interfaces));
            var seen = new HashSet<string>();
            known = [];
            while (open.TryDequeue(out var at))
            {
                if (seen.Add(at.Key))
                {
                    known.Add(at.IsInterface && known.Count < MostParents ? at : throw new NotLoaded($"{type}, which implements {at}, no interface or one of too many"));
                    Parents(at).Interfaces.ForEach(open.Enqueue);
                }
            }

            interfaces[type.Key] = known;
        }

        return known;
    }

    /// <summary>What the definition of a type of the DLL or of a library asks for: the types it needs once, and those that it needs with every type arguments it stands with.</summary>
    private (List<Shape> Once, List<Shape> Always) Define(Shape type)
    {
        var (definition, place) = (type.Definition, new Place(type.Parts, []));
        List<Shape> once = [], needed = [];
        // It runs before the first method that has to do with a class of the library, as its base class or type argument, or calls one there. For what else the type is here is not asked.
        if (type.Module != own && type.Module.HasInitializer)
        {
            throw new NotLoaded($"{type} in {type.Module.Where}, which has a module initializer; it can run before the method and throw");
        }

        if (!definition.GetDeclaringType().IsNil)
        {
            once.Add(Open(type.Type!.Value with { Type = definition.GetDeclaringType() }));
        }

        RequireFlags(type);
        RequireLayout(type);
        var (parent, declared) = Parents(type);
        if (parent is not null)
        {
            RequireParent(type, parent);
            needed.Add(parent);
        }

        RequireFewMembers(type);

        needed.AddRange(declared);
        needed.AddRange(definition.GetGenericParameters().SelectMany(p => Asked(type.Module, p, place)).Select(Readable));

        // Those of a generic method load with the type, up to a level that does not ask yet whether they meet the constraints of others. That is asked here all the same.
        foreach (var method in definition.GetMethods().Select(type.Md.GetMethodDefinition).Where(m => m.GetGenericParameters().Count > 0))
        {
            var inMethod = place with { OfMethod = Variables(type.Module, method.GetGenericParameters()) };
            once.AddRange(method.GetGenericParameters().SelectMany(p => Asked(type.Module, p, inMethod)).Select(Readable));
        }

        // The type of a constant is never loaded.
        foreach (var field in definition.GetFields().Select(type.Md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Literal) == 0 && HoldsAValue(type.Md.GetBlobReader(f.Signature))))
        {
            var held = Plain(field.DecodeSignature(new Shapes(this, type.Module), place));
            if (IsRefStruct(held) && (!IsRefStruct(type) || (field.Attributes & FieldAttributes.Static) != 0))
            {
                throw new NotLoaded($"{type}, whose field {type.Md.GetString(field.Name)} holds {held}, a ref struct in {held.Module.Where}");
            }

            needed.Add(held);
        }

        if (once.Concat(needed).FirstOrDefault(n => !IsVisible(n, type)) is { } hidden)
        {
            throw new NotLoaded($"{type}, which needs {hidden} without access to it");
        }

        // A constraint, or the base of a type, can only be written with the type parameters around it.
        if (once.Concat(needed).FirstOrDefault(IsLoose) is { } loose)
        {
            throw new NotLoaded($"{type}, which needs {loose} with a type parameter that nothing declares");
        }

        RequireVariance(type);
        needed.AddRange(RequireMethods(type));
        return (once, needed);
    }

    /// <summary>Whether a type parameter of a method is in it that stands outside of every method.</summary>
    private static bool IsLoose(Shape type) => type.Form.StartsWith("!!", StringComparison.Ordinal) || type.Parts.Any(IsLoose);

    /// <summary>
    /// Requires that the interfaces a type names stay different ones with its type arguments (<c>InterfacesAmbiguityCheck</c>): with <c>I&lt;T&gt; : J&lt;T&gt;</c>, a type that names <c>I&lt;T&gt;</c> and <c>J&lt;string&gt;</c> does
    /// not load with <c>string</c>. C# asks that where the type is written, but an interface can get its base interface later. What only a base class names does not count.
    /// </summary>
    private void RequireApart(Shape type)
    {
        var seen = new HashSet<string>();
        if (!type.Parts.IsEmpty && Parents(Open(type.Type!.Value)).Interfaces.SelectMany(Interfaces).DistinctBy(i => i.Key).FirstOrDefault(i => !seen.Add(Put(i, type).Key)) is { } same)
        {
            throw new NotLoaded($"{type}, which implements {same} twice with these type arguments");
        }
    }

    /// <summary>
    /// Requires that the runtime does not need the layout of a struct while it works that layout out: that the struct does not hold one of its own type, also not in the field of another struct, and that it is in no type argument of a
    /// field whose layout has to be known (<c>ImmutableArray&lt;S?&gt;</c>). With other type arguments, that can also go on without an end.
    /// </summary>
    /// <param name="around">The structs whose layout needs this one, the outermost first.</param>
    /// <returns>How many structs hold each other in it.</returns>
    private int RequireEnd(Shape type, ImmutableList<Shape> around)
    {
        // The structs of .NET without type arguments hold only others of .NET.
        if (!type.IsValue || (type.Module.Where == OfNet && type.Parts.IsEmpty))
        {
            return 0;
        }

        if (ended.TryGetValue(type.Key, out var known))
        {
            return known;
        }

        if (around.Exists(t => t.Key == type.Key) || around.Add(type).Where(t => t.Form == type.Form).Aggregate(default(Growth), (g, t) => g.With(t)).Times > MostOfAType)
        {
            throw new NotLoaded($"{type}, which holds itself in a field of {around[^1]} in {around[^1].Module.Where}");
        }

        RequireFew();
        var (open, depth) = (Open(type.Type!.Value), 0);
        foreach (var field in type.Definition.GetFields().Select(type.Md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0))
        {
            var held = Held(open, field);
            foreach (var needed in LaidOut(held, open).Prepend(held))
            {
                depth = Math.Max(depth, RequireEnd(Plain(Put(needed, type)), around.Add(type)));
                if (Math.Max(depth, around.Count) >= MostSteps)
                {
                    // The runtime loads a struct in a field while it loads the type with the field. With some thousand in each other, its stack ends.
                    throw new NotLoaded($"{type}, which belongs to a chain of more than {MostSteps} structs");
                }
            }
        }

        return ended[type.Key] = depth + 1;
    }

    /// <summary>
    /// The structs among the type arguments of a struct in a field, which are laid out before it. The runtime leaves out the type that has the field, written with its own type parameters: it has a way of its own for that
    /// (<c>RecursiveFieldGenericHandling</c>), as for every class.
    /// </summary>
    private static IEnumerable<Shape> LaidOut(Shape held, Shape self)
        => held.IsValue ? held.Parts.Select(Plain).Where(p => p.IsValue && p.Key != self.Key).SelectMany(p => LaidOut(p, self).Prepend(p)) : [];

    private static void RequireParent(Shape type, Shape parent)
    {
        if (parent.Type is null || (parent.Definition.Attributes & (TypeAttributes.Interface | TypeAttributes.Sealed)) != 0)
        {
            throw new NotLoaded($"{type}, whose base class {parent} is sealed or none");
        }
    }

    /// <summary>The constraint itself. The runtime reads that of a generic interface byte by byte, and wrongly behind an array with several dimensions (<c>DoAccessibilityCheckForConstraintSignature</c>).</summary>
    private static Shape Readable(Shape constraint)
    {
        static bool IsRead(Shape part) => (!part.Form.StartsWith('[') || part.Form == "[]" || part.Type is not null) && part.Parts.All(IsRead);
        return !constraint.IsInterface || IsRead(constraint) ? constraint : throw new NotLoaded($"{constraint} as a constraint with an array of several dimensions, which .NET cannot read");
    }

    /// <summary>The types a type parameter asks for.</summary>
    private IEnumerable<Shape> Asked(Module module, GenericParameterHandle parameter, Place place)
        => module.Md.GetGenericParameter(parameter).GetConstraints().Select(c => Of(module, module.Md.GetGenericParameterConstraint(c).Type, place));

    /// <summary>Whether the signature of a field says that it holds a struct. The class of an object in a field is loaded when somebody makes one.</summary>
    private static bool HoldsAValue(BlobReader signature) => Kind(signature) == (int)SignatureTypeKind.ValueType;

    /// <summary>What a field of an object or a value holds. Of an object nothing but that it is one: its class can be one that is not there.</summary>
    private Shape Held(Shape type, FieldDefinition field) => Kind(type.Md.GetBlobReader(field.Signature)) switch
    {
        (int)SignatureTypeKind.Class or (int)SignatureTypeCode.SZArray or (int)SignatureTypeCode.Array => Core("Object"),
        (int)SignatureTypeCode.Pointer or (int)SignatureTypeCode.FunctionPointer => new("*", []),
        (int)SignatureTypeCode.ByReference => new("&", []),
        _ => Plain(field.DecodeSignature(new Shapes(this, type.Module), new(type.Parts, []))),
    };

    /// <summary>The kind of type in the signature of a field (ECMA-335 II.23.2.4), of a generic one whether it is a class.</summary>
    private static int Kind(BlobReader signature)
    {
        signature.ReadByte();
        var code = signature.ReadCompressedInteger();
        while (code is (int)SignatureTypeCode.RequiredModifier or (int)SignatureTypeCode.OptionalModifier)
        {
            signature.ReadCompressedInteger();
            code = signature.ReadCompressedInteger();
        }

        return code == (int)SignatureTypeCode.GenericTypeInstance ? signature.ReadCompressedInteger() : code;
    }

    private bool IsVisible(Shape type, Shape from) => (type.Type is not { } declared || (declared.Module == from.Module ? IsVisibleInside(declared, from) : IsVisible(declared, from.Module, outer => IsUnder(from, outer)))) && type.Parts.All(p => IsVisible(p, from));

    /// <summary>The same in one assembly, where only what is private or protected is closed: to all but the type it is nested in, what is nested there and, if it is protected, what derives from that.</summary>
    private bool IsVisibleInside(Declared type, Shape from)
    {
        if (type.Definition.GetDeclaringType() is not { IsNil: false } handle)
        {
            return true;
        }

        var outer = type with { Type = handle };
        return IsVisibleInside(outer, from) && ((type.Definition.Attributes & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.NestedPrivate => IsInside(from.Type!.Value, outer),
            TypeAttributes.NestedFamily or TypeAttributes.NestedFamANDAssem => IsInside(from.Type!.Value, outer) || IsUnder(from, outer),
            _ => true,
        });
    }

    private static bool IsInside(Declared type, Declared outer) => type.Type == outer.Type || (type.Definition.GetDeclaringType() is { IsNil: false } next && IsInside(type with { Type = next }, outer));

    /// <summary>Whether the type, or one around it, derives from the other one.</summary>
    private bool IsUnder(Shape type, Declared other)
        => Classes(type).Exists(c => c.Type == other) || (!type.Definition.GetDeclaringType().IsNil && IsUnder(Open(type.Type!.Value with { Type = type.Definition.GetDeclaringType() }), other));

    /* Type arguments */

    /// <summary>Requires that the type arguments meet the constraints of the type (<c>TypeVarTypeDesc::SatisfiesConstraints</c>).</summary>
    private void RequireSatisfied(Shape type)
    {
        var parameters = type.Definition.GetGenericParameters();
        if (parameters.Count != type.Parts.Length)
        {
            throw new NotLoaded($"{type}, which has another number of type parameters in {type.Module.Where}");
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            var (parameter, argument) = (type.Md.GetGenericParameter(parameters[i]), Plain(type.Parts[i]));
            // The type itself, with its own type parameters.
            if (argument.Variable is { } same && same == (type.Module, parameters[i]))
            {
                continue;
            }

            if (!IsTaken(argument, parameter.Attributes) || !Asked(type.Module, parameters[i], new(type.Parts, [])).All(c => Meets(argument, Plain(c))))
            {
                throw new NotLoaded($"{type}, whose type parameter {type.Md.GetString(parameter.Name)} does not take {argument} in {type.Module.Where}");
            }
        }
    }

    /// <summary>The constraints that are no types: <c>class</c>, <c>struct</c>, <c>new()</c> and, the other way round, <c>allows ref struct</c>.</summary>
    private bool IsTaken(Shape argument, GenericParameterAttributes asked)
        => ((asked & GenericParameterAttributes.ReferenceTypeConstraint) == 0 || IsReference(argument))
            && ((asked & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0 || IsStruct(argument))
            && ((asked & GenericParameterAttributes.DefaultConstructorConstraint) == 0 || argument.IsValue || IsStruct(argument) || IsMade(argument))
            && ((asked & GenericParameterAttributes.AllowByRefLike) != 0 || !CanBeRefStruct(argument));

    private static GenericParameterAttributes Flags(Shape variable) => variable.Variable is { } at ? at.Module.Md.GetGenericParameter(at.Handle).Attributes : 0;

    /// <summary>Everything the argument of a type parameter is known to be, by way of other type parameters as well.</summary>
    private List<Shape> Bounds(Shape variable)
    {
        List<Shape> bounds = [variable];
        for (var i = 0; i < bounds.Count; i++)
        {
            if (bounds[i].Variable is { } at)
            {
                bounds.AddRange(Asked(at.Module, at.Handle, Around(at.Module, at.Handle)).Select(Plain).Where(c => !bounds.Exists(b => b.Key == c.Key)).ToList());
            }
        }

        return bounds;
    }

    /// <summary>What type parameters mean in the constraint of one of them, which a type or a method declares.</summary>
    private static Place Around(Module module, GenericParameterHandle parameter)
    {
        var parent = module.Md.GetGenericParameter(parameter).Parent;
        var method = parent.Kind == HandleKind.MethodDefinition ? module.Md.GetMethodDefinition((MethodDefinitionHandle)parent) : default(MethodDefinition?);
        return new(Variables(module, module.Md.GetTypeDefinition(method?.GetDeclaringType() ?? (TypeDefinitionHandle)parent).GetGenericParameters()), method is { } of ? Variables(module, of.GetGenericParameters()) : []);
    }

    /// <summary>Whether it is no struct. The constraint <c>class</c> of another type parameter is not passed on.</summary>
    private bool IsReference(Shape type) => type.Variable is null ? !type.IsValue && !IsAddress(type)
        : (Flags(type) & GenericParameterAttributes.ReferenceTypeConstraint) != 0 || Bounds(type).Exists(IsClassAbove);

    /// <summary>
    /// The same where an entry or type argument is compared. A type parameter counts there only if it names a class itself (<c>TypeVarTypeDesc::ConstrainedAsObjRef</c>); with one that it has from another type parameter
    /// (<c>where T : U where U : Class</c>), the runtime ends the process.
    /// </summary>
    private bool IsClass(Shape type) => IsReference(type)
        && (type.Variable is not { } at || (Flags(type) & GenericParameterAttributes.ReferenceTypeConstraint) != 0 || Asked(at.Module, at.Handle, Around(at.Module, at.Handle)).Select(Plain).Any(IsClassAbove));

    /// <summary>Whether a constraint says that the type argument is a class.</summary>
    private static bool IsClassAbove(Shape asked) => asked.Variable is null && !asked.IsInterface && !asked.IsValue && !IsCore(asked, "Object") && !IsCore(asked, "ValueType") && !IsCore(asked, "Enum");

    [Verify]
    private static bool IsAddress(Shape type)
    {
        Spec.Requires(type is not null);
        Spec.Ensures((bool r) => r == (type.Form == "&" || type.Form == "*" || type.Form == "()"));

        return type.Form is "&" or "*" or "()";
    }

    private bool IsStruct(Shape type) => type.Variable is null ? type.IsValue && !IsCore(type, "Nullable`1") : Bounds(type).Exists(b => (Flags(b) & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0);

    /// <summary>Whether it has a public constructor without parameters that makes an object.</summary>
    private static bool IsMade(Shape type) => type.Variable is not null ? (Flags(type) & GenericParameterAttributes.DefaultConstructorConstraint) != 0
        : type.Type is not null && !type.IsAbstract && type.Definition.GetMethods().Select(type.Md.GetMethodDefinition).Any(m => (m.Attributes & (MethodAttributes.MemberAccessMask | MethodAttributes.Static)) == MethodAttributes.Public
            && type.Md.StringComparer.Equals(m.Name, ".ctor") && type.Md.GetBlobReader(m.Signature) is var signature && signature.ReadByte() == (byte)SignatureAttributes.Instance && signature.ReadCompressedInteger() == 0);

    private static bool CanBeRefStruct(Shape type) => type.Variable is not null ? (Flags(type) & GenericParameterAttributes.AllowByRefLike) != 0 : IsRefStruct(type);

    private static bool IsRefStruct(Shape type) => type.IsValue && CilExtractor.HasAttribute(type.Md, type.Definition.GetCustomAttributes(), Services, "IsByRefLikeAttribute");

    /// <summary>Whether the type argument is one of the type that the type parameter asks for.</summary>
    private bool Meets(Shape argument, Shape asked) => IsCore(asked, "Object")
        || (argument.Variable is null ? IsOne(argument, asked, MostDepth) && !LacksStatic(argument, asked) : IsCore(asked, "ValueType") && IsStruct(argument) || Bounds(argument).Exists(b => IsOne(b, asked, MostDepth)));

    /// <summary>An interface or abstract class can leave a static method open, or have code for it that the runtime cannot decide between. It takes none of them as an argument then.</summary>
    private bool LacksStatic(Shape argument, Shape asked)
        => argument.IsAbstract && asked.IsInterface && Virtuals(asked).SelectMany(m => m).Where(IsOpenStatic).ToList() is [_, ..] methods && (StatedTwice(argument) is not null || !methods.TrueForAll(m => IsResolved(m, argument)));

    private static bool IsOpenStatic(Slot method) => (method.Attributes & VirtualStatic) == VirtualStatic && method.Has(MethodAttributes.Abstract);

    /// <summary>
    /// Whether the runtime finds the one method that would run for a static method without code (<c>MethodTable::ResolveVirtualStaticMethod</c>): a row of the type argument itself or of a class above it, or else that in one of its
    /// interfaces which has all others with such a row above it. If there are several without one like that, the runtime throws here, and not only at a call. A row that says there is no code counts like the others. A method that is
    /// itself the body of such a row in the interface asked for has none in its place: C# has no words for one.
    /// </summary>
    private bool IsResolved(Slot method, Shape argument)
    {
        bool States(Shape type) => Rows(type).Exists(r => r.Declaration.Key == method.Key);
        var stating = Interfaces(argument).Where(States).ToList();
        return (argument.IsInterface ? [argument] : Classes(argument)).Exists(States) || stating.Exists(s => stating.TrueForAll(o => Interfaces(s).Exists(i => i.Key == o.Key)));
    }

    /// <summary>A static method without code that two rows of a type are for. The runtime looks for them only where it needs the method: in a class, and in a type argument (<c>TryResolveVirtualStaticMethodOnThisType</c>).</summary>
    private Slot? StatedTwice(Shape type) => Rows(type).Select(r => r.Declaration).Where(IsOpenStatic).GroupBy(d => d.Key).FirstOrDefault(g => g.Skip(1).Any())?.First();

    /// <summary>Whether a value of the one type is one of the other (ECMA-335 I.8.7). No where that is not known.</summary>
    private bool IsOne(Shape from, Shape to, int depth)
    {
        if (from.Key == to.Key || (IsCore(to, "Object") && !IsAddress(from)))
        {
            return true;
        }

        if (depth == 0 || from.Variable is not null || IsAddress(from))
        {
            return false;
        }

        if (from.Type is null)
        {
            return to.Type is null ? from.Form == to.Form && AreOne(from.Parts[0], to.Parts[0], depth) : OfArray(from).Any(t => IsOne(t, to, depth - 1));
        }

        return to.Type is not null && (to.IsInterface ? Interfaces(from) : Classes(from)).Any(t => t.Key == to.Key || Varies(t, to, depth));
    }

    /// <summary>Whether an entry or type argument can stand for another one: the same type, or a class for one above it.</summary>
    private bool AreOne(Shape from, Shape to, int depth) => from.Key == to.Key || (IsClass(from) && IsUnder(from, to, depth - 1));

    private bool IsUnder(Shape from, Shape to, int depth) => from.Variable is null ? IsOne(from, to, depth) : Bounds(from).Exists(b => IsOne(b, to, depth));

    /// <summary>Whether the same generic interface with other arguments can take its place (<c>in</c> and <c>out</c>).</summary>
    private bool Varies(Shape from, Shape to, int depth)
    {
        bool Fits(GenericParameterHandle parameter, Shape one, Shape other) => one.Key == other.Key || (from.Md.GetGenericParameter(parameter).Attributes & GenericParameterAttributes.VarianceMask) switch
        {
            GenericParameterAttributes.Covariant => AreOne(one, other, depth),
            GenericParameterAttributes.Contravariant => AreOne(other, one, depth),
            _ => false,
        };
        var parameters = from.Definition.GetGenericParameters();
        // One with another number of type arguments is refused when it is loaded itself.
        return from.Form == to.Form && parameters.Count == from.Parts.Length && parameters.Count == to.Parts.Length && parameters.Select((p, i) => Fits(p, from.Parts[i], to.Parts[i])).All(f => f);
    }

    /// <summary>The class above every array, and the interfaces the runtime gives one that starts at 0. Their arguments vary like the entries.</summary>
    private static IEnumerable<Shape> OfArray(Shape array)
    {
        yield return Core("Array");
        foreach (var name in array.Form == "[]" ? new[] { "IList`1", "IReadOnlyList`1" } : [])
        {
            yield return Of(new Declared(Core(), (TypeDefinitionHandle)Core().Find("System.Collections.Generic", name), null), array.Parts);
        }
    }

    /// <summary>Requires that <c>in</c> and <c>out</c> of a type still go with those of the types it names (<c>EEClass::CheckVarianceInSig</c>).</summary>
    private void RequireVariance(Shape type)
    {
        if (!type.Parts.Any(p => (Flags(p) & GenericParameterAttributes.VarianceMask) != 0))
        {
            return;
        }

        const GenericParameterAttributes goesOut = GenericParameterAttributes.Covariant, goesIn = GenericParameterAttributes.Contravariant;
        var place = new Place(type.Parts, []);
        void Require(IEnumerable<Shape> named, GenericParameterAttributes position)
        {
            if (named.FirstOrDefault(n => !Stands(n, position)) is { } wrong)
            {
                throw new NotLoaded($"{type}, whose in and out do not go with {wrong}");
            }
        }

        Require(Parents(type).Interfaces, goesOut);
        foreach (var method in type.Definition.GetMethods().Select(type.Md.GetMethodDefinition))
        {
            Require(method.GetGenericParameters().SelectMany(p => Asked(type.Module, p, place)), goesIn);
            if ((method.Attributes & VirtualStatic) != MethodAttributes.Static)
            {
                var signature = method.DecodeSignature(new Shapes(this, type.Module), place);
                Require([signature.ReturnType], goesOut);
                Require(signature.ParameterTypes, goesIn);
            }
        }
    }

    /// <summary>Whether the type parameters in it go the way of the place.</summary>
    /// <param name="position">Out, in, or 0 where a type has to be the same.</param>
    private static bool Stands(Shape type, GenericParameterAttributes position)
    {
        const GenericParameterAttributes both = GenericParameterAttributes.Covariant | GenericParameterAttributes.Contravariant;
        if (type.Variable is not null)
        {
            return (Flags(type) & both) is 0 or both || (Flags(type) & both) == position;
        }

        GenericParameterAttributes At(int argument)
        {
            if (type.Type is null)
            {
                return type.Form.StartsWith('[') ? position : 0;
            }

            var own = type.IsValue || position == 0 ? 0 : type.Md.GetGenericParameter(type.Definition.GetGenericParameters()[argument]).Attributes & both;
            return own != 0 && position == GenericParameterAttributes.Contravariant ? own ^ both : own;
        }

        return type.Parts.Select((p, i) => Stands(p, At(i))).All(s => s);
    }

    /* Methods */

    /// <summary>The virtual methods that a type itself declares, by their names.</summary>
    private ILookup<string, Slot> Virtuals(Shape type)
    {
        if (!virtuals.TryGetValue(type.Key, out var known))
        {
            virtuals[type.Key] = known = type.Definition.GetMethods().Select(m => new Slot(type, m)).Where(m => m.Has(MethodAttributes.Virtual)).ToLookup(m => m.Name);
        }

        return known;
    }

    private Signed Signature(Slot method)
    {
        if (!signatures.TryGetValue(method.Key, out var known))
        {
            signatures[method.Key] = known = Of(method.Method.DecodeSignature(new Shapes(this, method.Owner.Module), new(method.Owner.Parts, [])));
        }

        return known;
    }

    private static Signed Of(MethodSignature<Shape> signature)
        => new($"{signature.Header.RawValue}`{signature.GenericParameterCount}({string.Join(", ", signature.ParameterTypes.Select(p => p.Key))})", signature.ReturnType);

    /// <summary>The rows of a type. The method in whose place another one stands is looked for in the type the row names and, for a class, in those above it.</summary>
    private List<Row> Rows(Shape type)
    {
        if (!rows.TryGetValue(type.Key, out var known))
        {
            rows[type.Key] = known = [.. type.Definition.GetMethodImplementations().Select(type.Md.GetMethodImplementation).Select(r => new Row(new Slot(type, Body(type, r.MethodBody)), Declaration(type, r.MethodDeclaration)))];
        }

        return known;
    }

    private static MethodDefinitionHandle Body(Shape type, EntityHandle body) => body.Kind == HandleKind.MethodDefinition && type.Md.GetMethodDefinition((MethodDefinitionHandle)body).GetDeclaringType() == type.Type!.Value.Type
        ? (MethodDefinitionHandle)body : throw new NotLoaded($"{type}, which overrides a method with one that it does not declare itself");

    private Slot Declaration(Shape type, EntityHandle declaration)
    {
        if (declaration.Kind == HandleKind.MethodDefinition)
        {
            var handle = (MethodDefinitionHandle)declaration;
            var owner = new Declared(type.Module, type.Md.GetMethodDefinition(handle).GetDeclaringType(), null);
            return new(owner.Definition.GetGenericParameters().Count == 0 ? Of(owner, []) : Open(owner) is var open && open.Form == type.Form ? type : throw new NotLoaded($"{type}, which overrides a method of {open} without type arguments"), handle);
        }

        var member = type.Md.GetMemberReference((MemberReferenceHandle)declaration);
        var (named, name) = (Of(type.Module, member.Parent, new(type.Parts, [])), type.Md.GetString(member.Name));
        if (named.Type is { } declared)
        {
            // That one above the named class has the method is not enough (FindDeclMethodOnClassInHierarchy). .NET lets some other type arguments pass, which are refused here.
            if (!named.IsInterface && !Classes(type).Exists(c => c.Key == named.Key))
            {
                throw new NotLoaded($"{type}, which overrides {named}::{name}, although it is no {named} in {declared.Module.Where}");
            }

            // Compared with the type parameters of the type and not with its arguments, which can make two signatures the same.
            var open = Open(declared);
            var wanted = Of(member.DecodeMethodSignature(new Shapes(this, type.Module), new(open.Parts, [])));
            foreach (var at in named.IsInterface ? [open] : Classes(open))
            {
                // In the class the row names, one that is not virtual counts as well, and none can stand in its place.
                var isNamed = at.Key == open.Key;
                if (at.Definition.GetMethods().Select(m => new Slot(at, m)).Where(m => (isNamed || m.Has(MethodAttributes.Virtual)) && m.Name == name && Signature(m).IsSame(wanted)).ToList() is [var found, .. var others])
                {
                    // Two methods can have become one, because a type moved. The runtime takes the first one, but the last one if they are static (MemberLoader::FindMethod).
                    return others.Count == 0 || !found.Has(MethodAttributes.Static) ? found with { Owner = Put(at, named) }
                        : throw new NotLoaded($"{type}, which overrides {named}::{name}, of which there are two with these types in {declared.Module.Where}");
                }
            }
        }

        throw new NotLoaded($"{type}, which overrides {named}::{name}, no virtual method with these types");
    }

    /// <summary>Requires what the runtime asks of the methods of a type and those above it, and gives back the types it compares.</summary>
    /// <param name="type">With its own type parameters: that is how the runtime sets up its methods, whatever type arguments it has later.</param>
    private List<Shape> RequireMethods(Shape type)
    {
        RequireOrdinary(type);
        RequireRows(type);
        if (type.IsInterface)
        {
            // One that it names can have become a class. For the other types that is asked with the methods of their interfaces. Two libraries can also each be compiled against a version of the other one whose interface had no base
            // interface yet. The runtime then needs the interface while it loads it, whatever its type arguments are.
            Interfaces(type);
            return !Parents(type).Interfaces.SelectMany(Interfaces).Any(i => i.Form == type.Form) ? [] : throw new NotLoaded($"{type}, an interface that is above itself");
        }

        var (parent, declared) = Parents(type);
        var (table, above) = (Table(type), parent is null ? [] : Table(parent));
        List<Shape> compared = [];
        foreach (var (now, before) in table.Zip(above))
        {
            if (now.Named.Key != before.Named.Key)
            {
                RequireOpen(now.Named, before.Named, isByName: true);
            }

            if (now.Runs.Key != before.Runs.Key)
            {
                compared.AddRange(RequireResult(now.Runs, before.Runs));
            }
        }

        if (!type.IsAbstract && parent is { IsAbstract: true } && table.Find(e => e.Built.Has(MethodAttributes.Abstract)) is { Named.Handle.IsNil: false } open)
        {
            throw Without(type, open.Named);
        }

        // What a base class that is not abstract implements, it has code for. An interface that the type names again is looked at again.
        var done = parent is { IsAbstract: false } ? Interfaces(parent).Select(i => i.Key).Except(declared.SelectMany(Interfaces).Select(i => i.Key)).ToHashSet() : [];
        foreach (var method in Interfaces(type).Where(i => !done.Contains(i.Key)).SelectMany(Virtuals).SelectMany(m => m))
        {
            RequireImplemented(type, method);
        }

        return compared;
    }

    /// <summary>
    /// Requires that the runtime takes the implementation flags of the methods (<c>EnumerateClassMethods</c> and <c>ValidateMethods</c>; ECMA-335 II.23.1.11). It writes those of a delegate itself. For the other flags see
    /// <see cref="RequireFlags"/>.
    /// </summary>
    private void RequireOrdinary(Shape type)
    {
        var isDelegate = IsDelegate(type);
        foreach (var method in type.Definition.GetMethods().Select(type.Md.GetMethodDefinition))
        {
            // A method that is a part of the runtime itself: those of other assemblies load as well, except in a generic type. COM on Windows is as strict with all methods of an imported type; on Linux .NET 11.0.1 took a generic interface of that kind.
            var isInRuntime = (method.ImplAttributes & MethodImplAttributes.InternalCall) != 0;
            var isGeneric = !type.Parts.IsEmpty || method.GetGenericParameters().Count > 0;
            var isNative = (method.Attributes & MethodAttributes.PinvokeImpl) != 0;
            var allowed = ProgramExtractor.Harmless | (type.IsValue ? 0 : MethodImplAttributes.Synchronized) | (isInRuntime ? MethodImplAttributes.InternalCall : 0);
            var other = method.ImplAttributes & ~allowed;
            var isTaken = isDelegate ? method.ImplAttributes == MethodImplAttributes.Runtime && method.RelativeVirtualAddress == 0 && (method.Attributes & MethodAttributes.Static) == 0
                : (other == 0 || (isInRuntime && other == MethodImplAttributes.Runtime)) && !(isInRuntime && method.RelativeVirtualAddress != 0) && !(isGeneric && (isInRuntime || isNative || (type.Definition.Attributes & TypeAttributes.Import) != 0))
                    && ((method.ImplAttributes & MethodImplAttributes.Async) == 0 || (!isInRuntime && !isNative && !(type.IsInterface && (method.Attributes & MethodAttributes.Abstract) != 0) && ReturnsTask(type, method)));
            if (!isTaken)
            {
                throw new NotLoaded($"{type}, whose {type.Md.GetString(method.Name)} has flags in {type.Module.Where} that .NET does not take there");
            }
        }
    }

    /// <summary>Whether the method gives back a task of the core library, as every one with the mark <c>Async</c> does (<c>ClassifyMethodReturnKind</c>).</summary>
    private bool ReturnsTask(Shape type, MethodDefinition method)
        => Plain(method.DecodeSignature(new Shapes(this, type.Module), new(type.Parts, [])).ReturnType) is { Type: { } result } && result.Module == Core() && Core().Md.StringComparer.Equals(result.Definition.Namespace, "System.Threading.Tasks")
            && Core().Md.GetString(result.Definition.Name) is "Task" or "Task`1" or "ValueTask" or "ValueTask`1";

    private static NotLoaded Without(Shape type, Slot method) => new($"{type}, which has no code for {method} in {method.Owner.Module.Where}");

    /// <summary>
    /// The places for the virtual methods of a class, those of its base classes first. The runtime sets them up once for a generic class, with its type parameters in the place of the arguments (<c>PlaceVirtualMethods</c>), so
    /// two methods that a type argument gives the same signature keep their places.
    /// </summary>
    private List<Entry> Table(Shape type)
    {
        if (!tables.TryGetValue(type.Form, out var known))
        {
            tables[type.Form] = known = Placed(Open(type.Type!.Value));
        }

        Slot In(Slot method) => method with { Owner = Put(method.Owner, type) };
        return [.. known.Select(e => new Entry(In(e.Named), In(e.Built), In(e.Runs)))];
    }

    private List<Entry> Placed(Shape type)
    {
        var above = Classes(type).Count > 1 ? Table(Parents(type).Base!) : [];
        List<Entry> table = [.. above];
        foreach (var method in type.Definition.GetMethods().Select(m => new Slot(type, m)).Where(m => (m.Attributes & VirtualStatic) == MethodAttributes.Virtual))
        {
            // Among several with the name and signature, the runtime takes the last place, whichever class had the last method for it (LoaderFindMethodInParentClass).
            var at = method.Has(MethodAttributes.NewSlot) ? -1 : above.FindLastIndex(e => e.Named.Name == method.Name && Signature(e.Named).IsSame(Signature(method)));
            if (at < 0)
            {
                at = table.Count;
                table.Add(default);
            }

            table[at] = new(method, method, method);
            firsts[(type.Form, method.Handle)] = at;
        }

        foreach (var (body, declaration) in Rows(type).Where(r => !r.Declaration.Owner.IsInterface))
        {
            RequireDeclared(body, declaration, Classes(type));
            var at = firsts[(declaration.Owner.Form, declaration.Handle)];
            RequireOpen(body, table[at].Named, isByName: false);
            table[at] = table[at] with { Built = body, Runs = body };
        }

        var (built, runs) = (Followed([.. table.Select(e => e.Built)]), Followed([.. table.Select(e => e.Runs)]));
        Spread(type, runs, above);
        return [.. table.Select((e, i) => new Entry(e.Named, built[i], runs[i]))];
    }

    /// <summary>
    /// The methods in the places after what a method overrides counts in each one that it had by a row: such a place always has the method that stands in the first place of its method (<c>SetupMethodTable2</c>, "slot unification").
    /// </summary>
    private List<Slot> Followed(List<Slot> places)
    {
        for (var (i, steps) = (0, 0); i < places.Count; i++)
        {
            if (places[firsts[(places[i].Owner.Form, places[i].Handle)]] is var first && first.Key != places[i].Key)
            {
                places[i] = first;
                i = steps++ < MostParents ? -1 : throw new NotLoaded($"{first.Owner}, whose methods override each other");
            }
        }

        return places;
    }

    /// <summary>
    /// A method with another result has a place of its own next to the one it overrides, and the attribute <c>PreserveBaseOverridesAttribute</c>. A row that later overrides it in the one place counts in the other one, too
    /// (<c>ClassLoader::PropagateCovariantReturnMethodImplSlots</c>).
    /// </summary>
    private void Spread(Shape type, List<Slot> runs, List<Entry> above)
    {
        for (var i = 0; i < above.Count; i++)
        {
            var before = above[i].Runs.Key;
            if (runs[i].Key != before && IsBody(runs[i]) && Classes(type).Skip(1).Select(Table).TakeWhile(t => i < t.Count).Select(t => t[i].Runs).Prepend(runs[i]).Any(IsPreserving))
            {
                for (var j = i; j < above.Count; j++)
                {
                    runs[j] = runs[j].Key == before ? runs[i] : runs[j];
                }
            }
        }
    }

    private bool IsBody(Slot method) => Rows(method.Owner).Exists(r => r.Body.Key == method.Key);

    private bool IsPreserving(Slot method) => IsBody(method) && CilExtractor.HasAttribute(method.Owner.Md, method.Method.GetCustomAttributes(), Services, "PreserveBaseOverridesAttribute");

    /// <summary>A result that is another type than that of the method that had the place has to be one of it (<c>ClassLoader::ValidateMethodsWithCovariantReturnTypes</c>). Gives back the types it compares.</summary>
    private List<Shape> RequireResult(Slot method, Slot above)
    {
        var (result, wanted) = (Signature(method).Returns, Signature(above).Returns);
        if (result.Key != wanted.Key && !(IsReference(result) && IsUnder(result, wanted, MostDepth)))
        {
            throw new NotLoaded($"{method.Owner}, whose {method.Name} overrides {above} in {above.Owner.Module.Where} with another result");
        }

        return result.Key == wanted.Key ? [] : [result, wanted];
    }

    /// <param name="isByName">Whether the method overrides the other one by its name, so that the access counts; that of a row does not.</param>
    private void RequireOpen(Slot method, Slot above, bool isByName)
    {
        var (from, to) = (method.Owner.Module, above.Owner.Module);
        var isClose = from == to || IsFriend(to, from);
        var access = above.Attributes & MethodAttributes.MemberAccessMask;
        if (above.Has(MethodAttributes.Final))
        {
            throw new NotLoaded($"{method.Owner}, which overrides {above}, sealed in {to.Where}");
        }

        // A method that is internal, or both internal and protected, has the flag that only those with access override it.
        if ((above.Has(MethodAttributes.CheckAccessOnOverride) && (isClose ? access <= MethodAttributes.Private : access <= MethodAttributes.Assembly)) || (isByName && !IsAsOpen(method.Attributes & MethodAttributes.MemberAccessMask, access, isClose, from == to)))
        {
            throw new NotLoaded($"{method.Owner}, which overrides {above} in {to.Where} without the access for that");
        }

        RequireConstraints(method, above);
    }

    /// <summary>Whether an override gives no less access than the method it overrides (the table in <c>MethodTableBuilder::TestOverRide</c>).</summary>
    private static bool IsAsOpen(MethodAttributes access, MethodAttributes than, bool isClose, bool isSame) => than switch
    {
        MethodAttributes.FamANDAssem => access >= MethodAttributes.Family || (isClose && access >= MethodAttributes.FamANDAssem),
        MethodAttributes.Assembly => access == MethodAttributes.Public || (isClose && access is MethodAttributes.Assembly or MethodAttributes.FamORAssem),
        MethodAttributes.Family => access >= MethodAttributes.Family,
        MethodAttributes.FamORAssem => access >= MethodAttributes.FamORAssem || (!isSame && access == MethodAttributes.Family),
        _ => access == than,
    };

    /// <summary>Requires that a generic method asks no more of its type arguments than the one in whose place it stands (<c>MetaSig::CompareMethodConstraints</c>).</summary>
    private void RequireConstraints(Slot method, Slot above)
    {
        var (own, others) = (method.Method.GetGenericParameters(), above.Method.GetGenericParameters());
        for (var i = 0; i < own.Count; i++)
        {
            if (i >= others.Count || !AsksNoMore(method.Owner, own[i], above.Owner, others[i]))
            {
                throw new NotLoaded($"{method.Owner}, whose {method.Name} asks more of its type arguments than {above} in {above.Owner.Module.Where}");
            }
        }
    }

    private bool AsksNoMore(Shape type, GenericParameterHandle parameter, Shape other, GenericParameterHandle than)
    {
        const GenericParameterAttributes isStruct = GenericParameterAttributes.NotNullableValueTypeConstraint, isMade = GenericParameterAttributes.DefaultConstructorConstraint;
        var (asked, allowed) = (type.Md.GetGenericParameter(parameter).Attributes, other.Md.GetGenericParameter(than).Attributes);
        if ((allowed & isStruct) != 0)
        {
            allowed |= isMade;
        }

        const GenericParameterAttributes constraints = GenericParameterAttributes.ReferenceTypeConstraint | isStruct | isMade;
        if ((asked & constraints & ~allowed) != 0 || (allowed & GenericParameterAttributes.AllowByRefLike & ~asked) != 0)
        {
            return false;
        }

        var types = Asked(other.Module, than, new(other.Parts, [])).Select(t => t.Key).ToHashSet();
        return Asked(type.Module, parameter, new(type.Parts, [])).All(t => IsCore(t, "Object") || ((asked & isStruct) != 0 && IsCore(t, "ValueType")) || types.Contains(t.Key));
    }

    /// <summary>Requires that the methods of interfaces in whose place the rows of a type put others are ones of its interfaces, and that they can be overridden. Those of classes are looked at with the places.</summary>
    private void RequireRows(Shape type)
    {
        // Two methods of the declared type can have become one, because a type moved to the assembly that already had one of its name. The runtime compares them with the type parameters of that type (AddMethodImplDispatchMapping).
        if (!type.IsInterface && Rows(type).Where(r => !r.Declaration.Has(MethodAttributes.Static))
            .Select(r => (Row: r, Signed: Signature(r.Declaration with { Owner = Open(r.Declaration.Owner.Type!.Value) }))).GroupBy(r => (r.Row.Declaration.Owner.Key, r.Row.Declaration.Name, r.Signed.Parameters, Result: r.Signed.Returns.Key), r => r.Row)
            .FirstOrDefault(g => g.DistinctBy(r => r.Body.Key).Skip(1).Any())?.First() is { } twice)
        {
            throw new NotLoaded($"{type}, which overrides {twice.Declaration} in {twice.Declaration.Owner.Module.Where} with more than one method");
        }

        // For a static method it looks for the rows one by one, and takes no second one if the method has no code of its own. An abstract class loads; not so one below it.
        if (!type.IsInterface && StatedTwice(type) is { } again)
        {
            throw new NotLoaded($"{type}, which overrides {again} in {again.Owner.Module.Where} more than once");
        }

        foreach (var (body, declaration) in Rows(type).Where(r => r.Declaration.Owner.IsInterface))
        {
            RequireDeclared(body, declaration, Interfaces(type));
            RequireOpen(body, declaration, isByName: false);
        }
    }

    /// <summary>Requires that the method in whose place another one stands is one of the parents, and that both are virtual. A static method is so only in an interface, and the one in its place is not (<c>ValidateMethodImplementations</c>).</summary>
    private void RequireDeclared(Slot body, Slot declaration, List<Shape> parents)
    {
        var (type, owner) = (body.Owner, declaration.Owner);
        if (!parents.Exists(p => p.Key == owner.Key))
        {
            throw new NotLoaded($"{type}, which overrides {declaration}, although it is no {owner} in {owner.Module.Where}");
        }

        // Another result can be right in a class, see RequireResult.
        if (Signature(body) is var signed && Signature(declaration) is var wanted && (owner.IsInterface ? !signed.IsSame(wanted) : signed.Parameters != wanted.Parameters))
        {
            throw new NotLoaded($"{type}, which overrides {declaration} in {owner.Module.Where} with a method of other types");
        }

        var isStatic = declaration.Has(MethodAttributes.Static);
        if (!declaration.Has(MethodAttributes.Virtual) || (isStatic && !owner.IsInterface) || body.Has(MethodAttributes.Static) != isStatic || body.Has(MethodAttributes.Virtual) == (isStatic && !body.Has(MethodAttributes.Abstract)))
        {
            throw new NotLoaded($"{type}, which overrides {declaration} in {owner.Module.Where}, although one of the two is not virtual");
        }
    }

    /// <summary>
    /// Requires code for a method of an interface: its own, a row of the type, of a class above it or of another interface, or a public virtual method with the name and signature (<c>PlaceInterfaceMethods</c> and
    /// <c>VerifyVirtualMethodsImplemented</c>). Which of several default implementations runs in an object, or for a class that is not abstract, the runtime asks at the call; for static methods of a type argument see <see cref="IsResolved"/>.
    /// </summary>
    private void RequireImplemented(Shape type, Slot method)
    {
        if (!IsStated(method, [type], []) && ByName(type, method, IsPlacedAbove(type, method)) is { } found)
        {
            RequireConstraints(found, method);
        }
        else if (!type.IsAbstract && method.Has(MethodAttributes.Abstract) && !IsPlaced(type, method) && !IsStated(method, [], Interfaces(type)))
        {
            throw Without(type, method);
        }
    }

    /// <summary>Whether a class has a method in the place of one of an interface, with or without a body.</summary>
    private bool IsPlaced(Shape type, Slot method) => IsStated(method, [type], []) || (IsPlacedAbove(type, method) is var isPlaced && (isPlaced == true || ByName(type, method, isPlaced) is not null));

    /// <summary>The same for the class above; null if it does not implement the interface. That one is looked at with its own type parameters: two of its methods can differ there and be the same here.</summary>
    private bool? IsPlacedAbove(Shape type, Slot method)
        => Parents(type).Base is { } above && Interfaces(above).Exists(i => i.Key == method.Owner.Key)
            ? Open(above.Type!.Value) is var open && Interfaces(open).Exists(i => Put(i, above).Key == method.Owner.Key && IsPlaced(open, method with { Owner = i })) : null;

    /// <summary>
    /// The public virtual method that the runtime takes for one of an interface by its name and signature: one of the class itself; or, if the class above does not implement the interface, the one with the last place there.
    /// What the class above has a method for, and all of a class above that is not abstract, stays as it is, unless the class names the interface again.
    /// </summary>
    private Slot? ByName(Shape type, Slot method, bool? isPlacedAbove)
    {
        bool IsIt(Slot m) => (m.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public && !m.Has(MethodAttributes.Static) && Signature(m).IsSame(Signature(method));
        var (above, named) = Parents(type);
        var isKept = isPlacedAbove is { } isPlaced && (isPlaced || !above!.IsAbstract) && !named.Exists(i => i.Key == method.Owner.Key);
        return (isKept ? [] : Virtuals(type)[method.Name].Where(IsIt)).Concat(isPlacedAbove is null && above is not null ? Enumerable.Reverse(Table(above)).Select(e => e.Named).Where(m => m.Name == method.Name && IsIt(m)) : [])
            .Take(1).ToList() is [var found] ? found : null;
    }

    /// <summary>Whether a row names the method of the interface. In an interface that can also say that a class has to have code for it; of a static method such a row counts as none.</summary>
    private bool IsStated(Slot method, List<Shape> classes, List<Shape> interfaces)
        => classes.Exists(c => Rows(c).Exists(r => r.Declaration.Key == method.Key))
            || interfaces.Exists(i => Rows(i).Exists(r => (r.Declaration.Key == method.Key && !(method.Has(MethodAttributes.Static) && r.Body.Has(MethodAttributes.Abstract))) || r.Body.Key == method.Key));

    /// <summary>Writes the types of a signature as shapes and leaves at the first one that is not there.</summary>
    private sealed class Shapes(ReferencedAssemblies assemblies, Module module) : ISignatureTypeProvider<Shape, Place>
    {
        /// <summary>The types a signature writes as a number. As the name of a class, the runtime takes them for others.</summary>
        private static readonly HashSet<string> Numbers = [.. Enum.GetNames<PrimitiveTypeCode>()];

        public Shape GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Written(new(module, handle, null), rawTypeKind);

        public Shape GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
            => assemblies.Resolve(module, handle) is var found && found.Problem is { } problem ? throw new NotLoaded(reader.GetString(reader.GetTypeReference(handle).Name) + problem) : Written(found, rawTypeKind);

        private static Shape Written(Declared type, byte rawTypeKind)
        {
            var kind = (SignatureTypeKind)rawTypeKind;
            if (kind != SignatureTypeKind.Unknown && (IsValue(type) != (kind == SignatureTypeKind.ValueType) || (type.Module == Core() && type.Definition.GetDeclaringType().IsNil && Numbers.Contains(type.Module.Md.GetString(type.Definition.Name)))))
            {
                throw new NotLoaded($"{Name(type)}, which is written as another kind of type than it is in {type.Module.Where}");
            }

            return ReferencedAssemblies.Of(type, []);
        }

        public Shape GetTypeFromSpecification(MetadataReader reader, Place genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public Shape GetGenericInstantiation(Shape genericType, ImmutableArray<Shape> typeArguments) => ReferencedAssemblies.Of(genericType.Type!.Value, typeArguments);

        public Shape GetPrimitiveType(PrimitiveTypeCode typeCode) => Core(typeCode.ToString());

        public Shape GetGenericTypeParameter(Place genericContext, int index) => genericContext.OfType is { IsDefault: false } known && index < known.Length ? known[index] : throw new NotLoaded("a type parameter that nothing declares");

        public Shape GetGenericMethodParameter(Place genericContext, int index) => genericContext.OfMethod is { IsDefault: false } known && index < known.Length ? known[index] : new($"!!{index}", []);

        public Shape GetSZArrayType(Shape elementType) => new("[]", [elementType]);
        public Shape GetArrayType(Shape elementType, ArrayShape shape) => new($"[{new string(',', shape.Rank - 1)}];{string.Join(',', shape.Sizes)};{string.Join(',', shape.LowerBounds)}", [elementType]);
        public Shape GetByReferenceType(Shape elementType) => new("&", [elementType]);
        public Shape GetPointerType(Shape elementType) => new("*", [elementType]);

        [Verify]
        public Shape GetPinnedType(Shape elementType)
        {
            Spec.Ensures((Shape r) => ReferenceEquals(r, elementType));

            return elementType;
        }

        public Shape GetFunctionPointerType(MethodSignature<Shape> signature) => new("()", [new($"{signature.Header.RawValue}`{signature.GenericParameterCount}", []), signature.ReturnType, .. signature.ParameterTypes]);
        public Shape GetModifiedType(Shape modifier, Shape unmodifiedType, bool isRequired) => new(isRequired ? "modreq" : "modopt", [modifier, unmodifiedType]);
    }
}
