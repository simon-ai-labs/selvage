namespace Selvage.Backend.Lean;

/// <summary>A field a contract speaks about: the class that declares it, in metadata form, and its name.</summary>
public readonly record struct FieldName(string Class, string Name);

/// <summary>Why a method lies outside the model, and where.</summary>
/// <param name="Reason">The reason in words. They contain names of the project and can name a place in another method, so nothing is read out of them.</param>
/// <param name="Method">The token of the method the reason is about; it can be one that the first calls.</param>
/// <param name="Offset">The IL offset in that method, 0 for the method as a whole.</param>
public sealed record Refusal(string Reason, int Method, int Offset)
{
    /// <summary>The opcode that the model does not have, if that is the reason.</summary>
    public int? Opcode { get; init; }
}

/// <summary>
/// A method together with everything it can reach, read out of exactly these assembly bytes. <see cref="Unsupported"/> says what
/// lies outside the model; then there is no image. <see cref="Uncovered"/> says what the automation does not cover.
/// </summary>
public sealed record ProgramExtraction(string AssemblySha256, int MethodToken, ProgramImage? Image, int Fuel, Refusal? Refusal, string? Uncovered)
{
    public string? Unsupported => Refusal?.Reason;

    /// <summary>The enums of other assemblies whose underlying type the tables take over.</summary>
    public IReadOnlyCollection<string> ForeignEnums { get; init; } = [];

    /// <summary>The program the path check refused; there is no <see cref="Image"/> then. Lean has to refuse it as well where the reason is an invalid path.</summary>
    public ProgramImage? Rejected { get; init; }

    /// <summary>The tokens of the fields the contract names.</summary>
    public IReadOnlyDictionary<FieldName, int> Named { get; init; } = new Dictionary<FieldName, int>();
}

/// <summary>
/// An assembly that is asked about many methods. What was read of the assemblies it refers to is kept, so one thread at a time asks it. A proof is generated from a source that was
/// made for it alone (<see cref="ProgramExtractor.Extract(AssemblyImage, int, IEnumerable{FieldName}, IReadOnlyDictionary{string, ProgramKind}?, bool, bool, Func{string, long}?, bool, string?, bool, IReadOnlyCollection{string}?)"/>).
/// </summary>
public sealed class ProgramSource
{
    /// <param name="image">The assembly.</param>
    /// <param name="beside">The directory with the libraries it refers to. Without it none of them is there.</param>
    /// <exception cref="BadImageFormatException">The bytes are no assembly.</exception>
    public ProgramSource(AssemblyImage image, string? beside)
    {
        ArgumentNullException.ThrowIfNull(image);
        Image = image;
        Referenced = new ReferencedAssemblies(image, beside);
        Disorder = image.Disorder;
    }

    internal AssemblyImage Image { get; }

    internal ReferencedAssemblies Referenced { get; }

    internal string? Disorder { get; }
}

/// <summary>
/// Reads a method, the methods of the same assembly it can reach and the tables that say what their metadata tokens
/// mean (ADR-05). The assembly is treated as data. Lean decodes the bodies itself, but it believes the tables: they are part of
/// what is trusted. Whatever a table could not state exactly is refused here with a reason.
/// </summary>
public static partial class ProgramExtractor
{
    /// <param name="named">The fields the contract speaks about; they join those the code uses.</param>
    /// <param name="foreign">Enums of other assemblies and the integer behind them, as the DLLs that declare them say. Any other value type of another assembly stays unknown.</param>
    /// <param name="loops">Whether the contract says what a loop of the method keeps (ADR-10).</param>
    /// <param name="counts">Whether it compares in any order, so that a loop in a called method may count (ADR-14).</param>
    /// <param name="texts">The number that stands for a string (ADR-21). Without it nothing is known about strings.</param>
    /// <param name="throws">Whether the contract names exceptions, so that it matters how the method comes to one (ADR-12).</param>
    /// <param name="beside">The directory of the DLL, in which the libraries it refers to are. Without it none of them is there.</param>
    /// <param name="floatingPoint">Include Single and Double for concrete model execution. Symbolic verification leaves this off.</param>
    /// <param name="written">The texts the contract names. A search at the start or the end of a string is known for them as for those of the code (ADR-60).</param>
    public static ProgramExtraction Extract(AssemblyImage image, int methodToken, IEnumerable<FieldName> named, IReadOnlyDictionary<string, ProgramKind>? foreign = null, bool loops = false, bool counts = false, Func<string, BigInteger>? texts = null, bool throws = false, string? beside = null, bool floatingPoint = false, IReadOnlyCollection<string>? written = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(named);
        try
        {
            return Extract(new ProgramSource(image, beside), methodToken, named, foreign, loops, counts, texts, throws, floatingPoint, written);
        }
        catch (BadImageFormatException e)
        {
            return Unreadable(image.Sha256, methodToken, e);
        }
    }

    private static ProgramExtraction Unreadable(string sha256, int methodToken, BadImageFormatException e)
        => new(sha256, methodToken, null, 0, new Refusal("The assembly cannot be read: " + e.Message, methodToken, 0), null);

    /// <summary>The same for an assembly that is asked about more than one method.</summary>
    /// <param name="source">The assembly.</param>
    public static ProgramExtraction Extract(ProgramSource source, int methodToken, IEnumerable<FieldName> named, IReadOnlyDictionary<string, ProgramKind>? foreign = null, bool loops = false, bool counts = false, Func<string, BigInteger>? texts = null, bool throws = false, bool floatingPoint = false, IReadOnlyCollection<string>? written = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(named);
        var empty = new ProgramExtraction(source.Image.Sha256, methodToken, null, 0, null, null);
        Reader? current = null;
        ProgramExtraction Refuse(string reason, int? offset = null, int? opcode = null)
        {
            var at = current?.At ?? (methodToken, 0);
            return empty with { Refusal = new Refusal(reason, at.Method, offset ?? at.Offset) { Opcode = opcode } };
        }

        try
        {
            if (source.Disorder is { } disorder)
            {
                return Refuse(disorder);
            }

            var fields = named.Distinct().ToList();
            (Reader Reader, ProgramImage Program, Dictionary<FieldName, int> Tokens, ProgramAnalysis Analysis) Read(Func<string, BigInteger>? numbers)
            {
                var reader = new Reader(source, foreign ?? new Dictionary<string, ProgramKind>(), numbers, floatingPoint) { Written = written ?? [] };
                current = reader;
                var (program, tokens) = reader.Read(methodToken, fields);
                return (reader, program, tokens, ProgramPaths.Analyze(program, loops, counts));
            }

            // Strings are described only where that is needed; elsewhere they stay objects nothing is known about.
            var (reader, program, tokens, analysis) = Read(fields.Contains(ProgramStrings.Value) || fields.Contains(ProgramStrings.Length) ? texts : null);
            if (texts is not null && !program.HasTexts && (reader.Tables.AsksForTexts || (analysis.Invalid is not null && (reader.JoinsTexts || program.Methods.Any(m => m.Code.Instructions.Any(i => i.Op == ProgramOp.Ldstr))))))
            {
                (reader, program, tokens, analysis) = Read(texts);
            }
            else if (throws && texts is not null && !program.HasTexts && analysis.Invalid is null && (reader.JoinsTexts || program.Methods.Any(m => LiteralBeforeAnother(m.Code.Instructions)))
                && Read(texts) is { Analysis: { Invalid: null, Uncovered: null } } described)
            {
                (reader, program, tokens, analysis) = described;
            }

            if (program.Externals.Any(e => e.Kind == ExternalKind.IteratorEqual) && !program.Externals.Any(e => e.Kind == ExternalKind.ReverseInts))
            {
                return Refuse("SequenceEqual without an explicit comparer requires two finite Reverse<int> calls on int arrays.");
            }

            if (ProgramEach.Changed(program) is { } changed)
            {
                return Refuse(changed);
            }

            return analysis.Invalid is { } invalid
                ? empty with { Refusal = new Refusal(reader.OfString.GetValueOrDefault((analysis.Method, analysis.Offset), invalid), analysis.Method, analysis.Offset), Rejected = program }
                : empty with
                {
                    Image = program,
                    Fuel = analysis.Fuel,
                    Named = tokens,
                    ForeignEnums = reader.ForeignEnums,
                    Uncovered = analysis.Uncovered,
                };
        }
        catch (Refused e)
        {
            return Refuse(e.Message, e.Offset, e.Opcode);
        }
        catch (BadImageFormatException e)
        {
            return Unreadable(source.Image.Sha256, methodToken, e);
        }
    }

    /// <summary>Whether the reference names a type of the core library of .NET, and not one that another library declares under the same name.</summary>
    public static bool IsOfCoreLibrary(MetadataReader md, TypeReferenceHandle type)
    {
        ArgumentNullException.ThrowIfNull(md);
        return new ProgramKinds(md).IsCore(type);
    }

    /// <summary>The same for any assembly of .NET, also for those a library for an older framework refers to.</summary>
    public static bool IsOfFramework(MetadataReader md, TypeReferenceHandle type)
    {
        ArgumentNullException.ThrowIfNull(md);
        return new ProgramKinds(md).IsOfFramework(type);
    }

    /// <summary>
    /// Whether a string literal stands before something else than literals and a <c>newobj</c>, as in <c>throw new ArgumentException("none", name)</c>. Lean skips
    /// the literals at the end of the arguments of an exception; any other one it can only run where strings are described.
    /// </summary>
    private static bool LiteralBeforeAnother(IReadOnlyList<ProgramInstruction> code)
    {
        var literal = false;
        foreach (var i in code)
        {
            if (literal && i.Op is not (ProgramOp.Ldstr or ProgramOp.Ldnull or ProgramOp.Newobj))
            {
                return true;
            }

            literal = i.Op == ProgramOp.Ldstr || (literal && i.Op == ProgramOp.Ldnull);
        }

        return false;
    }

    /// <summary>Far below what the compiler of the runtime takes: about 8 000 parameters and 65 000 variables, of which every new object needs one.</summary>
    internal const int MostParameters = 100;

    private sealed partial class Reader
    {
        private readonly AssemblyImage image;
        private readonly Func<string, BigInteger>? texts;
        private readonly ReferencedAssemblies referenced;
        private readonly bool floatingPoint;
        private readonly PEReader pe;
        private readonly MetadataReader md;
        private readonly ProgramKinds kinds;
        private readonly MemberAccess access;
        private readonly TypeLoading loading;
        private readonly ProgramTables tables;
        private readonly VirtualCalls calls;
        private readonly StaticFields staticFields;
        private readonly QueryRows queries;

        public Reader(ProgramSource source, IReadOnlyDictionary<string, ProgramKind> foreign, Func<string, BigInteger>? texts, bool floatingPoint)
        {
            (image, referenced, this.texts, this.floatingPoint) = (source.Image, source.Referenced, texts, floatingPoint);
            (pe, md) = (image.Pe, image.Metadata);
            kinds = new(md, foreign, texts is not null, floatingPoint);
            access = new(md, kinds);
            loading = new(source, kinds);
            tables = new(image, kinds, loading, texts);
            calls = new(image, kinds, tables, Method, pending.Enqueue);
            staticFields = new(source, kinds, access, loading, tables, pending.Enqueue);
            queries = new(kinds, tables, calls);
        }

