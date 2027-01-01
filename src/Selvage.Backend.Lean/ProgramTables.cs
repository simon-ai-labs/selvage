namespace Selvage.Backend.Lean;

/// <summary>
/// The tables of one program: what its metadata tokens mean (ADR-05). Lean believes them, so a row is added here and nowhere else. Whoever finds out what a token means
/// gives the row to one of the methods <c>Set</c>; classes and fields of the assembly are read here. The overrides of virtual methods are in <see cref="VirtualCalls"/>.
/// </summary>
/// <param name="image">The assembly.</param>
/// <param name="kinds">Its types.</param>
/// <param name="loading">Takes the types that the runtime loads with a row.</param>
/// <param name="texts">The number that stands for a string (ADR-21); null if strings are not described.</param>
internal sealed class ProgramTables(AssemblyImage image, ProgramKinds kinds, TypeLoading loading, Func<string, BigInteger>? texts)
{
    private readonly MetadataReader md = image.Metadata;
    private readonly Dictionary<int, ProgramMethod> methods = [];
    private readonly Dictionary<int, ProgramExternal> externals = [];
    private readonly Dictionary<int, ProgramField> fields = [];
    private readonly Dictionary<int, ProgramClass> classes = [];
    private readonly Dictionary<int, ProgramStatic> statics = [];
    private readonly Dictionary<int, ProgramKind> entries = [];
    private readonly Dictionary<BigInteger, string> literals = [];
    private readonly Dictionary<int, string> spelled = [];

    public IReadOnlyDictionary<int, ProgramMethod> Methods => methods;

    /// <summary>The members of .NET, and what the model puts in the place of one.</summary>
    public IReadOnlyDictionary<int, ProgramExternal> Externals => externals;

    public IReadOnlyDictionary<int, ProgramField> Fields => fields;

    public IReadOnlyDictionary<int, ProgramClass> Classes => classes;

    public IReadOnlyDictionary<int, ProgramStatic> Statics => statics;

    /// <summary>The kinds of the entries of new arrays, by the type that <c>newarr</c> names.</summary>
    public IReadOnlyDictionary<int, ProgramKind> Entries => entries;

    /// <summary>The texts of the program by their number.</summary>
    public IReadOnlyDictionary<BigInteger, string> Literals => literals;

    /// <summary>The literals of the code and the names of enums, by the token of the method that stands for one.</summary>
    public IReadOnlyDictionary<int, string> Spelled => spelled;

    /// <summary>Whether strings are described.</summary>
    public bool HasTexts => texts is not null;

    /// <summary>Whether the code compares strings, or the method takes or returns one, and the strings were not described.</summary>
    public bool AsksForTexts { get; private set; }

    /// <summary>Puts a method under its token, also in the place of an earlier one.</summary>
    public void Set(ProgramMethod method) => methods[method.Token] = method;

    public void Set(ProgramExternal external) => externals[external.Token] = external;

    public void Set(ProgramStatic field) => statics[field.Token] = field;

    /// <summary>A part of a tuple. The fields of the assembly are read by <see cref="Field(int, string)"/>.</summary>
    public void Set(ProgramField field) => fields[field.Token] = field;

    /// <summary>A class of .NET. Those of the assembly are read by <see cref="Class"/>.</summary>
    public void Set(ProgramClass type) => classes[type.Token] = type;

    /// <param name="type">The type that <c>newarr</c> names.</param>
    /// <param name="entry">The kind of the entries.</param>
    public void SetEntry(int type, ProgramKind entry) => entries[type] = entry;

    /* Strings (ADR-21) */

    /// <summary>Asks for the description of strings, which something in the program needs. Returns false if there is none yet: then the program is read again with it.</summary>
    public bool AskForTexts()
    {
        AsksForTexts |= texts is null;
        return texts is not null;
    }

    /// <summary>The number of a text. Two texts with the same one would count as equal.</summary>
    public BigInteger Number(string text)
    {
        var number = texts!(text);
        return literals.TryAdd(number, text) || literals[number] == text ? number : throw new Refused("Two strings of the program have the same number in the model; it cannot tell them apart.");
    }

    /// <summary>Which constant the method of a literal calls is only known at the end.</summary>
    public void Spell(int token, string text)
    {
        Number(text);
        spelled[token] = text;
        methods[token] = ProgramStrings.Literal(token, 0, text);
        methods[ProgramStrings.Made.Token] = ProgramStrings.Made;
    }