        /// <summary>The texts the contract names.</summary>
        public IReadOnlyCollection<string> Written { get; init; } = [];

        private int entry;

        /// <summary>The method that is being read and the instruction in it.</summary>
        public (int Method, int Offset) At { get; private set; }

        private readonly Dictionary<int, IReadOnlyList<string>> caught = [];
        private readonly Dictionary<int, SortedSet<int>> reads = [];
        private readonly Dictionary<int, (ProgramSearch Search, SortedSet<string> Texts)> searches = [];
        private readonly Queue<int> pending = [];

        private ProgramTypes Types => kinds.Types;

        public IReadOnlyCollection<string> ForeignEnums => kinds.ForeignEnums;

        public ProgramTables Tables => tables;

        /// <summary>A reason for each call of a method of a described string that the model does not describe, by the method and the offset of the call. It counts only if the path check refuses that call.</summary>
        public Dictionary<(int Method, int Offset), string> OfString { get; } = [];

        /// <summary>Whether the code joins strings. That alone asks for no description: before a <c>throw</c> it makes the message of an exception, about which nothing has to be known.</summary>
        public bool JoinsTexts { get; private set; }

        public (ProgramImage Image, Dictionary<FieldName, int> Named) Read(int entry, List<FieldName> named)
        {
            // The first type definition is always the module itself (ECMA-335 II.22.37).
            var module = md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1));
            if (MetadataFlags.InitializesFirst((int)module.Attributes, isModule: true) && image.Initializer(module) is not null)
            {
                throw new Refused("The assembly has a module initializer; it runs before the method and can throw.");
            }

            RequireDistinctNames();

            // The class that stands for a string has this name, in the contract and in the inputs of the search too.
            if (image.Types.Contains(ProgramStrings.Name))
            {
                throw new Refused($"The assembly has a type {ProgramStrings.Name} of its own; it could not be told from the string of .NET.");
            }

            this.entry = entry;
            At = (entry, 0);
            if (!tables.HasTexts && TakesText(entry))
            {
                tables.AskForTexts();
            }

            // Which token a part of a tuple has is known only after the code.
            var ofTuples = named.Where(n => n.Class.StartsWith(ProgramTuple.Generic, StringComparison.Ordinal)).ToList();
            var tokens = named.Except(ofTuples).ToDictionary(n => n, tables.Field);
            pending.Enqueue(entry);
            while (pending.Count > 0)
            {
                while (pending.TryDequeue(out var token))
                {
                    if (!tables.Methods.ContainsKey(token))
                    {
                        Method(token);
                    }
                }

                At = (entry, 0);
                foreach (var kind in tables.Methods.Values.SelectMany(m => m.Parameters.Concat(m.Locals).Append(m.Returns ?? ProgramKind.Other)).Concat(tables.Fields.Values.Select(f => f.Kind)).Concat(tables.Entries.Values).Concat(tables.Statics.Values.Select(s => s.Empty ?? ProgramKind.Other))
                    .Where(k => k.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List && k.Class != 0)
                    // A Nullable or a struct can stand in the signature of a delegate alone. Without its class it would count as a mere reference.
                    .Concat(tables.Externals.Values.SelectMany(e => e.Parameters.Append(e.Returns ?? ProgramKind.Other)).Where(kinds.IsNullableOrStruct)).ToList())
                {
                    tables.Class(kind.Class);
                }

                calls.Dispatch();
            }

            queries.Finish();
            DescribeTuples();
            var tuples = tables.Classes.Keys.Where(kinds.Tuples.ContainsKey).Select(t => kinds.Tuples[t]).ToList();
            foreach (var part in ofTuples)
            {
                tokens[part] = Field(part, tuples);
            }

            // It loads a type with all its fields and methods, also with those the program does not use.
            var types = Enumerable.Range(1, Types.Count).Select(Types.TokenOf).Where(t => t != 0).Select(t => (TypeDefinitionHandle)MetadataTokens.EntityHandle(t));
            if (UnknownRow(md, loading.Reached.Concat(types).ToList()) is { } row)
            {
                Refused.IfUnknown(row.Flags, row.Name);
            }

            if (loading.OfLibraries() is { } unloaded)
            {
                throw new Refused(unloaded);
            }

            // Two texts with one number are refused where those of the contract are compared with those of the code.
            var known = new Dictionary<BigInteger, string>(tables.Literals);
            foreach (var text in searches.Count > 0 ? Written : [])
            {
                known.TryAdd(texts!(text), text);
            }

            // In the order of the numbers, so that the tokens depend on nothing but the texts.
            var constants = known.Keys.Order().Select((number, at) => ProgramStrings.Constant(at, number)).ToList();
            var tokenOf = known.Keys.Order().Zip(constants, (number, constant) => (number, constant.Token)).ToDictionary(c => c.number, c => c.Token);
            Dictionary<int, string> Constants(IReadOnlyDictionary<BigInteger, string> of) => of.ToDictionary(t => tokenOf[t.Key], t => t.Value);
            foreach (var (token, text) in tables.Spelled)
            {
                tables.Set(ProgramStrings.Literal(token, tokenOf[tables.Number(text)], text));
            }

            foreach (var (token, indices) in reads)
            {
                tables.Set(ProgramStrings.Read(token, indices, Constants(tables.Literals)));
                tables.Set(DescribedExceptions.NoCharacter);
                foreach (var character in indices.Select(ProgramStrings.Character))
                {
                    tables.Set(character);
                }
            }

            foreach (var (token, (search, sought)) in searches)
            {
                tables.Set(ProgramStrings.Sought(token, search, sought, Constants(known)));
                foreach (var character in ProgramStrings.SoughtCharacters(search, sought))
                {
                    tables.Set(character);
                }
            }

            RequireForeignSequences();
            var called = tables.Methods.Values.SelectMany(m => m.Code.Instructions).Where(i => i.Op == ProgramOp.Call).Select(i => (int)i.Operand).ToHashSet();
            foreach (var number in constants.Append(ProgramStrings.Same).Where(n => called.Contains(n.Token)))
            {
                tables.Set(number);
            }

            return (new ProgramImage(entry, [.. tables.Methods.Values.OrderBy(m => m.Token != entry).ThenBy(m => m.Token)], [.. tables.Externals.Values.OrderBy(e => e.Token)],
                [.. tables.Fields.Values.OrderBy(f => f.Token)], [.. tables.Classes.Values.OrderBy(c => c.Token)],
                [.. calls.Overrides], [.. tables.Statics.Values.OrderBy(s => s.Token)], [.. cleared.Keys.Order()])
            { Texts = tables.Literals, Keyed = tables.Fields.Values.Where(f => kinds.Keyed.ContainsKey(f.Kind.Type)).ToDictionary(f => f.Token, f => kinds.Keyed[f.Kind.Type]), Caught = caught, CaughtTypes = CaughtTypes(), Entries = tables.Entries, Types = Related(), Puts = staticFields.Puts }, tokens);
        }

        /// <summary>The exact types of the sets and dictionaries that are asked, as a signature writes them.</summary>

        private Dictionary<int, int> CaughtTypes() => caught.Keys.ToDictionary(t => t, t => t == ProgramFilters.AnyType ? Types.Object : kinds.TypeOf(MetadataTokens.EntityHandle(t)).Type);

        /// <summary>The exact types with what those of the assembly derive from.</summary>
        private ProgramTypes Related()
        {
            // The enums it comes across are none the tables take over.
            var named = kinds.WithStrings();
            foreach (var token in tables.Classes.Keys.Where(t => t >> 24 == (int)HandleKind.TypeDefinition))
            {
                named.TypeOf(MetadataTokens.EntityHandle(token));
            }

            // It names more types on the way.
            for (var number = 1; number <= Types.Count; number++)
            {
                if (Types.TokenOf(number) is not 0 and var token && (TypeDefinitionHandle)MetadataTokens.EntityHandle(token) is var handle && md.GetTypeDefinition(handle) is var type)
                {
                    var parameters = type.GetGenericParameters().Select(p => md.GetGenericParameter(p).Attributes & GenericParameterAttributes.VarianceMask).ToList();
                    var context = Parameters(type);
                    Types.Derives(number, [.. type.GetInterfaceImplementations().Select(i => md.GetInterfaceImplementation(i).Interface).Append(type.BaseType).Where(b => !b.IsNil).Select(b => named.TypeOf(b, context).Type)],
                        kinds.IsClass(handle) && !kinds.IsDelegate(handle), [.. parameters.Select(p => p == GenericParameterAttributes.Covariant ? true : p == GenericParameterAttributes.Contravariant ? false : (bool?)null)]);
                }
            }

            return Types;
        }

        /// <summary>
        /// Behind an <c>IEnumerable</c> that is passed the model takes a list for granted. An object of the assembly can yield what it likes, so there must be no type of the assembly that is one (ADR-77). That counts for
        /// the class C# makes for <c>yield</c> as well, and not for those it makes for <c>[a, b]</c>, which yield the same each time. What a library does is the concern of the caller, unless the
        /// assembly says how its entries are yielded.
        /// </summary>
        private void RequireForeignSequences()
        {
            var passed = tables.Methods[entry].Parameters.Where(p => p.Shape == ProgramShape.List && Types.ArgumentOf(p.Type, ProgramTypes.Sequence) != 0).Select(p => p.Type).Distinct().ToList();
            if (passed.Count == 0)
            {
                return;
            }

            if (tables.Externals.Values.FirstOrDefault(e => e.Kind == ExternalKind.SequenceEqual && e.Token >> 24 == (int)HandleKind.MethodSpecification) is not null)
            {
                throw new Refused($"{Name(entry)} takes an IEnumerable<T>, and the program uses SequenceEqual. SequenceEqual on an IEnumerable<T> asks the comparer for pairs of entries before it knows that the lengths differ, and that is outside the profile; take arrays or lists.");
            }

            var named = kinds.WithStrings();
            var sources = md.TypeDefinitions.Where(t => !md.GetString(md.GetTypeDefinition(t).Name).StartsWith("<>z__ReadOnly", StringComparison.Ordinal)).SelectMany(t => Sources(t).Select(s => (Type: t, Source: named.TypeOf(s, Parameters(md.GetTypeDefinition(t))).Type))).ToList();
            Related();
            foreach (var (type, source) in sources.Where(s => passed.Exists(p => Types.MayConvert(s.Source, p))))
            {
                throw new Refused($"{Name(entry)} takes an IEnumerable<T>, and {kinds.NameOf(type)} of the assembly is one of it. It can yield what it likes, so such a parameter is outside the profile here; take an array or a List<T>.");
            }
        }

        /// <summary>The types that decide whether an object of the class or the interface is a sequence of the assembly: the interfaces of .NET it names, and everything else it is, if it says itself how it is read.</summary>
        private IEnumerable<EntityHandle> Sources(TypeDefinitionHandle type)
        {
            var definition = md.GetTypeDefinition(type);
            var reads = definition.GetMethods().Any(m => md.GetString(md.GetMethodDefinition(m).Name).EndsWith("GetEnumerator", StringComparison.Ordinal));
            return definition.GetInterfaceImplementations().Select(i => md.GetInterfaceImplementation(i).Interface).Where(i => reads || kinds.IsCollections(i)).Concat(reads ? [definition.BaseType] : []).Where(b => !b.IsNil);
        }

        /// <summary>The type parameters of a type, each with a number of its own.</summary>
        private ImmutableArray<ProgramKind> Parameters(TypeDefinition type) => [.. type.GetGenericParameters().Select((_, at) => ProgramKind.Object with { Type = Types.OfParameter(at) })];

        private string Name(int token) => image.MethodName(token);

        /* Tokens of a body */

        /// <summary>What the instruction names. The runtime does not run one that names nothing.</summary>
        private EntityHandle Handle(ProgramInstruction i, string from) => image.Entity((int)i.Operand) is { IsNil: false } handle ? handle
            : throw new Refused($"{from} uses the token {ProgramText.Token((int)i.Operand)} (IL offset {i.Offset}), which names nothing in the assembly; that is not valid code.", i.Offset);

        /// <summary>The type the instruction names.</summary>
        private EntityHandle Type(ProgramInstruction i, string from) => Handle(i, from) is { Kind: HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification } type ? type
            : throw new Refused($"{from} uses the token {ProgramText.Token((int)i.Operand)} (IL offset {i.Offset}), which names no type; that is not valid code.", i.Offset);

        /* Strings (ADR-21) */

        private bool TakesText(int entry)
        {
            var named = kinds.WithStrings();
            var signature = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(entry)).DecodeSignature(named, []);
            return signature.ParameterTypes.Select(named.Passed).Append(signature.ReturnType).Any(k => k.Class == ProgramStrings.Class);
        }

        /// <summary>The text an ordinal search looks for, if a literal and the comparison stand in front of the call. If the code comes there with another text, the model stops.</summary>
        private string? SoughtText(ProgramInstruction? comparison, ProgramInstruction? text)
        {
            if (comparison is not { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: (int)StringComparison.Ordinal } || text is not { Op: ProgramOp.Ldstr } || !image.IsText((int)text.Operand))
            {
                return null;
            }

            var sought = md.GetUserString(MetadataTokens.UserStringHandle((int)text.Operand & 0xFFFFFF));
            tables.Number(sought);
            return sought.Length <= ProgramStrings.MaxSought ? sought : null;
        }

        /* Methods */

        private void Method(int token)
        {
            At = (token, 0);
            var definition = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
            var name = Name(token);
            var owner = MetadataTokens.GetToken(definition.GetDeclaringType());
            var isStatic = (definition.Attributes & MethodAttributes.Static) != 0;
            var type = isStatic && !kinds.IsClass(definition.GetDeclaringType()) ? tables.Place(definition.GetDeclaringType()) : tables.Class(owner);
            var isAbstract = (definition.Attributes & MethodAttributes.Abstract) != 0;
            if (definition.RelativeVirtualAddress == 0 && (!isAbstract || token == entry))
            {
                throw new Refused($"{name} has no body.");
            }

            var signature = definition.DecodeSignature(kinds, []);
            if (token == entry)
            {
                signature = new(signature.Header, signature.ReturnType, signature.RequiredParameterCount, signature.GenericParameterCount, [.. signature.ParameterTypes.Select(kinds.Passed)]);
            }

            if (definition.GetGenericParameters().Count > 0 || signature.Header.CallingConvention != SignatureCallingConvention.Default || !CilExtractor.RunsOnlyItsIl(md, definition))
            {
                throw new Refused($"{name} is generic, synchronized or has another special form; that is outside the profile.");
            }

            Refused.IfUnknown(MetadataFlags.UnknownOfMethod((int)definition.Attributes), name);
            if (isAbstract && (definition.RelativeVirtualAddress != 0 || (definition.Attributes & MethodAttributes.Virtual) == 0))
            {
                throw new Refused($"{name} is abstract, but has a body or cannot be overridden; that is not valid code.");
            }

            // A row of its own class counts for every use, also for call, ldftn and a sealed class, for which Dispatch asks nothing.
            calls.RefuseReplaced(token, definition.GetDeclaringType());
            if (isAbstract)
            {
                // Only a virtual call names it; what runs is an override.
                tables.Set(new ProgramMethod(token, owner, false, true, [ProgramKind.Of(owner), .. signature.ParameterTypes], ProgramKinds.Returned(signature), 0, [], [], new ProgramCode(0, []), name));
                return;
            }

            var body = CilExtractor.RawBody(pe.GetSectionData(definition.RelativeVirtualAddress).GetReader()) ?? throw new Refused($"The body of {name} does not fit into its section.");
            var localsToken = ProgramDecoder.LocalsToken(body);
            if (localsToken != 0 && localsToken >> 24 != (int)HandleKind.StandaloneSignature)
            {
                throw new Refused($"The header of {name} names its local variables with the token {ProgramText.Token(localsToken)}, which names no signature; that is not valid code.");
            }

            ImmutableArray<ProgramKind> locals = localsToken == 0 ? [] : md.GetStandaloneSignature((StandaloneSignatureHandle)MetadataTokens.EntityHandle(localsToken)).DecodeLocalSignature(kinds, []);
            locals = [.. locals.Select(k => k == ProgramKinds.Handler ? ProgramBuilder.Kind : k)];
            var decoded = ProgramDecoder.Decode(body, locals.Length > 0);
            if (decoded.Code is not { } code)
            {
                throw new Refused($"{name}: {decoded.Reason}", decoded.Offset) { Opcode = decoded.Opcode };
            }

            // Concrete execution accepts floating loads. Keep them outside extraction until symbolic execution supports them.
            if (!floatingPoint && code.Instructions.FirstOrDefault(i => i.Op is ProgramOp.LdcR4 or ProgramOp.LdcR8) is { } literal)
            {
                var opcode = literal.Op == ProgramOp.LdcR4 ? 0x22 : 0x23;
                throw new Refused($"{name}: The opcode 0x{opcode.ToString("X2", CultureInfo.InvariantCulture)} at IL offset {literal.Offset.ToString(CultureInfo.InvariantCulture)} is outside the profile.", literal.Offset) { Opcode = opcode };
            }

            if (ProgramFilters.Types(code.Instructions, code.Regions) is not { } typed)
            {
                throw new Refused($"{name}: {ProgramFilters.Shape}");
            }

            code = code with { Regions = typed };
            if (!ProgramRegions.IsTidy(code))
            {
                throw new Refused($"{name} has a jump into a try or a handler, or out of one; that is not valid code.");
            }

            foreach (var named in code.Regions.Where(r => r.Catches is not null).Select(r => r.Catches!.Value))
            {
                caught[named] = Caught(named, name);
            }

            var marked = ProgramFilters.Mark(code);
            code = marked.Code ?? throw new Refused($"{name}: {marked.Reason}", marked.Offset);
            // After the types of the clauses: what a filter asks for has to be a class.
            foreach (var asked in code.Regions.Where(r => r.Filter is not null).Select(r => r.Catches!.Value).Concat(code.Instructions.Where(i => i.Op == ProgramOp.CaughtIs).Select(i => (int)i.Operand)).Distinct())
            {
                RequireException(asked, definition.GetDeclaringType(), name);
            }

            var isVirtual = MetadataFlags.IsOverridable((int)definition.Attributes, type.IsSealed);
            var method = new ProgramMethod(token, owner, isStatic, isVirtual, isStatic ? signature.ParameterTypes : [ProgramKind.Of(owner), .. signature.ParameterTypes],
                ProgramKinds.Returned(signature), localsToken, locals, body, code, name);
            // In the model a method of a struct without a result is its constructor. Any other one could only change the struct or nothing.
            if (type.IsStruct && !isStatic && method.Returns is null && !md.StringComparer.Equals(definition.Name, ".ctor"))
            {
                throw new Refused($"{name} returns nothing; such a method of a struct is outside the profile.");
            }

            tables.Set(method);
            foreach (var i in code.Instructions)
            {
                At = (token, i.Offset);
                RequireAccess(i, definition.GetDeclaringType(), name);
                switch (i.Op)
                {
                    case ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj or ProgramOp.Ldftn:
                        Reference(i, code.Instructions, name);
                        break;
                    case ProgramOp.Ldfld or ProgramOp.Stfld or ProgramOp.Ldflda:
                        if (!PartOfTuple((int)i.Operand, i.Op, name))
                        {
                            tables.Field((int)i.Operand, name);
                        }

                        break;
                    case ProgramOp.Ldstr:
                        tables.Literal((int)i.Operand, name);
                        break;
                    case ProgramOp.Ldsfld or ProgramOp.Stsfld:
                        staticFields.Read((int)i.Operand, name);
                        break;
                    case ProgramOp.Newarr:
                        NewArray(i, code.Instructions.FirstOrDefault(p => p.Next == i.Offset), definition.GetDeclaringType(), name);
                        break;
                    case ProgramOp.Isinst or ProgramOp.Castclass:
                        Tested((int)i.Operand, definition.GetDeclaringType(), name, i.Offset);
                        break;
                    case ProgramOp.Initobj:
                        Cleared(i, definition.GetDeclaringType(), name);
                        break;
                    case ProgramOp.Constrained:
                        Names(i, definition.GetDeclaringType(), name);
                        break;
                }
            }

            At = (token, 0);
            if (signature.ParameterTypes.Length > MostParameters)
            {
                throw new Refused($"{name} has more than {MostParameters} parameters; that is outside the profile.");
            }

            if (loading.OfMethod((MethodDefinitionHandle)MetadataTokens.EntityHandle(token), code, localsToken) is { } unloaded)
            {
                throw new Refused(unloaded);
            }

            // Before the passes: this one gives the method more variables, and what it leaves has to be read by them.
            code = Each(method, code, out method);
            tables.Set(method with { Code = Passes.Aggregate(code, (read, pass) => pass(this, method, read)) });
        }

        /* What follows the reading of a method */

        /// <summary>
        /// What is done with the code of a method when every token in it has its row, from the first to the last. Each pass gets the method with the code as it was read, and the code that the one
        /// before left. Lean marks the same again when it decodes (<c>loadAll</c> in <c>proofs/Selvage/Program/Decode.lean</c>); that the two agree is part of every proof. A new pass gets its place
        /// here, with the reason for it.
        /// </summary>
        private static readonly ImmutableArray<Func<Reader, ProgramMethod, ProgramCode, ProgramCode>> Passes =
        [
            // First: a lock is known by the address of its variable directly before the call, which the passes for addresses would refuse. Lean begins with it as well.
            (reader, method, code) => reader.Locks(method, code),
            // Before the next one, which changes the address of a variable that builds a text, and before the addresses, which take out every initobj.
            (reader, method, code) => reader.RequireSameType(method, code),
            // This one and the next two before the addresses: what they give a meaning is an address that would be refused there. Each looks for a shape of its own, so among the three the order is free.
            (_, method, code) => ProgramBuilder.Resolve(code, method.Locals),
            (reader, method, code) => ProgramQuestions.Resolve(code, method.Locals, reader.tables.Externals),
            (reader, method, code) => reader.ValuesAsTexts(method, code),
            // After everything that gives an address a meaning: an address that is left is refused.
            (reader, method, code) => reader.Addresses(method, code),
            // After the addresses, as in Lean. The pass before looks at no static field.
            (reader, _, code) => reader.Constants(code),
            // Anywhere: no other pass looks at a call of Array.Empty, and no token is both that and a constant.
            (reader, _, code) => reader.EmptyArrays(code),
            // Last, as in Lean: it marks null directly before a comparison as the code then stands.
            (reader, _, code) => reader.tables.HasTexts ? ProgramStrings.Resolve(code) : code,
        ];

        private ProgramCode Locks(ProgramMethod method, ProgramCode code)
        {
            var monitors = tables.Externals.Values.ToLookup(e => e.Kind, e => e.Token);
            code = ProgramRegions.Locks(code, monitors[ExternalKind.MonitorEnter].ToHashSet(), monitors[ExternalKind.MonitorExit].ToHashSet());
            return code.Instructions.FirstOrDefault(i => i.Op == ProgramOp.Call && tables.Externals.TryGetValue((int)i.Operand, out var e) && e.Kind is ExternalKind.MonitorEnter or ExternalKind.MonitorExit) is not { } open ? code
                : throw new Refused($"{method.Name} calls {tables.Externals[(int)open.Operand].Name} otherwise than lock does (IL offset {open.Offset}); that is outside the profile.", open.Offset);
        }

        private ProgramCode ValuesAsTexts(ProgramMethod method, ProgramCode code)
        {
            var written = ProgramWritten.Resolve(code, tables.Externals);
            return ProgramWritten.Left(code, written, tables.Externals) is not { } text ? written
                : throw new Refused($"{method.Name} asks for the text of a value (IL offset {text.Offset}) in a way that is outside the profile. Described are ToString(CultureInfo.InvariantCulture) of an int or a long and ToString() of an enum of the assembly, on a variable or a field.", text.Offset);
        }

        private ProgramCode Addresses(ProgramMethod method, ProgramCode code)
        {
            var described = tables.Methods.Values.Where(m => ProgramOptional.IsClass(m.Owner) || m.Owner == ProgramImmutable.Class).ToLookup(m => m.Returns is null, m => m.Token);
            var numbers = tables.Externals.Values.Where(e => e.Kind is ExternalKind.BigInteger or ExternalKind.Decimal).ToLookup(e => e.Operation!.Split(' ')[0], e => e);
            var (resolved, left) = ProgramAddresses.Resolve(code, described[false].Concat(numbers[".is"].Select(e => e.Token)).ToHashSet(), described[true].Concat(tables.Externals.Values.Where(ProgramDecimal.Makes).Select(e => e.Token)).ToHashSet(), Structs(method),
                numbers[".const"].Concat(numbers[".decConst"]).Where(e => e.Operation is ProgramBigInteger.Zero or ProgramDecimal.Zero).Select(e => e.Token).ToHashSet(),
                described[false].Where(t => tables.Methods[t].Parameters.Count == 2).ToHashSet());
            if (left is null)
            {
                return resolved.Instructions.FirstOrDefault(i => i.Op == ProgramOp.Call && made.ContainsKey((int)i.Operand)) is not { } inPlace ? resolved
                    : throw new Refused($"{method.Name} makes a tuple directly in a variable, with a jump (?:, ??, &&, || or switch) in one of its parts (IL offset {inPlace.Offset}); put the value of that part into a variable first.", inPlace.Offset);
            }

            RequireNoMemberOfAPart(code, method.Name);
            throw new Refused($"{method.Name} uses the address of a variable or a field for something else than reading a struct of the assembly or a Nullable<T> of an integer type, bool or an enum, asking a BigInteger for IsZero or IsOne, or making a decimal (IL offset {left.Offset}); that is outside the profile.", left.Offset);
        }

        /// <summary>The constants of decimal are members of the table. The one store to a constant field is in the static constructor, which is never read as a method.</summary>
        private ProgramCode Constants(ProgramCode code)
            => code with { Instructions = [.. code.Instructions.Select(i => i.Op == ProgramOp.Ldsfld && (tables.Methods.ContainsKey((int)i.Operand) || tables.Externals.ContainsKey((int)i.Operand)) ? i with { Op = ProgramOp.Call } : i)] };

        /// <summary><c>Array.Empty</c> returns the same object every time, as the load of a field does.</summary>
        private ProgramCode EmptyArrays(ProgramCode code)
            => code with { Instructions = [.. code.Instructions.Select(i => i.Op == ProgramOp.Call && tables.Statics.ContainsKey((int)i.Operand) ? i with { Op = ProgramOp.Ldsfld } : i)] };

        /// <summary>The structs of the assembly in a method, and what it calls on them.</summary>
        private ProgramAddresses.Structs Structs(ProgramMethod method)
        {
            var called = method.Code.Instructions.Where(i => i.Op == ProgramOp.Call).Select(i => (int)i.Operand).Distinct()
                .Where(t => MetadataTokens.EntityHandle(t).Kind == HandleKind.MethodDefinition)
                .Select(t => (Token: t, Definition: md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(t))))
                .Where(m => (m.Definition.Attributes & MethodAttributes.Static) == 0 && kinds.IsStruct(MetadataTokens.GetToken(m.Definition.GetDeclaringType())))
                .ToLookup(m => ProgramKinds.Returned(m.Definition.DecodeSignature(kinds, [])) is null, m => m.Token);
            var types = method.Parameters.Concat(method.Locals).Select(k => k.Class).Where(kinds.IsStruct)
                .Concat(method.Code.Instructions.Where(i => i.Op == ProgramOp.Initobj).Select(i => (int)i.Operand).Where(t => kinds.IsStruct(t) || cleared.ContainsKey(t))).ToHashSet();
            return new(types, called[false].ToHashSet(), called[true].Concat(made.Keys).ToHashSet(), method.Parameters, method.Locals);
        }

        /// <summary>The class an object is tested for or cast to. An object knows its classes of this assembly, no interfaces and no type arguments.</summary>
        private void Tested(int token, TypeDefinitionHandle from, string name, int offset)
        {
            if (image.Entity(token) is not { Kind: HandleKind.TypeDefinition } handle)
            {
                throw new Refused($"{name} asks for a type that is no ordinary class of the assembly (IL offset {offset}); that is outside the profile.");
            }

            var type = (TypeDefinitionHandle)handle;
            if (access.ToType(type, from, name, offset) is { } reason)
            {
                throw new Refused(reason);
            }

            tables.Class(token);
        }

        /// <summary>What <c>initobj</c> puts into a struct of the assembly, a <c>BigInteger</c> or a <c>decimal</c>. Any other type it names counts as a <c>Nullable</c> (<see cref="ProgramAddresses"/>).</summary>
        private void Cleared(ProgramInstruction i, TypeDefinitionHandle from, string name)
        {
            var (type, token) = (Type(i, name), (int)i.Operand);
            if (kinds.IsStruct(token))
            {
                Tested(token, from, name, i.Offset);
                tables.Set(ProgramStruct.ZeroMethod(token, tables.Classes[token].Name));
            }
            else if (TupleOf(type) is { } tuple)
            {
                tables.Class(tuple.Token);
                cleared[token] = tuple;
            }
            else if (kinds.IsBigInteger(type))
            {
                tables.Set(ProgramBigInteger.Empty(token));
            }
            else if (kinds.IsDecimal(type))
            {
                tables.Set(ProgramDecimal.Empty(token));
            }
        }

        /// <summary>
        /// Whether <c>initobj</c> names the type of the variable or the field. It writes as many zeros as the type it names is long, whatever lies there, and the model puts a
        /// new value in the place of the old one. An <c>initobj</c> without an address directly in front of it is refused by <see cref="ProgramAddresses"/>.
        /// </summary>
        private ProgramCode RequireSameType(ProgramMethod method, ProgramCode code)
        {
            // A variable that is not there counts as one of another type.
            foreach (var (address, init) in code.Instructions.Zip(code.Instructions.Skip(1)).Where(p => p.Second.Op == ProgramOp.Initobj))
            {
                var at = (int)address.Operand;
                ProgramKind? held = address.Op switch
                {
                    ProgramOp.Ldarga => method.Parameters.ElementAtOrDefault(at),
                    ProgramOp.Ldloca => method.Locals.ElementAtOrDefault(at),
                    // Not from the table of fields: there one with a struct counts as unknown.
                    ProgramOp.Ldflda when MetadataTokens.EntityHandle(at).Kind == HandleKind.FieldDefinition => md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(at)).DecodeSignature(kinds, []),
                    _ => null,
                };
                if (held == ProgramBuilder.Kind)
                {
                    throw new Refused($"{method.Name} starts to build a text without the constructor (IL offset {init.Offset}), as default does; that is outside the profile.", init.Offset);
                }

                if (held is { } kind && kind != kinds.Cleared(Type(init, method.Name)))
                {
                    throw new Refused($"{method.Name} clears a variable with an initobj for another type (IL offset {init.Offset}); that is outside the profile.", init.Offset);
                }
            }

            return code;
        }

        /* Arrays (ADR-29) */

        /// <summary>
        /// The type of the entries of a new array. An open class is one here, because the array has exactly this type; in a field, a parameter or a result it is not
        /// (<see cref="ProgramKinds.GetSZArrayType"/>).
        /// </summary>
        private void NewArray(ProgramInstruction i, ProgramInstruction? before, TypeDefinitionHandle from, string name)
        {
            if (before is not { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: >= 0 and <= ProgramArrays.MaxLength })
            {
                throw new Refused($"{name} creates an array whose length is no constant from 0 to {ProgramArrays.MaxLength.ToString(CultureInfo.InvariantCulture)} (IL offset {i.Offset}); that is outside the profile.");
            }

            var (type, token) = (Type(i, name), (int)i.Operand);
            var named = kinds.Named(type);
            var entry = named.ToEntry();
            if (entry == ProgramKind.Of(ProgramStrings.Class) && !tables.AskForTexts())
            {
                // Nothing but null goes into it until the strings are described.
                entry = ProgramKind.Object;
            }
            else if (!entry.IsInteger && entry.Shape != ProgramShape.Bool && !kinds.IsObject(entry))
            {
                throw new Refused($"{name} creates an array of {kinds.Describe(type)} (IL offset {i.Offset}); a new array holds integers, bool, enums, strings or objects of a class of the assembly.");
            }

            if (type.Kind == HandleKind.TypeDefinition && access.ToType((TypeDefinitionHandle)type, from, name, i.Offset) is { } reason)
            {
                throw new Refused(reason);
            }

            tables.SetEntry(token, entry with { Type = named.Type });
        }

        /// <summary><c>Array.Empty</c>: the call stands for the load of a field with one empty array.</summary>
        private bool Empty(GenericCall c)
        {
            if (tables.Statics.ContainsKey(c.Token))
            {
                return true;
            }

            var named = kinds.WithStrings();
            // Whether the runtime finds a type of another assembly, and gives access to it, is not known here.
            if (c.Specification.DecodeSignature(named, []) is not [var entry] || named.NamesOther)
            {
                return false;
            }

            // Without parameters, and it returns an array of its type parameter.
            if (!kinds.IsCollections(c.Member.Parent) || !HasOneTypeParameter(c, "System.Array", out var signature) || !md.StringComparer.Equals(c.Member.Name, "Empty") || !ProgramKinds.Whole(signature, 0, 0x1D, 0x1E, 0))
            {
                return false;
            }

            var array = Types.ArrayOf(entry.Type);
            if (entry == ProgramKind.Of(ProgramStrings.Class) && !tables.AskForTexts())
            {
                entry = ProgramKind.Object;
            }
            else if (!entry.IsInteger && entry.Shape is not (ProgramShape.Bool or ProgramShape.Reference))
            {
                return false;
            }

            tables.Set(new ProgramStatic(c.Token, 0, false, 0, "System.Array::Empty") { Empty = kinds.IsNullableOrStruct(entry) ? ProgramKind.Other : entry.ToEntry(), Type = array });
            return true;
        }

        /// <summary>
        /// The exceptions of the model a <c>catch</c> of the type catches (sources of the runtime: the classes the exceptions derive from). One that is not named there,
        /// also every one of the assembly, is <c>other</c>; the model stops where a <c>catch</c> might or might not catch it.
        /// </summary>
        private IReadOnlyList<string> Caught(int token, string from)
        {
            if (token == ProgramFilters.AnyType)
            {
                return [.. ProgramKinds.Exceptions.Values, "other"];
            }

            RequireType(token, from);
            var handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind == HandleKind.TypeDefinition)
            {
                loading.Reach((TypeDefinitionHandle)handle);
                return [];
            }

            if (handle.Kind != HandleKind.TypeReference)
            {
                throw new Refused($"{from} has a catch for a generic type or a type parameter; that is outside the profile.");
            }

            var name = kinds.Parent(handle).Name;
            var types = ProgramKinds.Exceptions.Where(e => name == e.Key || (Bases.TryGetValue(e.Key, out var type) && type == name) || name is "System.SystemException" or "System.Exception" or "System.Object").Select(e => e.Value).ToList();
            if (types.Count > 0 && !kinds.IsCore(handle))
            {
                throw new Refused($"{from} has a catch for {name}, which is not that of the core library; that is outside the profile.");
            }

            return name is "System.Exception" or "System.Object" ? [.. types, "other"] : types;
        }

        /// <summary>The token of a clause or of a filter names a type that is there. The runtime does not run a method with another one.</summary>
        private void RequireType(int token, string from)
        {
            var (row, types) = (token & 0xFFFFFF, (token >> 24) switch { 0x01 => md.TypeReferences.Count, 0x02 => md.TypeDefinitions.Count, 0x1B => int.MaxValue, _ => 0 });
            if (row == 0 || row > types)
            {
                throw new Refused($"{from} has a catch for something that is no type of the assembly (token 0x{token.ToString("X8", CultureInfo.InvariantCulture)}); the runtime does not run such a method.");
            }
        }

        /// <summary>
        /// The type a filter asks for is known to be a class, and <see cref="Caught"/> names its exceptions. The metadata here does not say whether a type
        /// of another assembly is an interface, and there every exception would have to be looked at: each one is of <c>ISerializable</c>.
        /// </summary>
        private void RequireException(int token, TypeDefinitionHandle from, string name)
        {
            if (token != ProgramFilters.AnyType)
            {
                RequireType(token, name);
            }

            var handle = token == ProgramFilters.AnyType ? default : MetadataTokens.EntityHandle(token);
            var known = token == ProgramFilters.AnyType || handle.Kind switch
            {
                HandleKind.TypeDefinition => kinds.IsClass((TypeDefinitionHandle)handle) && md.GetTypeDefinition((TypeDefinitionHandle)handle).GetGenericParameters().Count == 0 && access.IsVisible((TypeDefinitionHandle)handle, from),
                HandleKind.TypeReference => kinds.IsCore(handle) && kinds.Parent(handle).Name is var type
                    && (ProgramKinds.Exceptions.ContainsKey(type) || type is "System.Exception" or "System.SystemException" or "System.Object" || ProgramFilters.CoreExceptions.Contains(type)),
                _ => false,
            };
            if (!known)
            {
                throw new Refused($"{name} asks in an exception filter (when) for {(handle.Kind == HandleKind.TypeDefinition ? kinds.NameOf((TypeDefinitionHandle)handle) : kinds.Parent(handle).Name)}. Known there are the exceptions of System.Runtime and the classes of the assembly, "
                    + "no interfaces and no types of other assemblies; that is outside the profile.");
            }

            caught[token] = Caught(token, name);
        }

        /// <summary>The exceptions that derive from another one than <c>SystemException</c>.</summary>
        private static readonly Dictionary<string, string> Bases = new(StringComparer.Ordinal)
        {
            ["System.OverflowException"] = "System.ArithmeticException",
            ["System.DivideByZeroException"] = "System.ArithmeticException",
            ["System.ArgumentNullException"] = "System.ArgumentException",
            ["System.ArgumentOutOfRangeException"] = "System.ArgumentException",
        };

        /* Members of .NET */

        /// <summary>An instruction that names a member of .NET: what the methods of <see cref="Described"/> need of it.</summary>
        /// <param name="Call">The instruction.</param>
        /// <param name="Code">The instructions of the method it stands in.</param>
        /// <param name="From">The name of that method.</param>
        /// <param name="Arguments">The type arguments of the type.</param>
        private sealed record CallSite(ProgramInstruction Call, IReadOnlyList<ProgramInstruction> Code, string From, MemberReference Member, string Type, ImmutableArray<ProgramKind> Arguments, string Name, MethodSignature<ProgramKind> Signature)
        {
            public int Token { get; } = (int)Call.Operand;

            /// <summary>The type and the name, as messages and proofs name the member.</summary>
            public string FullName { get; } = $"{Type}::{Name}";

            /// <summary>The instruction before the call.</summary>
            public ProgramInstruction? Before { get; } = Ahead(Code, Call);

            /// <summary>The one before <see cref="Before"/>.</summary>
            public ProgramInstruction? SecondBefore => Before is { } before ? Ahead(Code, before) : null;

            /// <summary>The instruction behind the call.</summary>
            public ProgramInstruction? After => Code.FirstOrDefault(p => p.Offset == Call.Next);

            // A neighbour in the list need not be one in the method: ProgramFilters.Mark takes instructions out and puts others in.
            private static ProgramInstruction? Ahead(IReadOnlyList<ProgramInstruction> code, ProgramInstruction of) => code.FirstOrDefault(p => p.Next == of.Offset);
        }

        /// <summary>The call of a generic method of .NET, which a token of its own names together with its type arguments (ECMA-335 II.22.29).</summary>
        private sealed record GenericCall(int Token, MethodSpecification Specification, MemberReference Member);

        /// <summary>
        /// What the model knows about a member of .NET. Each method takes the call and describes it, or leaves it to the next one. The order counts: a later one may take a member that an earlier one left, and the
        /// last one takes every call as one nothing is known about. A new member gets a line here, or in <see cref="DescribedGeneric"/> if the method itself has type parameters.
        /// </summary>
        private static readonly ImmutableArray<Func<Reader, CallSite, bool>> Described =
        [
            (r, c) => r.AsText(c),
            (r, c) => r.MakesTuple(c),
            (r, c) => r.RuntimeCall(c),
            (r, c) => r.InitOfObject(c),
            (r, c) => r.BaseOfException(c),
            (r, c) => r.OfDelegate(c),
            (r, c) => r.Monitor(c),
            (r, c) => r.Each(c),
            (r, c) => r.Dispose(c),
            (r, c) => r.OfListOrComparer(c),
            (r, c) => r.Asked(c),
            (r, c) => r.OfBigInteger(c),
            (r, c) => r.OfDecimal(c),
            (r, c) => r.OfBuilder(c),
            (r, c) => r.OfNullable(c),
            (r, c) => r.OfImmutable(c),
            (r, c) => r.StringCall(c),
            (r, c) => r.Opaque(c),
        ];

        /// <summary>The same for the methods with type parameters, such as those of <c>Enumerable</c>. One that none of them takes is refused.</summary>
        private static readonly ImmutableArray<Func<Reader, GenericCall, bool>> DescribedGeneric =
        [
            (r, c) => r.Empty(c),
            (r, c) => r.Predicate(c),
            (r, c) => r.Search(c),
            (r, c) => r.Queried(c),
            (r, c) => r.OrDefault(c),
            (r, c) => r.Linq(c),
        ];

        /// <param name="code">The instructions of the method it stands in.</param>
        private void Reference(ProgramInstruction i, IReadOnlyList<ProgramInstruction> code, string from)
        {
            var token = (int)i.Operand;
            var handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind == HandleKind.MethodDefinition)
            {
                var definition = md.GetMethodDefinition((MethodDefinitionHandle)handle);
                var owner = definition.GetDeclaringType();
                if (kinds.IsDelegate(owner))
                {
                    loading.Reach(owner);
                    Refused.IfUnknown(kinds.UnknownOfDelegate(owner), kinds.NameOf(owner));
                    Refused.IfUnknown(MetadataFlags.UnknownOfMethod((int)definition.Attributes), Name(token));
                    if (md.GetTypeDefinition(owner).GetGenericParameters().Count > 0)
                    {
                        throw new Refused($"{from} uses {Name(token)}; a generic delegate type of the assembly is outside the profile.");
                    }

                    if (md.StringComparer.Equals(definition.Name, ".ctor") && !ProgramKinds.IsConstructorOfDelegate(md.GetBlobReader(definition.Signature)))
                    {
                        throw new Refused($"{from} uses {Name(token)}, a constructor of a delegate that does not take an object and the address of a method; that is outside the profile.");
                    }

                    Delegate(token, md.GetString(definition.Name), definition.DecodeSignature(kinds, []), kinds.Invoked(owner));
                    return;
                }

                // Such a method has no body to run; only a virtual call finds an override.
                if (i.Op != ProgramOp.Callvirt && (definition.Attributes & MethodAttributes.Abstract) != 0)
                {
                    throw new Refused($"{from} uses the abstract method {Name(token)} without a virtual call (IL offset {i.Offset}); that is not valid code.");
                }

                if (i.Op == ProgramOp.Newobj)
                {
                    if (!md.StringComparer.Equals(definition.Name, ".ctor") || (md.GetTypeDefinition(owner).Attributes & TypeAttributes.Abstract) != 0)
                    {
                        throw new Refused($"{from} creates an object with {Name(token)}, which is no constructor of a class that can have objects (IL offset {i.Offset}); that is not valid code.");
                    }

                    calls.Creates(MetadataTokens.GetToken(owner));
                }
                else if (i.Op == ProgramOp.Callvirt)
                {
                    calls.Calls(token);
                }

                pending.Enqueue(token);
                return;
            }

            if (handle.Kind == HandleKind.MethodSpecification && Generic((MethodSpecificationHandle)handle, i, from))
            {
                return;
            }

            if (handle.Kind != HandleKind.MemberReference || i.Op == ProgramOp.Ldftn)
            {
                throw new Refused($"{from} uses a generic method or takes the address of a method of another assembly (IL offset {i.Offset}); that is outside the profile.");
            }

            var member = md.GetMemberReference((MemberReferenceHandle)handle);
            var (type, arguments) = kinds.Parent(member.Parent);
            var call = new CallSite(i, code, from, member, type, arguments, md.GetString(member.Name), member.DecodeMethodSignature(kinds, arguments));
            RequireDeclared((MemberReferenceHandle)handle, i, from);
            foreach (var describe in Described)
            {
                if (describe(this, call))
                {
                    return;
                }
            }
        }

        /// <summary>The call of a generic method, or false if the instruction is no call.</summary>
        private bool Generic(MethodSpecificationHandle handle, ProgramInstruction i, string from)
        {
            var specification = md.GetMethodSpecification(handle);
            var member = specification.Method.Kind == HandleKind.MemberReference ? md.GetMemberReference((MemberReferenceHandle)specification.Method) : (MemberReference?)null;
            // C# calls a generic member for a hole that is no string.
            if (member is { } hole && kinds.IsBuilder(hole.Parent))
            {
                throw new Refused(OtherHole(from, hole, i));
            }

            if (i.Op != ProgramOp.Call)
            {
                return false;
            }

            if (member is not { } known || !Describe(new((int)i.Operand, specification, known)))
            {
                throw new Refused($"{from} uses a generic method outside the profile (IL offset {i.Offset}). Of System.Linq it holds Any, Count, and All, Any, Count, First and FirstOrDefault with a condition, for entries that are no structs, Where and Select with ToArray or ToList behind them, for entries that are no structs or strings, and SequenceEqual with an explicit supported comparer or two Reverse<int> calls on int arrays.");
            }

            RequireDeclared((MemberReferenceHandle)specification.Method, i, from);
            return true;
        }

        /// <summary>Describes the call of a generic method, or returns false if none of <see cref="DescribedGeneric"/> takes it.</summary>
        private bool Describe(GenericCall call)
        {
            foreach (var describe in DescribedGeneric)
            {
                if (describe(this, call))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Takes the call if there is a description of it.</summary>
        private bool Takes(CallSite c, ProgramExternal? described)
        {
            if (described is null)
            {
                return false;
            }

            tables.Set(described with { Token = c.Token });
            return true;
        }

        private bool InitOfObject(CallSite c)
            => c.Name == ".ctor" && c.Call.Op == ProgramOp.Call && c.Type == "System.Object" && kinds.IsCore(c.Member.Parent)
                && Takes(c, new ProgramExternal(c.Token, ExternalKind.ObjectInit, [], null, "System.Object::.ctor"));

        private bool OfDelegate(CallSite c)
        {
            if (!ProgramKinds.IsActionOrFunc(c.Type) || !kinds.IsCore(c.Member.Parent) || c.Name is not (".ctor" or "Invoke"))
            {
                return false;
            }

            Delegate(c.Token, c.Name, c.Signature, kinds.Invoked(c.Member.Parent));
            return true;
        }

        private bool Dispose(CallSite c)
        {
            if (c.Type != "System.IDisposable" || c.Name != "Dispose" || c.Call.Op != ProgramOp.Callvirt || !kinds.IsCore(c.Member.Parent) || c.Signature.ParameterTypes.Length != 0)
            {
                return false;
            }

            calls.CallsDispose(c.Token);
            if (!tables.Methods.ContainsKey(c.Token))
            {
                tables.Set(new ProgramMethod(c.Token, 0, false, true, [ProgramKind.Object with { Type = kinds.TypeOf(c.Member.Parent).Type }], null, 0, [], [], new ProgramCode(0, []), c.FullName));
            }

            return true;
        }

        private bool OfBigInteger(CallSite c) => c.Call.Op == ProgramOp.Call && kinds.IsBigInteger(c.Member.Parent) && Takes(c, Computed(c.Member, c.Name));

        private bool OfDecimal(CallSite c)
            => c.Call.Op is ProgramOp.Call or ProgramOp.Newobj && kinds.IsDecimal(c.Member.Parent) && Computed(c.Member, c.Name) is { } calculated
                && (c.Call.Op == ProgramOp.Call || ProgramDecimal.Makes(calculated)) && Takes(c, calculated);

        /// <summary>A member of the builder of interpolated texts. One that is not described is refused.</summary>
        private bool OfBuilder(CallSite c)
        {
            if (!kinds.IsBuilder(c.Member.Parent))
            {
                return false;
            }

            tables.Set(ProgramBuilder.Member(c.Token, c.Name, md.GetBlobBytes(c.Member.Signature)) is { } part && (c.Call.Op == ProgramOp.Call || (c.Call.Op == ProgramOp.Newobj && part.Operation == ProgramBuilder.Start)) ? part : throw new Refused(OtherHole(c.From, c.Member, c.Call)));
            // Without a description of strings no path with it is valid, and the program is read again.
            JoinsTexts = true;
            if (tables.HasTexts)
            {
                tables.Class(ProgramStrings.Class);
            }

            return true;
        }

        private bool OfNullable(CallSite c)
        {
            var op = c.Call.Op;
            if (c.Type != "System.Nullable`1" || !kinds.IsCollections(c.Member.Parent) || c.Arguments is not [var held] || ProgramKinds.Optional(held) is not { } optional
                || op != (c.Name == ".ctor" && op == ProgramOp.Newobj ? ProgramOp.Newobj : ProgramOp.Call)
                || ProgramOptional.Method(c.Token, optional.Class, c.Name, c.Signature.ParameterTypes.Length) is not { } method)
            {
                return false;
            }

            tables.Class(optional.Class);
            tables.Set(method);
            if (c.Name == "get_Value")
            {
                tables.Set(DescribedExceptions.NoValue);
            }

            return true;
        }

        /// <summary>A member of <c>ImmutableArray</c> (ADR-77).</summary>
        private bool OfImmutable(CallSite c)
        {
            if (c.Type != ProgramTypes.Immutable || !kinds.IsImmutables(c.Member.Parent))
            {
                return false;
            }

            if (c.Call.Op != ProgramOp.Call || c.Arguments is not [var entry] || kinds.TypeOf(c.Member.Parent) is not { Shape: ProgramShape.Array } self
                || ProgramImmutable.Member(c.Token, c.Name, self, entry, c.Signature, isValue: kinds.IsNullableOrStruct(entry)) is not { } method)
            {
                throw new Refused($"{c.From} uses {c.FullName} (IL offset {c.Call.Offset}), which is outside the profile. Of an ImmutableArray<T> described are Length, IsEmpty, IsDefault, IsDefaultOrEmpty, == and !=, All and Any, and the indexer unless the entries are strings, structs or tuples.");
            }

            if (kinds.IsString(entry))
            {
                tables.AskForTexts();
            }

            tables.Set(ProgramImmutable.Row);
            tables.Set(method);
            return true;
        }

        /// <summary>A member of <c>string</c> (ADR-21, ADR-28, ADR-31, ADR-60). Without a description of strings it stays unknown, and the program is read again.</summary>
        private bool StringCall(CallSite c)
        {
            if (c.Type != ProgramStrings.Name || !kinds.IsCollections(c.Member.Parent))
            {
                return false;
            }

            var (i, token, name) = (c.Call, c.Token, c.Name);
            var strings = c.Member.DecodeMethodSignature(kinds.WithStrings(), []);
            if (ProgramStrings.Method(token, name, !strings.Header.IsInstance, strings.ParameterTypes) is { } described && tables.AskForTexts())
            {
                tables.Class(ProgramStrings.Class);
                tables.Set(described);
                return true;
            }

            if (i.Op == ProgramOp.Call && ProgramStrings.Join(token, name, !strings.Header.IsInstance, strings.ParameterTypes) is { } join)
            {
                JoinsTexts = true;
                if (tables.HasTexts)
                {
                    tables.Class(ProgramStrings.Class);
                    tables.Set(join);
                    return true;
                }
            }

            if (name == "get_Chars" && strings.Header.IsInstance && strings.ParameterTypes is [{ Shape: ProgramShape.Int32 }] && tables.AskForTexts())
            {
                if (c.Before is not { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: >= 0 and <= ProgramStrings.MaxIndex } index)
                {
                    throw new Refused($"{c.From} reads a character of a string at an index that is no constant from 0 to {ProgramStrings.MaxIndex.ToString(CultureInfo.InvariantCulture)} (IL offset {i.Offset}); that is outside the profile.");
                }

                // Which literals there are is only known at the end.
                tables.Class(ProgramStrings.Class);
                reads.TryAdd(token, []);
                reads[token].Add((int)index.Operand);
                tables.Set(ProgramStrings.Read(token, [], new Dictionary<int, string>()));
                return true;
            }

            if (ProgramStrings.Search(name, !strings.Header.IsInstance, strings.ParameterTypes) is { } search && tables.AskForTexts())
            {
                tables.Class(ProgramStrings.Class);
                searches.TryAdd(token, (search, new SortedSet<string>(StringComparer.Ordinal)));
                if (search.OfText)
                {
                    searches[token].Texts.Add(SoughtText(c.Before, c.SecondBefore) ?? throw new Refused(
                        $"{c.From} uses {c.FullName} with something else than a constant text of up to {ProgramStrings.MaxSought.ToString(CultureInfo.InvariantCulture)} characters and StringComparison.Ordinal (IL offset {i.Offset}); that is outside the profile."));
                }

                tables.Set(ProgramStrings.Sought(token, search, [], new Dictionary<int, string>()));
                return true;
            }

            // A string is no object for the check of the stack. Before a throw the call may stand; elsewhere the path is invalid, and this says why.
            if (tables.HasTexts && i.Op != ProgramOp.Newobj && c.Signature.Header.IsInstance)
            {
                OfString[At] = $"The method {c.From} uses {c.FullName}, which is not part of the assembly (IL offset {i.Offset}).";
            }

            return false;
        }

        /// <summary>Every other member: nothing is known about what it does, and only an exception of .NET has a name.</summary>
        private bool Opaque(CallSite c)
        {
            var (token, signature) = (c.Token, c.Signature);
            ProgramKind[] self = signature.Header.IsInstance && c.Call.Op != ProgramOp.Newobj ? [ProgramKind.Object] : [];
            var external = new ProgramExternal(token, ExternalKind.Opaque, [.. self, .. signature.ParameterTypes], ProgramKinds.Returned(signature), c.FullName) { Type = kinds.TypeOf(c.Member.Parent).Type };
            if (tables.Externals.TryGetValue(token, out var earlier) && earlier.Parameters.Count != external.Parameters.Count)
            {
                throw new Refused($"{c.From} uses {external.Name} both as a call and to create an object; that is outside the profile.");
            }

            tables.Set(external);
            if (c.Call.Op == ProgramOp.Newobj && ProgramKinds.Exceptions.TryGetValue(c.Type, out var exception) && kinds.IsCore(c.Member.Parent) && external.Parameters.All(p => p.Shape == ProgramShape.Reference))
            {
                tables.Set(external with { Kind = ExternalKind.Exception, Exception = exception });
            }

            return true;
        }

        private string OtherHole(string from, MemberReference member, ProgramInstruction i)
            => $"{from} builds a text with {md.GetString(member.Name)} (IL offset {i.Offset}) in a way C# does not use for holes that are strings without an alignment and a format; that is outside the profile.";

        /// <summary>
        /// The runtime looks for a member of another assembly by its name and its whole signature, without the type arguments, and throws a <c>MissingMethodException</c> where there is none, whether the code comes to it or not.
        /// The model describes the member that is there, or takes its types from the reference, so a reference to one that is not there is refused.
        /// </summary>
        private void RequireDeclared(MemberReferenceHandle handle, ProgramInstruction i, string from)
        {
            var member = md.GetMemberReference(handle);
            if (referenced.Lacks(handle, i.Op, kinds.IsBuilder(member.Parent) || TupleOf(member.Parent) is not null || (kinds.IsDecimal(member.Parent) && Computed(member, md.GetString(member.Name)) is { } result && ProgramDecimal.Makes(result))) is { } lacks)
            {
                throw new Refused($"{from} uses {kinds.Parent(member.Parent).Name}::{md.GetString(member.Name)}{lacks} (IL offset {i.Offset}); {(lacks.Contains(", but ", StringComparison.Ordinal) ? "that is outside the profile" : "the runtime throws there")}.");
            }
        }

        /// <summary>
        /// A method of .NET whose meaning the model states itself (ADR-14): what it does was read in the sources of the runtime, and the tests compare both.
        /// Name, type, number of parameters and the assembly have to be right; everything else stays unknown.
        /// </summary>
        private bool OfListOrComparer(CallSite c)
        {
            var (member, type) = (c.Member, c.Type);
            if (!kinds.IsCollections(member.Parent) || c.Arguments is not [{ Type: not 0 } entry])
            {
                return false;
            }

            if ((type is ProgramTypes.List || ProgramKinds.IsReadOnlyList(type)) && entry == kinds.GetPrimitiveType(PrimitiveTypeCode.String))
            {
                tables.AskForTexts();
            }

            var list = type is ProgramTypes.List || ProgramKinds.IsReadOnlyList(type) && !kinds.HasReadOnlyLists ? kinds.ListOf(entry) with { Type = Types.Of(type, entry.Type) } : ProgramKind.Object;
            var signature = md.GetBlobReader(member.Signature);
            // ECMA-335 II.23.2.2. Match the open signature before substituting the arguments.
            return Takes(c, (type, c.Name) switch
            {
                ("System.Collections.Generic.List`1", "get_Count") when list.Shape == ProgramShape.List && ProgramKinds.Whole(signature, 0x20, 0, 0x08)
                    => new(0, ExternalKind.ListCount, [list], ProgramKind.Int32, "System.Collections.Generic.List::get_Count"),
                ("System.Collections.Generic.List`1", "get_Item") when list.Shape == ProgramShape.List && ProgramKinds.Whole(signature, 0x20, 1, 0x13, 0, 0x08)
                    => new(0, ExternalKind.ListItem, [list, ProgramKind.Int32], entry, "System.Collections.Generic.List::get_Item"),
                (ProgramTypes.ReadOnlyCollection, "get_Count") when list.Shape == ProgramShape.List && ProgramKinds.Whole(signature, 0x20, 0, 0x08)
                    => new(0, ExternalKind.ListCount, [list], ProgramKind.Int32, "System.Collections.Generic.IReadOnlyCollection::get_Count"),
                (ProgramTypes.ReadOnlyIndexed, "get_Item") when list.Shape == ProgramShape.List && ProgramKinds.Whole(signature, 0x20, 1, 0x13, 0, 0x08)
                    => new(0, ExternalKind.ReadOnlyItem, [list, ProgramKind.Int32], entry, "System.Collections.Generic.IReadOnlyList::get_Item"),
                ("System.Collections.Generic.EqualityComparer`1", "Create") when !kinds.IsNullableOrStruct(entry) && ProgramKinds.Bytes(ref signature, 0, 2)
                    && kinds.GenericClass(ref signature, type, 1, 0x13, 0)
                    && kinds.GenericClass(ref signature, "System.Func`3", 3, 0x13, 0, 0x13, 0, 0x02)
                    && kinds.GenericClass(ref signature, "System.Func`2", 2, 0x13, 0, 0x08) && signature.RemainingBytes == 0
                    => new(0, ExternalKind.ComparerNew, [ProgramKind.Object with { Delegate = kinds.Function([entry, entry], ProgramKind.Bool), Type = Types.Of(ProgramTypes.Function + "3", entry.Type, entry.Type, Types.Of("System.Boolean", false)) }, ProgramKind.Object],
                        ProgramKind.Object with { Type = Types.Of(ProgramTypes.DefaultComparer, entry.Type) }, "System.Collections.Generic.EqualityComparer::Create"),
                _ => null,
            });
        }

        /* Numbers and enums as texts (ADR-64, ADR-71) */

        private readonly Dictionary<string, int> names = new(StringComparer.Ordinal);

        /// <summary>The numbers of .NET whose text depends on the culture, on a format or on more than the model says.</summary>
        private static readonly FrozenSet<string> Numbers = new[] { "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Single", "Double", "Decimal" }.Select(n => "System." + n).ToFrozenSet(StringComparer.Ordinal);

        /// <summary>A call that makes a text of an int, a long or an enum, and the culture directly before one. A member that is used in this way has no other meaning in the program.</summary>
        private bool AsText(CallSite c)
        {
            var (i, token, from) = (c.Call, c.Token, c.From);
            var kind = i.Op == ProgramOp.Callvirt && c.Before is { Op: ProgramOp.Constrained } && IsMember(token, "System.Object", "ToString", 0x20, 0, 0x0E) ? ExternalKind.NameOf
                : i.Op == ProgramOp.Call && WritesInt(token) ? ExternalKind.IntText
                : i.Op == ProgramOp.Call && IsMember(token, "System.Globalization.CultureInfo", "get_InvariantCulture", 0x00, 0, 0x12)
                    && c.After is { Op: ProgramOp.Call } next && WritesInt((int)next.Operand) ? ExternalKind.Invariant
                : (ExternalKind?)null;
            if (kind is null && c.Name == "ToString" && kinds.IsCore(c.Member.Parent) && Numbers.Contains(c.Type))
            {
                throw new Refused($"{from} makes a text of a number with {c.FullName} (IL offset {i.Offset}). Described is only ToString(CultureInfo.InvariantCulture) of an int or a long; another number, a format and the culture of the thread are outside the profile.");
            }

            if (tables.Externals.TryGetValue(token, out var known) && known.Kind != kind && (kind is not null || known.Kind is ExternalKind.NameOf or ExternalKind.Invariant))
            {
                throw new Refused($"{from} uses {known.Name} (IL offset {i.Offset}), which the program uses for the text of a value and for something else; that is outside the profile.");
            }

            if (kind is null)
            {
                return false;
            }

            tables.Set(kind == ExternalKind.IntText ? ProgramWritten.Decimal(token, WritesLong(token))
                : new ProgramExternal(token, kind.Value, [], ProgramKind.Object, kind == ExternalKind.NameOf ? "System.Object::ToString" : "System.Globalization.CultureInfo::get_InvariantCulture"));
            if (tables.AskForTexts())
            {
                tables.Class(ProgramStrings.Class);
            }

            return true;
        }

        private bool WritesInt(int token) => IsMember(token, "System.Int32", "ToString", 0x20, 1, 0x0E, 0x12) || WritesLong(token);

        private bool WritesLong(int token) => IsMember(token, "System.Int64", "ToString", 0x20, 1, 0x0E, 0x12);

        /// <summary>Whether the token names the member of the core library whose signature starts like this. <see cref="RequireDeclared"/> looks at all of it.</summary>
        private bool IsMember(int token, string type, string name, params ReadOnlySpan<byte> signature)
        {
            if (MetadataTokens.EntityHandle(token) is not { Kind: HandleKind.MemberReference } handle)
            {
                return false;
            }

            var member = md.GetMemberReference((MemberReferenceHandle)handle);
            var blob = md.GetBlobReader(member.Signature);
            return md.StringComparer.Equals(member.Name, name) && kinds.IsCore(member.Parent) && kinds.Parent(member.Parent).Name == type && ProgramKinds.Bytes(ref blob, signature);
        }

        /// <summary>
        /// The method that names the values of an enum, for a call through its type. Two constants with one value, <c>[Flags]</c> and a type that does not fit into an int stay outside: which name .NET takes,
        /// or how it writes the number, is more than the model says.
        /// </summary>
        private void Names(ProgramInstruction i, TypeDefinitionHandle from, string name)
        {
            var handle = Type(i, name);
            if (handle.Kind == HandleKind.TypeSpecification && kinds.Enumerators.ContainsKey(kinds.TypeOf(handle).Type))
            {
                // Only what foreach does with it is described; see Each.
                return;
            }

            if (handle.Kind != HandleKind.TypeDefinition || !kinds.IsEnum((TypeDefinitionHandle)handle))
            {
                throw new Refused($"{name} calls a method of {kinds.Describe(handle)} through its type (constrained., IL offset {i.Offset}). Described is only ToString() of an enum of the assembly.");
            }

            var type = (TypeDefinitionHandle)handle;
            var definition = md.GetTypeDefinition(type);
            var full = kinds.NameOf(type);
            Refused Outside(string why) => new($"{name} asks for the text of {full} (IL offset {i.Offset}), {why}; that is outside the profile.");
            if (access.ToType(type, from, name, i.Offset) is { } reason)
            {
                throw new Refused(reason);
            }

            if (CilExtractor.HasAttribute(md, definition.GetCustomAttributes(), "System", "FlagsAttribute"))
            {
                throw Outside("an enum with [Flags], whose text can join several names");
            }

            var constants = new List<(int Value, string Name)>();
            foreach (var field in definition.GetFields().Select(md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) != 0))
            {
                if ((field.Attributes & FieldAttributes.Literal) == 0 || field.GetDefaultValue().IsNil)
                {
                    throw Outside($"whose field {md.GetString(field.Name)} is no constant");
                }

                var constant = md.GetConstant(field.GetDefaultValue());
                var value = md.GetBlobReader(constant.Value);
                constants.Add((constant.TypeCode switch
                {
                    ConstantTypeCode.SByte => value.ReadSByte(),
                    ConstantTypeCode.Byte => value.ReadByte(),
                    ConstantTypeCode.Int16 => value.ReadInt16(),
                    ConstantTypeCode.UInt16 => value.ReadUInt16(),
                    ConstantTypeCode.Int32 => value.ReadInt32(),
                    _ => throw Outside("an enum of uint, long or ulong"),
                }, md.GetString(field.Name)));
            }

            var kind = kinds.Named(type);
            if (kind.Shape is ProgramShape.UInt32 or ProgramShape.Int64 or ProgramShape.UInt64)
            {
                throw Outside("an enum of uint, long or ulong");
            }

            if (constants.GroupBy(c => c.Value).FirstOrDefault(g => g.Skip(1).Any()) is { } same)
            {
                throw Outside($"where {string.Join(" and ", same.Select(c => c.Name))} have the same value");
            }

            if (!tables.AskForTexts())
            {
                return;
            }

            if (md.GetHeapSize(HeapIndex.UserString) > (ProgramWritten.FirstName & 0xFFFFFF))
            {
                throw new Refused($"{name} asks for the text of {full}, and the assembly has too many strings to describe one more; that is outside the profile.");
            }

            tables.Class(ProgramStrings.Class);
            tables.Set(ProgramWritten.Number);
            foreach (var (_, text) in constants)
            {
                if (names.TryAdd(text, ProgramWritten.FirstName + names.Count))
                {
                    tables.Spell(names[text], text);
                }
            }

            tables.Set(ProgramWritten.Method((int)i.Operand, kind, [.. constants.Select(c => (c.Value, names[c.Name]))], full));
        }

        /// <summary>A question about a key (ADR-62): the members of a set, a list and a dictionary that ask it, with their open signatures (ECMA-335 II.23.2.2).</summary>
        private bool Asked(CallSite c)
        {
            var (token, member, type, name, arguments) = (c.Token, c.Member, c.Type, c.Name, c.Arguments);
            var dictionary = ProgramQuestions.IsDictionary(type);
            if (c.Call.Op != ProgramOp.Callvirt || !(dictionary || type is ProgramTypes.List or ProgramQuestions.Set or ProgramQuestions.ReadOnlySet) || !kinds.IsCollections(member.Parent) || arguments.Length != (dictionary ? 2 : 1)
                || (ProgramQuestions.IsInterface(type) && kinds.Implements(type)))
            {
                return false;
            }

            var signature = md.GetBlobReader(member.Signature);
            var asks = name == (dictionary ? "ContainsKey" : "Contains") && ProgramKinds.Whole(signature, 0x20, 1, 0x02, 0x13, 0);
            var reads = !asks && dictionary && name == "get_Item" && ProgramKinds.Whole(signature, 0x20, 1, 0x13, 1, 0x13, 0);
            var tries = !asks && !reads && dictionary && name == "TryGetValue" && ProgramKinds.Whole(signature, 0x20, 2, 0x02, 0x13, 0, 0x10, 0x13, 1);
            if (!(asks || reads || tries))
            {
                return false;
            }

            var key = arguments[0];
            if (key == kinds.GetPrimitiveType(PrimitiveTypeCode.String) && !tables.AskForTexts())
            {
                // Until the code is read again the member is what it is, so that the address before it is none of another use.
                tables.Set(new ProgramExternal(token, tries ? ExternalKind.TryGet : ExternalKind.Opaque, [ProgramKind.Object, key], tries ? arguments[1] : null, c.FullName));
                return true;
            }

            if (!ProgramQuestions.IsKey(key) || kinds.IsNullableOrStruct(key) || (!asks && !ProgramQuestions.IsValue(arguments[1])))
            {
                return false;
            }

            var self = (type == ProgramTypes.List ? kinds.ListOf(key) : ProgramKind.Object) with { Type = kinds.TypeOf(member.Parent).Type };
            var full = c.FullName;
            if (key.Shape == ProgramShape.Reference)
            {
                tables.Class(ProgramStrings.Class);
            }

            if (tries)
            {
                tables.Set(new ProgramExternal(token, ExternalKind.TryGet, [self, key], arguments[1], full));
                return true;
            }

            tables.Set(asks ? ProgramQuestions.Contains(token, self, key, dictionary, full) : ProgramQuestions.Item(token, self, key, arguments[1], full));
            tables.Set(ProgramQuestions.Has);
            if (reads)
            {
                tables.Set(ProgramQuestions.Kept);
                tables.Set(DescribedExceptions.MissingKey);
            }

            if (dictionary && key.Shape == ProgramShape.Reference)
            {
                tables.Set(DescribedExceptions.NoKey);
            }

            return true;
        }

        /// <summary>The two methods C# calls for <c>lock</c>: <c>void Enter(object, ref bool)</c> and <c>void Exit(object)</c>.</summary>
        private bool Monitor(CallSite c)
        {
            var signature = md.GetBlobReader(c.Member.Signature);
            return c.Type == "System.Threading.Monitor" && c.Call.Op == ProgramOp.Call && kinds.IsThreading(c.Member.Parent) && Takes(c,
                c.Name == "Enter" && ProgramKinds.Whole(signature, 0, 2, 0x01, 0x1C, 0x10, 0x02)
                    ? new(0, ExternalKind.MonitorEnter, [ProgramKind.Object, ProgramKind.Other], null, "System.Threading.Monitor::Enter")
                : c.Name == "Exit" && ProgramKinds.Whole(signature, 0, 1, 0x01, 0x1C)
                    ? new(0, ExternalKind.MonitorExit, [ProgramKind.Object], null, "System.Threading.Monitor::Exit")
                : null);
        }

        /// <summary>A described member of BigInteger or decimal. Its signature is read as it stands (ECMA-335 II.23.2.2), because an enum of the assembly looks like its integer elsewhere.</summary>
        private ProgramExternal? Computed(MemberReference member, string name)
        {
            var signature = md.GetBlobReader(member.Signature);
            var header = signature.ReadByte();
            var count = signature.ReadCompressedInteger();
            var types = new List<ProgramShape?>();
            for (var i = 0; i <= count && types.Count == i; i++)
            {
                switch (signature.RemainingBytes > 0 ? signature.ReadByte() : 0)
                {
                    // Nothing, which only a result can be.
                    case 0x01 when i == 0:
                        types.Add(null);
                        break;
                    case 0x02:
                        types.Add(ProgramShape.Bool);
                        break;
                    case 0x05:
                        types.Add(ProgramShape.Byte);
                        break;
                    case 0x08:
                        types.Add(ProgramShape.Int32);
                        break;
                    case 0x09:
                        types.Add(ProgramShape.UInt32);
                        break;
                    case 0x0A:
                        types.Add(ProgramShape.Int64);
                        break;
                    case 0x0B:
                        types.Add(ProgramShape.UInt64);
                        break;
                    case 0x11 when signature.ReadTypeHandle() is var type:
                        if (kinds.IsBigInteger(type) || kinds.IsDecimal(type))
                        {
                            types.Add(kinds.IsDecimal(type) ? ProgramShape.Decimal : ProgramShape.BigInteger);
                        }

                        break;
                }
            }

            if (header is not (0x00 or 0x20) || types.Count != count + 1 || signature.RemainingBytes > 0)
            {
                return null;
            }

            IReadOnlyList<ProgramShape> parameters = [.. types.Skip(1).Select(t => t!.Value)];
            return kinds.IsDecimal(member.Parent) ? ProgramDecimal.Member(name, header == 0x20, types[0], parameters)
                : types[0] is { } returns ? ProgramBigInteger.Member(name, header == 0x20, returns, parameters) : null;
        }

        /// <summary>Whether it is a static method of this type with one type parameter (ECMA-335 II.23.2.2). The assembly is not looked at.</summary>
        /// <param name="signature">What stands behind that, from the number of parameters on.</param>
        private bool HasOneTypeParameter(GenericCall c, string type, out BlobReader signature)
        {
            signature = md.GetBlobReader(c.Member.Signature);
            return kinds.Parent(c.Member.Parent).Name == type && ProgramKinds.Bytes(ref signature, 0x10, 1);
        }

        /// <summary>The type of the entries for a method of <c>Enumerable</c> or <c>ImmutableArrayExtensions</c> with one type parameter; null for any other method and for entries the model does not describe.</summary>
        /// <param name="signature">What stands behind the number of type parameters, from the number of parameters on.</param>
        private ProgramKind? OfEntries(GenericCall c, out BlobReader signature)
        {
            signature = default;
            return c.Specification.DecodeSignature(kinds, []) is [{ Type: not 0 } entry] && !ProgramOptional.IsClass(entry.Class)
                && ((kinds.IsLinq(c.Member.Parent) && HasOneTypeParameter(c, "System.Linq.Enumerable", out signature))
                    || (kinds.IsImmutables(c.Member.Parent) && HasOneTypeParameter(c, "System.Linq.ImmutableArrayExtensions", out signature))) ? entry : null;
        }

        /// <summary><c>Reverse</c> of an array of <c>int</c>, and <c>SequenceEqual</c> (ADR-13, ADR-14).</summary>
        private bool Linq(GenericCall c)
        {
            const string enumerable = "System.Collections.Generic.IEnumerable`1";
            if (OfEntries(c, out var signature) is not { } entry || kinds.IsNullableOrStruct(entry))
            {
                return false;
            }

            var (token, member) = (c.Token, c.Member);
            // Enum entries also map to Int32 in the program. Only the actual System.Int32 instantiation is in the iterator profile.
            var arguments = md.GetBlobReader(c.Specification.Signature);
            var ints = ProgramKinds.Whole(arguments, 0x0a, 1, 0x08);
            var count = signature.ReadCompressedInteger();
            if (md.StringComparer.Equals(member.Name, "Reverse") && count == 1 && ints
                && kinds.GenericClass(ref signature, enumerable, 1, 0x1e, 0) && ProgramKinds.Whole(signature, 0x1d, 0x1e, 0))
            {
                tables.Set(new ProgramExternal(token, ExternalKind.ReverseInts, [ProgramKind.ArrayOf(entry)], ProgramKind.Object, "System.Linq.Enumerable::Reverse<int>"));
                return true;
            }

            if (!md.StringComparer.Equals(member.Name, "SequenceEqual") || !ProgramKinds.Bytes(ref signature, 0x02)
                || !kinds.GenericClass(ref signature, enumerable, 1, 0x1e, 0) || !kinds.GenericClass(ref signature, enumerable, 1, 0x1e, 0))
            {
                return false;
            }

            var sequence = ProgramKind.Object with { Type = Types.Of(ProgramTypes.Sequence, entry.Type) };
            ProgramExternal? equal = count switch
            {
                2 when ints && signature.RemainingBytes == 0
                    => new(token, ExternalKind.IteratorEqual, [ProgramKind.Object, ProgramKind.Object], ProgramKind.Bool, "System.Linq.Enumerable::SequenceEqual<int>"),
                3 when kinds.GenericClass(ref signature, "System.Collections.Generic.IEqualityComparer`1", 1, 0x1e, 0) && signature.RemainingBytes == 0
                    => new(token, ExternalKind.SequenceEqual, [sequence, sequence, ProgramKind.Object with { Type = Types.Of(ProgramTypes.Comparer, entry.Type) }], ProgramKind.Bool, "System.Linq.Enumerable::SequenceEqual"),
                _ => null,
            };
            if (equal is null)
            {
                return false;
            }

            tables.Set(equal);
            return true;
        }

        /* Access */

        /// <summary>The runtime throws when a method uses a member it has no access to, so such code is refused.</summary>
        private void RequireAccess(ProgramInstruction i, TypeDefinitionHandle from, string name)
        {
            if (MetadataFlags.UsesMember(i.Op) && access.ToMember(Handle(i, name), from, name, i.Offset) is { } reason)
            {
                throw new Refused(reason);
            }
        }

        /// <param name="type">The delegate type with the parameters and the result of its <c>Invoke</c>; a mere object if the metadata does not say them.</param>
        private void Delegate(int token, string name, MethodSignature<ProgramKind> signature, (ProgramKind Type, ImmutableArray<ProgramKind> Parameters, ProgramKind? Returns) type)
            => tables.Set(name switch
            {
                ".ctor" => new ProgramExternal(token, ExternalKind.DelegateNew, type.Type.Delegate > 0 ? type.Parameters : [], type.Returns, "delegate constructor") { Delegate = type.Type.Delegate, Type = type.Type.Type },
                "Invoke" => new ProgramExternal(token, ExternalKind.DelegateInvoke, signature.ParameterTypes, ProgramKinds.Returned(signature), "delegate Invoke")
                {
                    // The call gives and gets what the type says: the signature is that of its Invoke.
                    Delegate = type.Type.Delegate,
                    Type = type.Type.Type,
                },
                _ => throw new Refused($"The method {name} of a delegate is outside the profile."),
            });
    }
}