    /// <summary>A string literal. Without the description of strings it gets no row.</summary>
    public void Literal(int token, string from)
    {
        if (!image.IsText(token))
        {
            throw new Refused($"{from} loads a string with the token {ProgramText.Token(token)}, which names no string; that is not valid code.");
        }

        if (texts is not null)
        {
            Class(ProgramStrings.Class);
            Spell(token, md.GetUserString(MetadataTokens.UserStringHandle(token & 0xFFFFFF)));
        }
    }

    /// <summary>Which constant the method of a literal calls is only known at the end.</summary>
    public void Spell(int token, string text)
    {
        Number(text);
        spelled[token] = text;
        methods[token] = ProgramStrings.Literal(token, 0, text);
        methods[ProgramStrings.Made.Token] = ProgramStrings.Made;
    }

    /* Classes */

    /// <summary>
    /// A struct or an interface as the place where a static method is written. It gets no line in the table of classes, because no object of it
    /// takes part. What it runs before the method, and type parameters, count as they do for a class.
    /// </summary>
    public ProgramClass Place(TypeDefinitionHandle handle)
    {
        loading.Reach(handle);
        var type = md.GetTypeDefinition(handle);
        var name = kinds.NameOf(handle);
        if (type.GetGenericParameters().Count > 0)
        {
            throw new Refused($"{name} has type parameters; generic types are outside the profile.");
        }

        Refused.IfUnknown(CilExtractor.UnknownOfPlace(type), name);
        RefuseInitializer(type, name);
        return new ProgramClass(MetadataTokens.GetToken(handle), [], true, name);
    }

    /// <summary>Without beforefieldinit the runtime runs it before a constructor or a static method, otherwise only before an access to a static field.</summary>
    private void RefuseInitializer(TypeDefinition type, string name)
    {
        if (MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false) && image.Initializer(type) is not null)
        {
            throw new Refused($"{name} has a static constructor; it can run before the method and can throw.");
        }
    }

    /// <summary>The row of a class or a struct of the assembly, of a <c>Nullable</c> or of the string. If there is none yet, it is read.</summary>
    public ProgramClass Class(int token)
    {
        if (classes.TryGetValue(token, out var known))
        {
            return known;
        }

        if (kinds.Tuples.TryGetValue(token, out var tuple))
        {
            return Class(tuple);
        }

        if (ProgramOptional.IsClass(token))
        {
            var value = ProgramOptional.Field(token);
            fields[value.Token] = value;
            return classes[token] = new ProgramClass(token, [token], true, ProgramOptional.Name(ProgramOptional.Value(token)));
        }

        if (token == ProgramStrings.Class)
        {
            fields[ProgramStrings.Field] = ProgramStrings.Content;
            fields[ProgramStrings.Measure.Token] = ProgramStrings.Measure;
            return classes[token] = new ProgramClass(token, [token], true, ProgramStrings.Name);
        }

        // List without its type argument is a kind of its own and no row of metadata. C# writes no such signature.
        if (token >> 24 != (int)HandleKind.TypeDefinition)
        {
            throw new Refused("A signature names List`1 without its type argument; that is not valid code.");
        }

        var handle = (TypeDefinitionHandle)MetadataTokens.EntityHandle(token);
        loading.Reach(handle);
        var bases = new List<int>();
        for (var at = handle; ;)
        {
            var type = md.GetTypeDefinition(at);
            var name = kinds.NameOf(at);
            if ((kinds.IsValueType(at) && !kinds.IsStruct(token)) || kinds.IsDelegate(at) || (type.Attributes & TypeAttributes.Interface) != 0 || type.GetGenericParameters().Count > 0)
            {
                throw new Refused($"{name} is not an ordinary class without type parameters; interfaces, generic types and structs with an explicit or extended layout or a static constructor are outside the profile.");
            }

            // Two fields of such a class can share their bytes.
            if (!MetadataFlags.HasPlainLayout((int)type.Attributes))
            {
                throw new Refused($"The fields of {name} have an explicit or extended layout; that is outside the profile.");
            }

            Refused.IfUnknown(MetadataFlags.UnknownOfType((int)type.Attributes), name);
            RefuseInitializer(type, name);
            bases.Add(MetadataTokens.GetToken(at));
            if (type.BaseType.Kind != HandleKind.TypeDefinition)
            {
                // The constructor of such a class asks whether the object is of it.
                if (kinds.IsException(type.BaseType))
                {
                    bases.Add(MetadataTokens.GetToken(type.BaseType));
                }

                break;
            }

            at = (TypeDefinitionHandle)type.BaseType;
        }

        var definition = md.GetTypeDefinition(handle);
        return classes[token] = new ProgramClass(token, bases, (definition.Attributes & TypeAttributes.Sealed) != 0, kinds.NameOf(handle)) { IsStruct = kinds.IsStruct(token) };
    }

    private ProgramClass Class(ProgramTuple tuple)
    {
        var type = classes[tuple.Token] = new ProgramClass(tuple.Token, [tuple.Token], true, tuple.Name) { IsStruct = true };
        // What a string in it is compared with is known only where strings are described.
        AsksForTexts |= texts is null && tuple.Parts.Any(p => p.Type == kinds.Types.Text || p.Type == kinds.Types.Texts);
        foreach (var part in tuple.Parts.Where(p => p.Class != 0 && p.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List))
        {
            Class(part.Class);
        }

        return type;
    }

    /* Fields */

    /// <summary>Reads the row of a field of an object, unless it is there.</summary>
    /// <param name="from">Who uses it, for a message.</param>
    public void Field(int token, string from)
    {
        if (fields.ContainsKey(token))
        {
            return;
        }

        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind != HandleKind.FieldDefinition)
        {
            throw new Refused($"{from} uses a field of a generic type or of another assembly; that is outside the profile.");
        }

        var definition = md.GetFieldDefinition((FieldDefinitionHandle)handle);
        // The runtime ignores the object, null as well, and takes the one place of the static field; the model would take the field of that object.
        if (!MetadataFlags.IsInstanceField((int)definition.Attributes))
        {
            throw new Refused($"{from} uses the static field {kinds.NameOf(definition.GetDeclaringType())}::{md.GetString(definition.Name)} as a field of an object; that is outside the profile.");
        }

        Refused.IfUnknown(MetadataFlags.UnknownOfField((int)definition.Attributes), $"{kinds.NameOf(definition.GetDeclaringType())}::{md.GetString(definition.Name)}");
        var owner = MetadataTokens.GetToken(definition.GetDeclaringType());
        // A struct in a field changes through the address of the field; the model has no such place.
        var kind = definition.DecodeSignature(kinds, []);
        fields[token] = new ProgramField(token, owner, kind.Shape == ProgramShape.Reference && kinds.IsStruct(kind.Class) ? ProgramKind.Other : kind, $"{Class(owner).Name}::{md.GetString(definition.Name)}");
    }

    /// <summary>The token of a field the contract names, with its row.</summary>
    public int Field(FieldName name)
    {
        if (name.Name == ProgramOptional.ValueField && ProgramOptional.Named(name.Class) is { } optional)
        {
            Class(optional);
            return ProgramOptional.Field(optional).Token;
        }

        if (name.Class == ProgramArrays.Name)
        {
            return name.Name == ProgramArrays.LengthName ? ProgramArrays.Length : ProgramArrays.Entry(int.Parse(name.Name, CultureInfo.InvariantCulture));
        }

        if (name.Class == ProgramStrings.Name && texts is not null)
        {
            Class(ProgramStrings.Class);
            return name == ProgramStrings.Length ? ProgramStrings.Measure.Token : ProgramStrings.Field;
        }

        foreach (var type in image.Types[name.Class])
        {
            foreach (var field in md.GetTypeDefinition(type).GetFields().Where(f => md.StringComparer.Equals(md.GetFieldDefinition(f).Name, name.Name)
                && MetadataFlags.IsInstanceField((int)md.GetFieldDefinition(f).Attributes)))
            {
                Field(MetadataTokens.GetToken(field), "The contract");
                // An array or a list of strings is described only together with them.
                AsksForTexts |= texts is null && md.GetFieldDefinition(field).DecodeSignature(kinds.WithStrings(), []) is { Shape: ProgramShape.Array or ProgramShape.List, Class: ProgramStrings.Class };
                return MetadataTokens.GetToken(field);
            }
        }

        throw new Refused($"The assembly has no field {name.Class}::{name.Name}, which the contract names.");
    }
}
