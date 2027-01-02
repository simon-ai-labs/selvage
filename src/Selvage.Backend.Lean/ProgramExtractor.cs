namespace Selvage.Backend.Lean;

/// <summary>A field a contract speaks about: the class that declares it, in metadata form, and its name.</summary>
public readonly record struct FieldName(string Class, string Name);

/// <summary>
/// A method together with everything it can reach, read out of exactly these assembly bytes. <see cref="Unsupported"/> says what
/// lies outside the model; then there is no image. <see cref="Uncovered"/> says what the automation does not cover.
/// </summary>
public sealed record ProgramExtraction(string AssemblySha256, int MethodToken, ProgramImage? Image, int Fuel, string? Unsupported, string? Uncovered)
{
    /// <summary>The enums of other assemblies whose underlying type the tables take over.</summary>
    public IReadOnlyCollection<string> ForeignEnums { get; init; } = [];

    /// <summary>The program the path check refused; there is no <see cref="Image"/> then. Lean has to refuse it as well where the reason is an invalid path.</summary>
    public ProgramImage? Rejected { get; init; }

    /// <summary>
    /// Where the code stands that <see cref="Unsupported"/> or <see cref="Uncovered"/> speaks about: the token of the method, which can be one the first calls, and the IL
    /// offset in it, 0 if the reason is about the method as a whole. Null if there is no reason.
    /// </summary>
    public (int Method, int Offset)? Place { get; init; }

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
    private sealed class Refused(string reason) : Exception(reason);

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
        => new(sha256, methodToken, null, 0, "The assembly cannot be read: " + e.Message, null) { Place = (methodToken, 0) };

    /// <summary>The same for an assembly that is asked about more than one method.</summary>
    /// <param name="source">The assembly.</param>
    public static ProgramExtraction Extract(ProgramSource source, int methodToken, IEnumerable<FieldName> named, IReadOnlyDictionary<string, ProgramKind>? foreign = null, bool loops = false, bool counts = false, Func<string, BigInteger>? texts = null, bool throws = false, bool floatingPoint = false, IReadOnlyCollection<string>? written = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(named);
        var empty = new ProgramExtraction(source.Image.Sha256, methodToken, null, 0, null, null);
        Reader? current = null;
        ProgramExtraction Refuse(string reason) => empty with { Unsupported = reason, Place = At(reason, current?.At ?? (methodToken, 0)) };
        try
        {
            if (source.Disorder is { } disorder)
            {
                return Refuse(disorder);
            }

            var fields = named.Distinct().ToList();
            (Reader Reader, ProgramImage Program, Dictionary<FieldName, int> Tokens, ProgramAnalysis Analysis) Read(Func<string, BigInteger>? numbers)
            {
                var reader = new Reader(source.Image, foreign ?? new Dictionary<string, ProgramKind>(), numbers, source.Referenced, floatingPoint) { Written = written ?? [] };
                current = reader;
                var (program, tokens) = reader.Read(methodToken, fields);
                return (reader, program, tokens, ProgramPaths.Analyze(program, loops, counts));
            }

            // Strings are described only where that is needed; elsewhere they stay objects nothing is known about.
            var (reader, program, tokens, analysis) = Read(fields.Contains(ProgramStrings.Value) || fields.Contains(ProgramStrings.Length) ? texts : null);
            if (texts is not null && !program.HasTexts && (reader.AsksForTexts || (analysis.Invalid is not null && (reader.JoinsTexts || program.Methods.Any(m => m.Code.Instructions.Any(i => i.Op == ProgramOp.Ldstr))))))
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
            return analysis.Invalid is { } invalid
                ? empty with { Unsupported = reader.OfString ?? invalid, Rejected = program, Place = At(invalid, (analysis.Method, 0)) }
                : empty with
                {
                    Image = program,
                    Fuel = analysis.Fuel,
                    Named = tokens,
                    ForeignEnums = reader.ForeignEnums,
                    Uncovered = analysis.Uncovered,
                    Place = analysis.Uncovered is { } uncovered ? At(uncovered, (analysis.Method, 0)) : null,
                };
        }
        catch (Refused e)
        {
            return Refuse(e.Message);
        }
        catch (BadImageFormatException e)
        {
            return Unreadable(source.Image.Sha256, methodToken, e);
        }
    }

    /// <summary>The place of a reason. One about a single instruction names its offset; any other one is where the reader was.</summary>
    private static (int Method, int Offset) At(string reason, (int Method, int Offset) reader)
        => OffsetInReason().Match(reason) is { Success: true } match && int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var offset) ? (reader.Method, offset) : reader;

    [GeneratedRegex("IL offset ([0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex OffsetInReason();

    /// <summary>Whether the reference names a type of the core library of .NET, and not one that another library declares under the same name.</summary>
    public static bool IsOfCoreLibrary(MetadataReader md, TypeReferenceHandle type)
    {
        ArgumentNullException.ThrowIfNull(md);
        return new KindProvider(md, new Dictionary<string, ProgramKind>(), false, new ProgramTypes()).IsCore(type);
    }

    /// <summary>The same for any assembly of .NET, also for those a library for an older framework refers to.</summary>
    public static bool IsOfFramework(MetadataReader md, TypeReferenceHandle type)
    {
        ArgumentNullException.ThrowIfNull(md);
        return new KindProvider(md, new Dictionary<string, ProgramKind>(), false, new ProgramTypes()).IsOfFramework(type);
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

    private sealed partial class Reader(AssemblyImage image, IReadOnlyDictionary<string, ProgramKind> foreign, Func<string, BigInteger>? texts, ReferencedAssemblies referenced, bool floatingPoint = false)
    {
        private readonly PEReader pe = image.Pe;
        private readonly MetadataReader md = image.Metadata;
        private readonly KindProvider kinds = new(image.Metadata, foreign, texts is not null, new ProgramTypes(), floatingPoint);
        private readonly Dictionary<BigInteger, string> literals = [];
        private readonly Dictionary<int, string> spelled = [];

        /// <summary>The texts the contract names.</summary>
        public IReadOnlyCollection<string> Written { get; init; } = [];

        private int entry;

        /// <summary>The method that is being read and the instruction in it.</summary>
        public (int Method, int Offset) At { get; private set; }

        private readonly Dictionary<int, IReadOnlyList<string>> caught = [];
        private readonly Dictionary<int, ProgramMethod> methods = [];
        private readonly Dictionary<int, ProgramExternal> externals = [];
        private readonly Dictionary<int, ProgramField> fields = [];
        private readonly Dictionary<int, ProgramClass> classes = [];
        private readonly Dictionary<int, ProgramStatic> statics = [];
        private readonly Dictionary<int, ProgramKind> entries = [];
        private readonly Dictionary<(int Class, int Method), int> overrides = [];
        private readonly HashSet<int> created = [];
        private readonly HashSet<int> virtuals = [];
        private readonly HashSet<int> disposes = [];
        private readonly Dictionary<int, SortedSet<int>> reads = [];
        private readonly Dictionary<int, (ProgramSearch Search, SortedSet<string> Texts)> searches = [];
        private readonly Queue<int> pending = [];
        private ILookup<int, (List<IlInstruction> Code, int At)>? uses;

        /// <summary>The types of the assembly that the runtime loads for the program, besides those that <see cref="Types"/> knows.</summary>
        private readonly HashSet<TypeDefinitionHandle> reached = [];

        private ProgramTypes Types => kinds.Types;

        public IReadOnlyCollection<string> ForeignEnums => kinds.ForeignEnums;

        /// <summary>Whether the code compares strings, or the method takes or returns one, and the strings were not described.</summary>
        public bool AsksForTexts { get; private set; }

        /// <summary>The first method of a described string that the model does not describe.</summary>
        public string? OfString { get; private set; }

        /// <summary>Whether the code joins strings. That alone asks for no description: before a <c>throw</c> it makes the message of an exception, about which nothing has to be known.</summary>
        public bool JoinsTexts { get; private set; }

        public (ProgramImage Image, Dictionary<FieldName, int> Named) Read(int entry, List<FieldName> named)
        {
            // The first type definition is always the module itself (ECMA-335 II.22.37).
            var module = md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1));
            if (MetadataFlags.InitializesFirst((int)module.Attributes, isModule: true) && Initializer(module) is not null)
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
            AsksForTexts = texts is null && TakesText(entry);
            // Which token a part of a tuple has is known only after the code.
            var ofTuples = named.Where(n => n.Class.StartsWith(ProgramTuple.Generic, StringComparison.Ordinal)).ToList();
            var tokens = named.Except(ofTuples).ToDictionary(n => n, Field);
            pending.Enqueue(entry);
            while (pending.Count > 0)
            {
                while (pending.TryDequeue(out var token))
                {
                    if (!methods.ContainsKey(token))
                    {
                        Method(token);
                    }
                }

                At = (entry, 0);
                foreach (var kind in methods.Values.SelectMany(m => m.Parameters.Concat(m.Locals).Append(m.Returns ?? ProgramKind.Other)).Concat(fields.Values.Select(f => f.Kind)).Concat(entries.Values).Concat(statics.Values.Select(s => s.Empty ?? ProgramKind.Other))
                    .Where(k => k.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List && k.Class != 0)
                    // A Nullable or a struct can stand in the signature of a delegate alone. Without its class it would count as a mere reference.
                    .Concat(externals.Values.SelectMany(e => e.Parameters.Append(e.Returns ?? ProgramKind.Other)).Where(kinds.IsNullableOrStruct)).ToList())
                {
                    Class(kind.Class);
                }

                Dispatch();
            }

            DescribeTuples();
            var tuples = classes.Keys.Where(kinds.Tuples.ContainsKey).Select(t => kinds.Tuples[t]).ToList();
            foreach (var part in ofTuples)
            {
                tokens[part] = Field(part, tuples);
            }

            // It loads a type with all its fields and methods, also with those the program does not use.
            var types = Enumerable.Range(1, Types.Count).Select(Types.TokenOf).Where(t => t != 0).Select(t => (TypeDefinitionHandle)MetadataTokens.EntityHandle(t));
            if (UnknownRow(md, reached.Concat(types).ToList()) is { } row)
            {
                RequireKnown(row.Flags, row.Name);
            }

            RequireLibraries();
            // Two texts with one number are refused where those of the contract are compared with those of the code.
            var known = new Dictionary<BigInteger, string>(literals);
            foreach (var text in searches.Count > 0 ? Written : [])
            {
                known.TryAdd(texts!(text), text);
            }

            // In the order of the numbers, so that the tokens depend on nothing but the texts.
            var constants = known.Keys.Order().Select((number, at) => ProgramStrings.Constant(at, number)).ToList();
            var tokenOf = known.Keys.Order().Zip(constants, (number, constant) => (number, constant.Token)).ToDictionary(c => c.number, c => c.Token);
            Dictionary<int, string> Constants(Dictionary<BigInteger, string> of) => of.ToDictionary(t => tokenOf[t.Key], t => t.Value);
            foreach (var (token, text) in spelled)
            {
                methods[token] = ProgramStrings.Literal(token, tokenOf[Number(text)], text);
            }

            foreach (var (token, indices) in reads)
            {
                methods[token] = ProgramStrings.Read(token, indices, Constants(literals));
                externals[DescribedExceptions.NoCharacter.Token] = DescribedExceptions.NoCharacter;
                foreach (var character in indices.Select(ProgramStrings.Character))
                {
                    externals[character.Token] = character;
                }
            }

            foreach (var (token, (search, sought)) in searches)
            {
                methods[token] = ProgramStrings.Sought(token, search, sought, Constants(known));
                foreach (var character in ProgramStrings.SoughtCharacters(search, sought))
                {
                    externals[character.Token] = character;
                }
            }

            var called = methods.Values.SelectMany(m => m.Code.Instructions).Where(i => i.Op == ProgramOp.Call).Select(i => (int)i.Operand).ToHashSet();
            foreach (var number in constants.Append(ProgramStrings.Same).Where(n => called.Contains(n.Token)))
            {
                externals[number.Token] = number;
            }

            return (new ProgramImage(entry, [.. methods.Values.OrderBy(m => m.Token != entry).ThenBy(m => m.Token)], [.. externals.Values.OrderBy(e => e.Token)],
                [.. fields.Values.OrderBy(f => f.Token)], [.. classes.Values.OrderBy(c => c.Token)],
                [.. overrides.OrderBy(o => o.Key).Select(o => new ProgramOverride(o.Key.Class, o.Key.Method, o.Value))], [.. statics.Values.OrderBy(s => s.Token)], [.. cleared.Keys.Order()])
            { Texts = literals, Keyed = fields.Values.Where(f => kinds.Keyed.ContainsKey(f.Kind.Type)).ToDictionary(f => f.Token, f => kinds.Keyed[f.Kind.Type]), Caught = caught, CaughtTypes = CaughtTypes(), Entries = entries, Types = Related(), Puts = puts }, tokens);
        }

        /// <summary>The exact types of the sets and dictionaries that are asked, as a signature writes them.</summary>

        private Dictionary<int, int> CaughtTypes() => caught.Keys.ToDictionary(t => t, t => t == ProgramFilters.AnyType ? Types.Object : kinds.TypeOf(MetadataTokens.EntityHandle(t)).Type);

        /// <summary>The exact types with what those of the assembly derive from.</summary>
        private ProgramTypes Related()
        {
            // The enums it comes across are none the tables take over.
            var named = new KindProvider(md, foreign, false, Types);
            foreach (var token in classes.Keys.Where(t => t >> 24 == (int)HandleKind.TypeDefinition))
            {
                named.TypeOf(MetadataTokens.EntityHandle(token));
            }

            // It names more types on the way.
            for (var number = 1; number <= Types.Count; number++)
            {
                if (Types.TokenOf(number) is not 0 and var token && (TypeDefinitionHandle)MetadataTokens.EntityHandle(token) is var handle && md.GetTypeDefinition(handle) is var type)
                {
                    var parameters = type.GetGenericParameters().Select(p => md.GetGenericParameter(p).Attributes & GenericParameterAttributes.VarianceMask).ToList();
                    ImmutableArray<ProgramKind> context = [.. parameters.Select((_, at) => ProgramKind.Object with { Type = Types.OfParameter(at) })];
                    Types.Derives(number, [.. type.GetInterfaceImplementations().Select(i => md.GetInterfaceImplementation(i).Interface).Append(type.BaseType).Where(b => !b.IsNil).Select(b => named.TypeOf(b, context).Type)],
                        IsClass(handle) && !kinds.IsDelegate(handle), [.. parameters.Select(p => p == GenericParameterAttributes.Covariant ? true : p == GenericParameterAttributes.Contravariant ? false : (bool?)null)]);
                }
            }

            return Types;
        }

        /* Tokens of a body */

        /// <summary>
        /// What a token names that stands in a body: a type, a member, or nothing. Any four bytes can stand there. The model has numbers of its own for what no assembly
        /// names (<see cref="SyntheticTokens"/>), and one token must not stand for two things.
        /// </summary>
        private EntityHandle Entity(int token)
            => token >> 24 is 0x01 or 0x02 or 0x04 or 0x06 or 0x0A or 0x1B or 0x2B && (token & 0xFFFFFF) is > 0 and var row && row <= md.GetTableRowCount((TableIndex)(token >> 24)) ? MetadataTokens.EntityHandle(token) : default;

        /// <summary>What the instruction names. The runtime does not run one that names nothing.</summary>
        private EntityHandle Handle(ProgramInstruction i, string from) => Entity((int)i.Operand) is { IsNil: false } handle ? handle
            : throw new Refused($"{from} uses the token {ProgramText.Token((int)i.Operand)} (IL offset {i.Offset}), which names nothing in the assembly; that is not valid code.");

        /// <summary>The type the instruction names.</summary>
        private EntityHandle Type(ProgramInstruction i, string from) => Handle(i, from) is { Kind: HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification } type ? type
            : throw new Refused($"{from} uses the token {ProgramText.Token((int)i.Operand)} (IL offset {i.Offset}), which names no type; that is not valid code.");

        /// <summary>
        /// Whether the token names a string. The first byte of the heap is not one, and neither is a place inside another string where the length is even: every
        /// entry has one byte behind its characters (ECMA-335 II.24.2.4), also an empty one. The runtime throws there.
        /// </summary>
        private bool IsText(int token)
        {
            var (at, size) = (token & 0xFFFFFF, md.GetHeapSize(HeapIndex.UserString));
            if (token >> 24 != (int)HandleKind.UserString || at >= size)
            {
                return false;
            }

            var entry = pe.GetMetadata().GetReader(md.GetHeapMetadataOffset(HeapIndex.UserString) + at, size - at);
            return entry.TryReadCompressedInteger(out var length) && length % 2 == 1 && length <= entry.RemainingBytes;
        }

        /* Strings (ADR-21) */

        /// <summary>Asks for the description of strings, which something in the program needs. Returns false if there is none yet: then the program is read again with it.</summary>
        private bool AskForTexts()
        {
            AsksForTexts |= texts is null;
            return texts is not null;
        }

        private bool TakesText(int entry)
        {
            var signature = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(entry)).DecodeSignature(new KindProvider(md, new Dictionary<string, ProgramKind>(), true, Types), []);
            return signature.ParameterTypes.Append(signature.ReturnType).Any(k => k.Class == ProgramStrings.Class);
        }

        /// <summary>The number of a text. Two texts with the same one would count as equal.</summary>
        private BigInteger Number(string text)
        {
            var number = texts!(text);
            return literals.TryAdd(number, text) || literals[number] == text ? number : throw new Refused("Two strings of the program have the same number in the model; it cannot tell them apart.");
        }

        /// <summary>Which constant the method of a literal calls is only known at the end.</summary>
        private void Spell(int token, string text)
        {
            Number(text);
            spelled[token] = text;
            methods[token] = ProgramStrings.Literal(token, 0, text);
            methods[ProgramStrings.Made.Token] = ProgramStrings.Made;
        }

        private void Literal(int token, string from)
        {
            if (!IsText(token))
            {
                throw new Refused($"{from} loads a string with the token {ProgramText.Token(token)}, which names no string; that is not valid code.");
            }

            if (texts is not null)
            {
                Class(ProgramStrings.Class);
                Spell(token, md.GetUserString(MetadataTokens.UserStringHandle(token & 0xFFFFFF)));
            }
        }

        /// <summary>The text an ordinal search looks for, if a literal and the comparison stand in front of the call. If the code comes there with another text, the model stops.</summary>
        private string? SoughtText(ProgramInstruction? comparison, ProgramInstruction? text)
        {
            if (comparison is not { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: (int)StringComparison.Ordinal } || text is not { Op: ProgramOp.Ldstr } || !IsText((int)text.Operand))
            {
                return null;
            }

            var sought = md.GetUserString(MetadataTokens.UserStringHandle((int)text.Operand & 0xFFFFFF));
            Number(sought);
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
            var type = isStatic && !IsClass(definition.GetDeclaringType()) ? Place(definition.GetDeclaringType()) : Class(owner);
            var isAbstract = (definition.Attributes & MethodAttributes.Abstract) != 0;
            if (definition.RelativeVirtualAddress == 0 && (!isAbstract || token == entry))
            {
                throw new Refused($"{name} has no body.");
            }

            var signature = definition.DecodeSignature(kinds, []);
            if (definition.GetGenericParameters().Count > 0 || signature.Header.CallingConvention != SignatureCallingConvention.Default || !CilExtractor.RunsOnlyItsIl(md, definition))
            {
                throw new Refused($"{name} is generic, synchronized or has another special form; that is outside the profile.");
            }

            RequireKnown(MetadataFlags.UnknownOfMethod((int)definition.Attributes), name);
            if (isAbstract && (definition.RelativeVirtualAddress != 0 || (definition.Attributes & MethodAttributes.Virtual) == 0))
            {
                throw new Refused($"{name} is abstract, but has a body or cannot be overridden; that is not valid code.");
            }

            // A row of its own class counts for every use, also for call, ldftn and a sealed class, for which Dispatch asks nothing.
            RefuseReplaced(token, definition.GetDeclaringType());
            if (isAbstract)
            {
                // Only a virtual call names it; what runs is an override.
                methods.Add(token, new ProgramMethod(token, owner, false, true, [ProgramKind.Of(owner), .. signature.ParameterTypes], Returned(signature), 0, [], [], new ProgramCode(0, []), name));
                return;
            }

            var body = CilExtractor.RawBody(pe.GetSectionData(definition.RelativeVirtualAddress).GetReader()) ?? throw new Refused($"The body of {name} does not fit into its section.");
            var localsToken = ProgramDecoder.LocalsToken(body);
            if (localsToken != 0 && localsToken >> 24 != (int)HandleKind.StandaloneSignature)
            {
                throw new Refused($"The header of {name} names its local variables with the token {ProgramText.Token(localsToken)}, which names no signature; that is not valid code.");
            }

            ImmutableArray<ProgramKind> locals = localsToken == 0 ? [] : md.GetStandaloneSignature((StandaloneSignatureHandle)MetadataTokens.EntityHandle(localsToken)).DecodeLocalSignature(kinds, []);
            locals = [.. locals.Select(k => k == KindProvider.Handler ? ProgramBuilder.Kind : k)];
            var (code, reason) = ProgramDecoder.Decode(body, locals.Length > 0);
            if (code is null)
            {
                throw new Refused($"{name}: {reason}");
            }

            // Concrete execution accepts floating loads. Keep them outside extraction until symbolic execution supports them.
            if (!floatingPoint && code.Instructions.FirstOrDefault(i => i.Op is ProgramOp.LdcR4 or ProgramOp.LdcR8) is { } literal)
            {
                var opcode = literal.Op == ProgramOp.LdcR4 ? "22" : "23";
                throw new Refused($"{name}: The opcode 0x{opcode} at IL offset {literal.Offset.ToString(CultureInfo.InvariantCulture)} is outside the profile.");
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

            (var filtered, reason) = ProgramFilters.Mark(code);
            code = filtered ?? throw new Refused($"{name}: {reason}");
            // After the types of the clauses: what a filter asks for has to be a class.
            foreach (var asked in code.Regions.Where(r => r.Filter is not null).Select(r => r.Catches!.Value).Concat(code.Instructions.Where(i => i.Op == ProgramOp.CaughtIs).Select(i => (int)i.Operand)).Distinct())
            {
                RequireException(asked, definition.GetDeclaringType(), name);
            }

            var isVirtual = MetadataFlags.IsOverridable((int)definition.Attributes, type.IsSealed);
            var method = new ProgramMethod(token, owner, isStatic, isVirtual, isStatic ? signature.ParameterTypes : [ProgramKind.Of(owner), .. signature.ParameterTypes],
                Returned(signature), localsToken, locals, body, code, name);
            // In the model a method of a struct without a result is its constructor. Any other one could only change the struct or nothing.
            if (type.IsStruct && !isStatic && method.Returns is null && !md.StringComparer.Equals(definition.Name, ".ctor"))
            {
                throw new Refused($"{name} returns nothing; such a method of a struct is outside the profile.");
            }

            methods.Add(token, method);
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
                        Field((int)i.Operand, name, i.Op);
                        break;
                    case ProgramOp.Ldstr:
                        Literal((int)i.Operand, name);
                        break;
                    case ProgramOp.Ldsfld or ProgramOp.Stsfld:
                        Static((int)i.Operand, name);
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

            RequireLoaded((MethodDefinitionHandle)MetadataTokens.EntityHandle(token), definition, code, localsToken, name);
            var monitors = externals.Values.ToLookup(e => e.Kind, e => e.Token);
            code = ProgramRegions.Locks(code, monitors[ExternalKind.MonitorEnter].ToHashSet(), monitors[ExternalKind.MonitorExit].ToHashSet());
            if (code.Instructions.FirstOrDefault(i => i.Op == ProgramOp.Call && externals.TryGetValue((int)i.Operand, out var e) && e.Kind is ExternalKind.MonitorEnter or ExternalKind.MonitorExit) is { } open)
            {
                throw new Refused($"{name} calls {externals[(int)open.Operand].Name} otherwise than lock does (IL offset {open.Offset}); that is outside the profile.");
            }

            var described = methods.Values.Where(m => ProgramOptional.IsClass(m.Owner)).ToLookup(m => m.Returns is null, m => m.Token);
            var numbers = externals.Values.Where(e => e.Kind is ExternalKind.BigInteger or ExternalKind.Decimal).ToLookup(e => e.Operation!.Split(' ')[0], e => e);
            RequireSameType(method, code.Instructions);
            code = ProgramQuestions.Resolve(ProgramBuilder.Resolve(code, locals), locals, externals);
            var written = ProgramWritten.Resolve(code, externals);
            if (ProgramWritten.Left(code, written, externals) is { } text)
            {
                throw new Refused($"{name} asks for the text of a value (IL offset {text.Offset}) in a way that is outside the profile. Described are ToString(CultureInfo.InvariantCulture) of an int or a long and ToString() of an enum of the assembly, on a variable or a field.");
            }

            code = written;
            var (resolved, left) = ProgramAddresses.Resolve(code, described[false].Concat(numbers[".is"].Select(e => e.Token)).ToHashSet(), described[true].Concat(externals.Values.Where(ProgramDecimal.Makes).Select(e => e.Token)).ToHashSet(), Structs(method),
                numbers[".const"].Concat(numbers[".decConst"]).Where(e => e.Operation is ProgramBigInteger.Zero or ProgramDecimal.Zero).Select(e => e.Token).ToHashSet(),
                described[false].Where(t => methods[t].Parameters.Count == 2).ToHashSet());
            if (left is not null)
            {
                RequireNoMemberOfAPart(code, name);
                throw new Refused($"{name} uses the address of a variable or a field for something else than reading a struct of the assembly or a Nullable<T> of an integer type, bool or an enum, asking a BigInteger for IsZero or IsOne, or making a decimal (IL offset {left.Offset}); that is outside the profile.");
            }

            if (resolved.Instructions.FirstOrDefault(i => i.Op == ProgramOp.Call && made.ContainsKey((int)i.Operand)) is { } inPlace)
            {
                throw new Refused($"{name} makes a tuple directly in a variable, with a jump (?:, ??, &&, || or switch) in one of its parts (IL offset {inPlace.Offset}); put the value of that part into a variable first.");
            }

            // The constants of decimal are members of the table. The one store to a constant field is in the static constructor, which is never read as a method.
            resolved = resolved with { Instructions = [.. resolved.Instructions.Select(i => i.Op == ProgramOp.Ldsfld && (methods.ContainsKey((int)i.Operand) || externals.ContainsKey((int)i.Operand)) ? i with { Op = ProgramOp.Call } : i)] };
            // Array.Empty returns the same object every time, as the load of a field does.
            resolved = resolved with { Instructions = [.. resolved.Instructions.Select(i => i.Op == ProgramOp.Call && statics.ContainsKey((int)i.Operand) ? i with { Op = ProgramOp.Ldsfld } : i)] };
            methods[token] = method with { Code = texts is null ? resolved : ProgramStrings.Resolve(resolved) };
        }

        /// <summary>The structs of the assembly in a method, and what it calls on them.</summary>
        private ProgramAddresses.Structs Structs(ProgramMethod method)
        {
            var called = method.Code.Instructions.Where(i => i.Op == ProgramOp.Call).Select(i => (int)i.Operand).Distinct()
                .Where(t => MetadataTokens.EntityHandle(t).Kind == HandleKind.MethodDefinition)
                .Select(t => (Token: t, Definition: md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(t))))
                .Where(m => (m.Definition.Attributes & MethodAttributes.Static) == 0 && kinds.IsStruct(MetadataTokens.GetToken(m.Definition.GetDeclaringType())))
                .ToLookup(m => Returned(m.Definition.DecodeSignature(kinds, [])) is null, m => m.Token);
            var types = method.Parameters.Concat(method.Locals).Select(k => k.Class).Where(kinds.IsStruct)
                .Concat(method.Code.Instructions.Where(i => i.Op == ProgramOp.Initobj).Select(i => (int)i.Operand).Where(t => kinds.IsStruct(t) || cleared.ContainsKey(t))).ToHashSet();
            return new(types, called[false].ToHashSet(), called[true].Concat(made.Keys).ToHashSet(), method.Parameters, method.Locals);
        }

        /// <summary>The class an object is tested for or cast to. An object knows its classes of this assembly, no interfaces and no type arguments.</summary>
        private void Tested(int token, TypeDefinitionHandle from, string name, int offset)
        {
            if (Entity(token) is not { Kind: HandleKind.TypeDefinition } handle)
            {
                throw new Refused($"{name} asks for a type that is no ordinary class of the assembly (IL offset {offset}); that is outside the profile.");
            }

            var type = (TypeDefinitionHandle)handle;
            if (!IsVisible(type, from))
            {
                throw new Refused($"{name} has no access to {kinds.NameOf(type)} (IL offset {offset}); the runtime throws there.");
            }

            Class(token);
        }

        /// <summary>What <c>initobj</c> puts into a struct of the assembly, a <c>BigInteger</c> or a <c>decimal</c>. Any other type it names counts as a <c>Nullable</c> (<see cref="ProgramAddresses"/>).</summary>
        private void Cleared(ProgramInstruction i, TypeDefinitionHandle from, string name)
        {
            var (type, token) = (Type(i, name), (int)i.Operand);
            if (kinds.IsStruct(token))
            {
                Tested(token, from, name, i.Offset);
                methods[ProgramStruct.Zero(token)] = ProgramStruct.ZeroMethod(token, classes[token].Name);
            }
            else if (TupleOf(type) is { } tuple)
            {
                Class(tuple.Token);
                cleared[token] = tuple;
            }
            else if (kinds.IsBigInteger(type))
            {
                externals[token] = ProgramBigInteger.Empty(token);
            }
            else if (kinds.IsDecimal(type))
            {
                externals[token] = ProgramDecimal.Empty(token);
            }
        }

        /// <summary>
        /// Whether <c>initobj</c> names the type of the variable or the field. It writes as many zeros as the type it names is long, whatever lies there, and the model puts a
        /// new value in the place of the old one. An <c>initobj</c> without an address directly in front of it is refused by <see cref="ProgramAddresses"/>.
        /// </summary>
        private void RequireSameType(ProgramMethod method, IReadOnlyList<ProgramInstruction> code)
        {
            // A variable that is not there counts as one of another type.
            foreach (var (address, init) in code.Zip(code.Skip(1)).Where(p => p.Second.Op == ProgramOp.Initobj))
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
                    throw new Refused($"{method.Name} starts to build a text without the constructor (IL offset {init.Offset}), as default does; that is outside the profile.");
                }

                if (held is { } kind && kind != kinds.Cleared(Type(init, method.Name)))
                {
                    throw new Refused($"{method.Name} clears a variable with an initobj for another type (IL offset {init.Offset}); that is outside the profile.");
                }
            }
        }

        /* Arrays (ADR-29) */

        /// <summary>
        /// The type of the entries of a new array. An open class is one here, because the array has exactly this type; in a field, a parameter or a result it is not
        /// (<see cref="KindProvider.GetSZArrayType"/>).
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
            if (entry == ProgramKind.Of(ProgramStrings.Class) && !AskForTexts())
            {
                // Nothing but null goes into it until the strings are described.
                entry = ProgramKind.Object;
            }
            else if (!entry.IsInteger && entry.Shape != ProgramShape.Bool && !kinds.IsObject(entry))
            {
                throw new Refused($"{name} creates an array of {kinds.Describe(type)} (IL offset {i.Offset}); a new array holds integers, bool, enums, strings or objects of a class of the assembly.");
            }

            if (type.Kind == HandleKind.TypeDefinition && !IsVisible((TypeDefinitionHandle)type, from))
            {
                throw new Refused($"{name} has no access to {kinds.NameOf((TypeDefinitionHandle)type)} (IL offset {i.Offset}); the runtime throws there.");
            }

            entries[token] = entry with { Type = named.Type };
        }

        /// <summary><c>Array.Empty</c>: the call stands for the load of a field with one empty array.</summary>
        private bool Empty(GenericCall c)
        {
            if (statics.ContainsKey(c.Token))
            {
                return true;
            }

            var named = new KindProvider(md, foreign, true, Types);
            // Whether the runtime finds a type of another assembly, and gives access to it, is not known here.
            if (c.Specification.DecodeSignature(named, []) is not [var entry] || named.NamesOther)
            {
                return false;
            }

            // Without parameters, and it returns an array of its type parameter.
            if (!kinds.IsCollections(c.Member.Parent) || !HasOneTypeParameter(c, "System.Array", out var signature) || !md.StringComparer.Equals(c.Member.Name, "Empty") || !Whole(signature, 0, 0x1D, 0x1E, 0))
            {
                return false;
            }

            var array = Types.ArrayOf(entry.Type);
            if (entry == ProgramKind.Of(ProgramStrings.Class) && !AskForTexts())
            {
                entry = ProgramKind.Object;
            }
            else if (!entry.IsInteger && entry.Shape is not (ProgramShape.Bool or ProgramShape.Reference))
            {
                return false;
            }

            statics[c.Token] = new ProgramStatic(c.Token, 0, false, 0, "System.Array::Empty") { Empty = kinds.IsNullableOrStruct(entry) ? ProgramKind.Other : entry.ToEntry(), Type = array };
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
                return [.. Exceptions.Values, "other"];
            }

            RequireType(token, from);
            var handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind == HandleKind.TypeDefinition)
            {
                reached.Add((TypeDefinitionHandle)handle);
                return [];
            }

            if (handle.Kind != HandleKind.TypeReference)
            {
                throw new Refused($"{from} has a catch for a generic type or a type parameter; that is outside the profile.");
            }

            var name = kinds.Parent(handle).Name;
            var types = Exceptions.Where(e => name == e.Key || (Bases.TryGetValue(e.Key, out var type) && type == name) || name is "System.SystemException" or "System.Exception" or "System.Object").Select(e => e.Value).ToList();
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
                HandleKind.TypeDefinition => IsClass((TypeDefinitionHandle)handle) && md.GetTypeDefinition((TypeDefinitionHandle)handle).GetGenericParameters().Count == 0 && IsVisible((TypeDefinitionHandle)handle, from),
                HandleKind.TypeReference => kinds.IsCore(handle) && kinds.Parent(handle).Name is var type
                    && (Exceptions.ContainsKey(type) || type is "System.Exception" or "System.SystemException" or "System.Object" || ProgramFilters.CoreExceptions.Contains(type)),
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

        private static ProgramKind? Returned(MethodSignature<ProgramKind> signature) => signature.ReturnType == KindProvider.Void ? null : signature.ReturnType;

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
            (r, c) => r.Dispose(c),
            (r, c) => r.OfListOrComparer(c),
            (r, c) => r.Asked(c),
            (r, c) => r.OfBigInteger(c),
            (r, c) => r.OfDecimal(c),
            (r, c) => r.OfBuilder(c),
            (r, c) => r.OfNullable(c),
            (r, c) => r.StringCall(c),
            (r, c) => r.Opaque(c),
        ];

        /// <summary>The same for the methods with type parameters, such as those of <c>Enumerable</c>. One that none of them takes is refused.</summary>
        private static readonly ImmutableArray<Func<Reader, GenericCall, bool>> DescribedGeneric =
        [
            (r, c) => r.Empty(c),
            (r, c) => r.Predicate(c),
            (r, c) => r.Search(c),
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
                    reached.Add(owner);
                    RequireKnown(UnknownOfDelegate(owner), kinds.NameOf(owner));
                    RequireKnown(MetadataFlags.UnknownOfMethod((int)definition.Attributes), Name(token));
                    if (md.GetTypeDefinition(owner).GetGenericParameters().Count > 0)
                    {
                        throw new Refused($"{from} uses {Name(token)}; a generic delegate type of the assembly is outside the profile.");
                    }

                    if (md.StringComparer.Equals(definition.Name, ".ctor") && !MakesOne(md.GetBlobReader(definition.Signature)))
                    {
                        throw new Refused($"{from} uses {Name(token)}, a constructor of a delegate that does not take an object and the address of a method; that is outside the profile.");
                    }

                    Delegate(token, md.GetString(definition.Name), definition.DecodeSignature(kinds, []), Invoked(owner));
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

                    created.Add(MetadataTokens.GetToken(owner));
                }
                else if (i.Op == ProgramOp.Callvirt)
                {
                    virtuals.Add(token);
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
                throw new Refused($"{from} uses a generic method outside the profile (IL offset {i.Offset}). Of System.Linq it holds Any, Count, and All, Any, Count, First and FirstOrDefault with a condition, for entries that are no structs, and SequenceEqual with an explicit supported comparer or two Reverse<int> calls on int arrays.");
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

            externals[c.Token] = described with { Token = c.Token };
            return true;
        }

        private bool InitOfObject(CallSite c)
            => c.Name == ".ctor" && c.Call.Op == ProgramOp.Call && c.Type == "System.Object" && kinds.IsCore(c.Member.Parent)
                && Takes(c, new ProgramExternal(c.Token, ExternalKind.ObjectInit, [], null, "System.Object::.ctor"));

        private bool OfDelegate(CallSite c)
        {
            if (!IsActionOrFunc(c.Type) || !kinds.IsCore(c.Member.Parent) || c.Name is not (".ctor" or "Invoke"))
            {
                return false;
            }

            Delegate(c.Token, c.Name, c.Signature, Invoked(c.Member.Parent));
            return true;
        }

        private bool Dispose(CallSite c)
        {
            if (c.Type != "System.IDisposable" || c.Name != "Dispose" || c.Call.Op != ProgramOp.Callvirt || !kinds.IsCore(c.Member.Parent) || c.Signature.ParameterTypes.Length != 0)
            {
                return false;
            }

            disposes.Add(c.Token);
            methods.TryAdd(c.Token, new ProgramMethod(c.Token, 0, false, true, [ProgramKind.Object with { Type = kinds.TypeOf(c.Member.Parent).Type }], null, 0, [], [], new ProgramCode(0, []), c.FullName));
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

            externals[c.Token] = ProgramBuilder.Member(c.Token, c.Name, md.GetBlobBytes(c.Member.Signature)) is { } part && (c.Call.Op == ProgramOp.Call || (c.Call.Op == ProgramOp.Newobj && part.Operation == ProgramBuilder.Start)) ? part : throw new Refused(OtherHole(c.From, c.Member, c.Call));
            // Without a description of strings no path with it is valid, and the program is read again.
            JoinsTexts = true;
            if (texts is not null)
            {
                Class(ProgramStrings.Class);
            }

            return true;
        }

        private bool OfNullable(CallSite c)
        {
            var op = c.Call.Op;
            if (c.Type != "System.Nullable`1" || !kinds.IsCollections(c.Member.Parent) || c.Arguments is not [var held] || KindProvider.Optional(held) is not { } optional
                || op != (c.Name == ".ctor" && op == ProgramOp.Newobj ? ProgramOp.Newobj : ProgramOp.Call)
                || ProgramOptional.Method(c.Token, optional.Class, c.Name, c.Signature.ParameterTypes.Length) is not { } method)
            {
                return false;
            }

            Class(optional.Class);
            methods[c.Token] = method;
            if (c.Name == "get_Value")
            {
                externals[DescribedExceptions.NoValue.Token] = DescribedExceptions.NoValue;
            }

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
            var strings = c.Member.DecodeMethodSignature(new KindProvider(md, foreign, true, Types), []);
            if (ProgramStrings.Method(token, name, !strings.Header.IsInstance, strings.ParameterTypes) is { } described && AskForTexts())
            {
                Class(ProgramStrings.Class);
                methods[token] = described;
                return true;
            }

            if (i.Op == ProgramOp.Call && ProgramStrings.Join(token, name, !strings.Header.IsInstance, strings.ParameterTypes) is { } join)
            {
                JoinsTexts = true;
                if (texts is not null)
                {
                    Class(ProgramStrings.Class);
                    externals[token] = join;
                    return true;
                }
            }

            if (name == "get_Chars" && strings.Header.IsInstance && strings.ParameterTypes is [{ Shape: ProgramShape.Int32 }] && AskForTexts())
            {
                if (c.Before is not { Op: ProgramOp.Core, Core: CilOp.LdcI4, Operand: >= 0 and <= ProgramStrings.MaxIndex } index)
                {
                    throw new Refused($"{c.From} reads a character of a string at an index that is no constant from 0 to {ProgramStrings.MaxIndex.ToString(CultureInfo.InvariantCulture)} (IL offset {i.Offset}); that is outside the profile.");
                }

                // Which literals there are is only known at the end.
                Class(ProgramStrings.Class);
                reads.TryAdd(token, []);
                reads[token].Add((int)index.Operand);
                methods[token] = ProgramStrings.Read(token, [], new Dictionary<int, string>());
                return true;
            }

            if (ProgramStrings.Search(name, !strings.Header.IsInstance, strings.ParameterTypes) is { } search && AskForTexts())
            {
                Class(ProgramStrings.Class);
                searches.TryAdd(token, (search, new SortedSet<string>(StringComparer.Ordinal)));
                if (search.OfText)
                {
                    searches[token].Texts.Add(SoughtText(c.Before, c.SecondBefore) ?? throw new Refused(
                        $"{c.From} uses {c.FullName} with something else than a constant text of up to {ProgramStrings.MaxSought.ToString(CultureInfo.InvariantCulture)} characters and StringComparison.Ordinal (IL offset {i.Offset}); that is outside the profile."));
                }

                methods[token] = ProgramStrings.Sought(token, search, [], new Dictionary<int, string>());
                return true;
            }

            // A string is no object for the check of the stack. Before a throw the call may stand; elsewhere the path is invalid, and this says why.
            if (texts is not null && i.Op != ProgramOp.Newobj && c.Signature.Header.IsInstance)
            {
                OfString ??= $"The method {c.From} uses {c.FullName}, which is not part of the assembly (IL offset {i.Offset}).";
            }

            return false;
        }

        /// <summary>Every other member: nothing is known about what it does, and only an exception of .NET has a name.</summary>
        private bool Opaque(CallSite c)
        {
            var (token, signature) = (c.Token, c.Signature);
            ProgramKind[] self = signature.Header.IsInstance && c.Call.Op != ProgramOp.Newobj ? [ProgramKind.Object] : [];
            var external = new ProgramExternal(token, ExternalKind.Opaque, [.. self, .. signature.ParameterTypes], Returned(signature), c.FullName) { Type = kinds.TypeOf(c.Member.Parent).Type };
            if (externals.TryGetValue(token, out var earlier) && earlier.Parameters.Count != external.Parameters.Count)
            {
                throw new Refused($"{c.From} uses {external.Name} both as a call and to create an object; that is outside the profile.");
            }

            externals[token] = external;
            if (c.Call.Op == ProgramOp.Newobj && Exceptions.TryGetValue(c.Type, out var exception) && kinds.IsCore(c.Member.Parent) && external.Parameters.All(p => p.Shape == ProgramShape.Reference))
            {
                externals[token] = external with { Kind = ExternalKind.Exception, Exception = exception };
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

        /// <summary>Whether it is the signature of the constructor of a delegate: <c>void .ctor(object, native int)</c>.</summary>
        private static bool MakesOne(BlobReader signature) => Whole(signature, 0x20, 2, 0x01, 0x1C, 0x18);

        /// <summary>The exceptions the model tells apart, with their names there.</summary>
        private static readonly Dictionary<string, string> Exceptions = new(StringComparer.Ordinal)
        {
            ["System.OverflowException"] = "overflow",
            ["System.NullReferenceException"] = "nullReference",
            ["System.DivideByZeroException"] = "divideByZero",
            ["System.ArgumentException"] = "argument",
            ["System.ArgumentNullException"] = "argumentNull",
            ["System.ArgumentOutOfRangeException"] = "argumentOutOfRange",
            ["System.InvalidOperationException"] = "invalidOperation",
            ["System.NotSupportedException"] = "notSupported",
            ["System.NotImplementedException"] = "notImplemented",
            ["System.ArithmeticException"] = "arithmetic",
            ["System.FormatException"] = "format",
            ["System.IndexOutOfRangeException"] = "indexOutOfRange",
        };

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

            if ((type is ProgramTypes.List || KindProvider.IsReadOnlyList(type)) && entry == kinds.GetPrimitiveType(PrimitiveTypeCode.String))
            {
                AskForTexts();
            }

            var list = type is ProgramTypes.List || KindProvider.IsReadOnlyList(type) && !kinds.HasReadOnlyLists ? kinds.ListOf(entry) with { Type = Types.Of(type, entry.Type) } : ProgramKind.Object;
            var signature = md.GetBlobReader(member.Signature);
            // ECMA-335 II.23.2.2. Match the open signature before substituting the arguments.
            return Takes(c, (type, c.Name) switch
            {
                ("System.Collections.Generic.List`1", "get_Count") when list.Shape == ProgramShape.List && Whole(signature, 0x20, 0, 0x08)
                    => new(0, ExternalKind.ListCount, [list], ProgramKind.Int32, "System.Collections.Generic.List::get_Count"),
                ("System.Collections.Generic.List`1", "get_Item") when list.Shape == ProgramShape.List && Whole(signature, 0x20, 1, 0x13, 0, 0x08)
                    => new(0, ExternalKind.ListItem, [list, ProgramKind.Int32], entry, "System.Collections.Generic.List::get_Item"),
                (ProgramTypes.ReadOnlyCollection, "get_Count") when list.Shape == ProgramShape.List && Whole(signature, 0x20, 0, 0x08)
                    => new(0, ExternalKind.ListCount, [list], ProgramKind.Int32, "System.Collections.Generic.IReadOnlyCollection::get_Count"),
                (ProgramTypes.ReadOnlyIndexed, "get_Item") when list.Shape == ProgramShape.List && Whole(signature, 0x20, 1, 0x13, 0, 0x08)
                    => new(0, ExternalKind.ReadOnlyItem, [list, ProgramKind.Int32], entry, "System.Collections.Generic.IReadOnlyList::get_Item"),
                ("System.Collections.Generic.EqualityComparer`1", "Create") when !kinds.IsNullableOrStruct(entry) && Bytes(ref signature, 0, 2)
                    && GenericClass(ref signature, type, 1, 0x13, 0)
                    && GenericClass(ref signature, "System.Func`3", 3, 0x13, 0, 0x13, 0, 0x02)
                    && GenericClass(ref signature, "System.Func`2", 2, 0x13, 0, 0x08) && signature.RemainingBytes == 0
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

            if (externals.TryGetValue(token, out var known) && known.Kind != kind && (kind is not null || known.Kind is ExternalKind.NameOf or ExternalKind.Invariant))
            {
                throw new Refused($"{from} uses {known.Name} (IL offset {i.Offset}), which the program uses for the text of a value and for something else; that is outside the profile.");
            }

            if (kind is null)
            {
                return false;
            }

            externals[token] = kind == ExternalKind.IntText ? ProgramWritten.Decimal(token, WritesLong(token))
                : new ProgramExternal(token, kind.Value, [], ProgramKind.Object, kind == ExternalKind.NameOf ? "System.Object::ToString" : "System.Globalization.CultureInfo::get_InvariantCulture");
            if (AskForTexts())
            {
                Class(ProgramStrings.Class);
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
            return md.StringComparer.Equals(member.Name, name) && kinds.IsCore(member.Parent) && kinds.Parent(member.Parent).Name == type && Bytes(ref blob, signature);
        }

        /// <summary>
        /// The method that names the values of an enum, for a call through its type. Two constants with one value, <c>[Flags]</c> and a type that does not fit into an int stay outside: which name .NET takes,
        /// or how it writes the number, is more than the model says.
        /// </summary>
        private void Names(ProgramInstruction i, TypeDefinitionHandle from, string name)
        {
            var handle = Type(i, name);
            if (handle.Kind != HandleKind.TypeDefinition || !kinds.IsEnum((TypeDefinitionHandle)handle))
            {
                throw new Refused($"{name} calls a method of {kinds.Describe(handle)} through its type (constrained., IL offset {i.Offset}). Described is only ToString() of an enum of the assembly.");
            }

            var type = (TypeDefinitionHandle)handle;
            var definition = md.GetTypeDefinition(type);
            var full = kinds.NameOf(type);
            Refused Outside(string why) => new($"{name} asks for the text of {full} (IL offset {i.Offset}), {why}; that is outside the profile.");
            if (!IsVisible(type, from))
            {
                throw new Refused($"{name} has no access to {full} (IL offset {i.Offset}); the runtime throws there.");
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

            if (!AskForTexts())
            {
                return;
            }

            if (md.GetHeapSize(HeapIndex.UserString) > (ProgramWritten.FirstName & 0xFFFFFF))
            {
                throw new Refused($"{name} asks for the text of {full}, and the assembly has too many strings to describe one more; that is outside the profile.");
            }

            Class(ProgramStrings.Class);
            externals[ProgramWritten.Number.Token] = ProgramWritten.Number;
            foreach (var (_, text) in constants)
            {
                if (names.TryAdd(text, ProgramWritten.FirstName + names.Count))
                {
                    Spell(names[text], text);
                }
            }

            methods[(int)i.Operand] = ProgramWritten.Method((int)i.Operand, kind, [.. constants.Select(c => (c.Value, names[c.Name]))], full);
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
            var asks = name == (dictionary ? "ContainsKey" : "Contains") && Whole(signature, 0x20, 1, 0x02, 0x13, 0);
            var reads = !asks && dictionary && name == "get_Item" && Whole(signature, 0x20, 1, 0x13, 1, 0x13, 0);
            var tries = !asks && !reads && dictionary && name == "TryGetValue" && Whole(signature, 0x20, 2, 0x02, 0x13, 0, 0x10, 0x13, 1);
            if (!(asks || reads || tries))
            {
                return false;
            }

            var key = arguments[0];
            if (key == kinds.GetPrimitiveType(PrimitiveTypeCode.String) && !AskForTexts())
            {
                // Until the code is read again the member is what it is, so that the address before it is none of another use.
                externals[token] = new ProgramExternal(token, tries ? ExternalKind.TryGet : ExternalKind.Opaque, [ProgramKind.Object, key], tries ? arguments[1] : null, c.FullName);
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
                Class(ProgramStrings.Class);
            }

            if (tries)
            {
                externals[token] = new ProgramExternal(token, ExternalKind.TryGet, [self, key], arguments[1], full);
                return true;
            }

            methods[token] = asks ? ProgramQuestions.Contains(token, self, key, dictionary, full) : ProgramQuestions.Item(token, self, key, arguments[1], full);
            externals[ProgramQuestions.Has.Token] = ProgramQuestions.Has;
            if (reads)
            {
                externals[ProgramQuestions.Kept.Token] = ProgramQuestions.Kept;
                externals[DescribedExceptions.MissingKey.Token] = DescribedExceptions.MissingKey;
            }

            if (dictionary && key.Shape == ProgramShape.Reference)
            {
                externals[DescribedExceptions.NoKey.Token] = DescribedExceptions.NoKey;
            }

            return true;
        }

        /// <summary>The two methods C# calls for <c>lock</c>: <c>void Enter(object, ref bool)</c> and <c>void Exit(object)</c>.</summary>
        private bool Monitor(CallSite c)
        {
            var signature = md.GetBlobReader(c.Member.Signature);
            return c.Type == "System.Threading.Monitor" && c.Call.Op == ProgramOp.Call && kinds.IsThreading(c.Member.Parent) && Takes(c,
                c.Name == "Enter" && Whole(signature, 0, 2, 0x01, 0x1C, 0x10, 0x02)
                    ? new(0, ExternalKind.MonitorEnter, [ProgramKind.Object, ProgramKind.Other], null, "System.Threading.Monitor::Enter")
                : c.Name == "Exit" && Whole(signature, 0, 1, 0x01, 0x1C)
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

        private static bool Bytes(ref BlobReader blob, params ReadOnlySpan<byte> expected)
        {
            foreach (var b in expected)
            {
                if (blob.RemainingBytes == 0 || blob.ReadByte() != b)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether the signature, or what is left of it, is this and nothing more.</summary>
        private static bool Whole(BlobReader signature, params ReadOnlySpan<byte> expected) => Bytes(ref signature, expected) && signature.RemainingBytes == 0;

        private bool GenericClass(ref BlobReader signature, string name, params ReadOnlySpan<byte> arguments)
            => Bytes(ref signature, 0x15, 0x12) && signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type
                && kinds.IsCollections(type) && kinds.Parent(type).Name == name && Bytes(ref signature, arguments);

        /// <summary>Whether it is a static method of this type with one type parameter (ECMA-335 II.23.2.2). The assembly is not looked at.</summary>
        /// <param name="signature">What stands behind that, from the number of parameters on.</param>
        private bool HasOneTypeParameter(GenericCall c, string type, out BlobReader signature)
        {
            signature = md.GetBlobReader(c.Member.Signature);
            return kinds.Parent(c.Member.Parent).Name == type && Bytes(ref signature, 0x10, 1);
        }

        /// <summary>The type of the entries for a method of <c>Enumerable</c> with one type parameter; null for any other method and for entries the model does not describe.</summary>
        /// <param name="signature">What stands behind the number of type parameters, from the number of parameters on.</param>
        private ProgramKind? OfEntries(GenericCall c, out BlobReader signature)
        {
            signature = default;
            return c.Specification.DecodeSignature(kinds, []) is [{ Type: not 0 } entry] && !kinds.IsNullableOrStruct(entry)
                && kinds.IsLinq(c.Member.Parent) && HasOneTypeParameter(c, "System.Linq.Enumerable", out signature) ? entry : null;
        }

        /// <summary><c>Reverse</c> of an array of <c>int</c>, and <c>SequenceEqual</c> (ADR-13, ADR-14).</summary>
        private bool Linq(GenericCall c)
        {
            const string enumerable = "System.Collections.Generic.IEnumerable`1";
            if (OfEntries(c, out var signature) is not { } entry)
            {
                return false;
            }

            var (token, member) = (c.Token, c.Member);
            // Enum entries also map to Int32 in the program. Only the actual System.Int32 instantiation is in the iterator profile.
            var arguments = md.GetBlobReader(c.Specification.Signature);
            var ints = Whole(arguments, 0x0a, 1, 0x08);
            var count = signature.ReadCompressedInteger();
            if (md.StringComparer.Equals(member.Name, "Reverse") && count == 1 && ints
                && GenericClass(ref signature, enumerable, 1, 0x1e, 0) && Whole(signature, 0x1d, 0x1e, 0))
            {
                externals[token] = new(token, ExternalKind.ReverseInts, [ProgramKind.ArrayOf(entry)], ProgramKind.Object, "System.Linq.Enumerable::Reverse<int>");
                return true;
            }

            if (!md.StringComparer.Equals(member.Name, "SequenceEqual") || !Bytes(ref signature, 0x02)
                || !GenericClass(ref signature, enumerable, 1, 0x1e, 0) || !GenericClass(ref signature, enumerable, 1, 0x1e, 0))
            {
                return false;
            }

            var sequence = ProgramKind.Object with { Type = Types.Of(ProgramTypes.Sequence, entry.Type) };
            ProgramExternal? equal = count switch
            {
                2 when ints && signature.RemainingBytes == 0
                    => new(token, ExternalKind.IteratorEqual, [ProgramKind.Object, ProgramKind.Object], ProgramKind.Bool, "System.Linq.Enumerable::SequenceEqual<int>"),
                3 when GenericClass(ref signature, "System.Collections.Generic.IEqualityComparer`1", 1, 0x1e, 0) && signature.RemainingBytes == 0
                    => new(token, ExternalKind.SequenceEqual, [sequence, sequence, ProgramKind.Object with { Type = Types.Of(ProgramTypes.Comparer, entry.Type) }], ProgramKind.Bool, "System.Linq.Enumerable::SequenceEqual"),
                _ => null,
            };
            if (equal is null)
            {
                return false;
            }

            externals[token] = equal;
            return true;
        }

        /* Access */

        /// <summary>
        /// The runtime throws when a method uses a member it has no access to (ECMA-335 I.8.5.3). The model knows no access, so
        /// such code is refused here. A C# compiler does not write it.
        /// </summary>
        private void RequireAccess(ProgramInstruction i, TypeDefinitionHandle from, string name)
        {
            if (!MetadataFlags.UsesMember(i.Op))
            {
                return;
            }

            var handle = Handle(i, name);
            foreach (var argument in Arguments(handle))
            {
                if (!IsVisible(argument, from))
                {
                    throw new Refused($"{name} has no access to {kinds.NameOf(argument)} (IL offset {i.Offset}); the runtime throws there.");
                }
            }

            var (owner, attributes, member) = handle.Kind switch
            {
                HandleKind.MethodDefinition when md.GetMethodDefinition((MethodDefinitionHandle)handle) is var m => (m.GetDeclaringType(), (int)m.Attributes, m.Name),
                HandleKind.FieldDefinition when md.GetFieldDefinition((FieldDefinitionHandle)handle) is var f => (f.GetDeclaringType(), (int)f.Attributes, f.Name),
                _ => default,
            };
            if (!owner.IsNil && !(IsVisible(owner, from) && Reaches(MetadataFlags.OfMember(attributes), owner, from)))
            {
                throw new Refused($"{name} has no access to {kinds.NameOf(owner)}::{md.GetString(member)} (IL offset {i.Offset}); the runtime throws there.");
            }
        }

        /// <summary>The types of the assembly among the type arguments of a generic method or of the generic type a member belongs to. The runtime asks for access to them as well.</summary>
        private IReadOnlyCollection<TypeDefinitionHandle> Arguments(EntityHandle member)
        {
            var named = new KindProvider(md, foreign, true, Types);
            if (member.Kind == HandleKind.MethodSpecification)
            {
                md.GetMethodSpecification((MethodSpecificationHandle)member).DecodeSignature(named, []);
            }
            else if (member.Kind == HandleKind.MemberReference && md.GetMemberReference((MemberReferenceHandle)member).Parent is { Kind: HandleKind.TypeSpecification } type)
            {
                md.GetTypeSpecification((TypeSpecificationHandle)type).DecodeSignature(named, []);
            }

            return named.Defined;
        }

        /// <summary>Whether every type around <paramref name="type"/> lets <paramref name="from"/> see the one inside.</summary>
        private bool IsVisible(TypeDefinitionHandle type, TypeDefinitionHandle from)
        {
            for (var at = type; md.GetTypeDefinition(at).GetDeclaringType() is { IsNil: false } outer; at = outer)
            {
                if (!Reaches(MetadataFlags.OfNestedType((int)md.GetTypeDefinition(at).Attributes), outer, from))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Access within one assembly: a private member from its type and those nested in it, a protected one also from derived types.</summary>
        private bool Reaches(AccessScope scope, TypeDefinitionHandle owner, TypeDefinitionHandle from)
        {
            if (MetadataFlags.Reaches(scope, same: false, derives: false))
            {
                return true;
            }

            for (var at = from; !at.IsNil; at = md.GetTypeDefinition(at).GetDeclaringType())
            {
                // The base classes are read only where they count.
                if (MetadataFlags.Reaches(scope, at == owner, derives: false) || (MetadataFlags.Reaches(scope, same: false, derives: true) && Derives(at, owner)))
                {
                    return true;
                }
            }

            return false;
        }

        private bool Derives(TypeDefinitionHandle type, TypeDefinitionHandle from)
        {
            for (var at = md.GetTypeDefinition(type).BaseType; at.Kind == HandleKind.TypeDefinition && !at.IsNil; at = md.GetTypeDefinition((TypeDefinitionHandle)at).BaseType)
            {
                if ((TypeDefinitionHandle)at == from)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsActionOrFunc(string type) => type == "System.Action" || type.StartsWith("System.Action`", StringComparison.Ordinal) || type.StartsWith("System.Func`", StringComparison.Ordinal);

        /// <summary>A delegate type of the assembly, or an <c>Action</c> or a <c>Func</c>, with the parameters and the result of its <c>Invoke</c>; a mere object if the metadata does not say them.</summary>
        private (ProgramKind Type, ImmutableArray<ProgramKind> Parameters, ProgramKind? Returns) Invoked(EntityHandle type)
        {
            if (type.Kind == HandleKind.TypeDefinition)
            {
                var invoked = md.GetTypeDefinition((TypeDefinitionHandle)type).GetMethods().Select(md.GetMethodDefinition).Where(m => md.StringComparer.Equals(m.Name, "Invoke")).Select(m => m.DecodeSignature(kinds, [])).ToList();
                return invoked is [var invoke] ? (kinds.DelegateTypeOf(type), invoke.ParameterTypes, Returned(invoke)) : (ProgramKind.Object, [], null);
            }

            var (name, arguments) = kinds.Parent(type);
            var isAction = name.StartsWith("System.Action", StringComparison.Ordinal);
            return isAction || arguments.Length > 0 ? (kinds.DelegateTypeOf(type), isAction ? arguments : arguments[..^1], isAction ? null : arguments[^1]) : (ProgramKind.Object, [], null);
        }

        /// <param name="type">The delegate type with the parameters and the result of its <c>Invoke</c>; a mere object if the metadata does not say them.</param>
        private void Delegate(int token, string name, MethodSignature<ProgramKind> signature, (ProgramKind Type, ImmutableArray<ProgramKind> Parameters, ProgramKind? Returns) type)
            => externals[token] = name switch
            {
                ".ctor" => new ProgramExternal(token, ExternalKind.DelegateNew, type.Type.Delegate > 0 ? type.Parameters : [], type.Returns, "delegate constructor") { Delegate = type.Type.Delegate, Type = type.Type.Type },
                "Invoke" => new ProgramExternal(token, ExternalKind.DelegateInvoke, signature.ParameterTypes, Returned(signature), "delegate Invoke")
                {
                    // The call gives and gets what the type says: the signature is that of its Invoke.
                    Delegate = type.Type.Delegate,
                    Type = type.Type.Type,
                },
                _ => throw new Refused($"The method {name} of a delegate is outside the profile."),
            };

        /* Classes */

        /// <summary>Refuses a row of the metadata with a flag the model does not know. The tables in the proof file have no place for one, so nothing there would show it.</summary>
        private static void RequireKnown(int unknown, string name)
        {
            if (unknown != 0)
            {
                throw new Refused($"{name} has metadata flags the model does not know (0x{unknown.ToString("X", CultureInfo.InvariantCulture)}); that is outside the profile.");
            }
        }

        private bool IsClass(TypeDefinitionHandle type) => !kinds.IsValueType(type) && (md.GetTypeDefinition(type).Attributes & TypeAttributes.Interface) == 0;

        /// <summary>
        /// A struct or an interface as the place where a static method is written. It gets no line in the table of classes, because no object of it
        /// takes part. What it runs before the method, and type parameters, count as they do for a class.
        /// </summary>
        private ProgramClass Place(TypeDefinitionHandle handle)
        {
            reached.Add(handle);
            var type = md.GetTypeDefinition(handle);
            var name = kinds.NameOf(handle);
            if (type.GetGenericParameters().Count > 0)
            {
                throw new Refused($"{name} has type parameters; generic types are outside the profile.");
            }

            RequireKnown(CilExtractor.UnknownOfPlace(type), name);
            RefuseInitializer(type, name);
            return new ProgramClass(MetadataTokens.GetToken(handle), [], true, name);
        }

        /// <summary>Without beforefieldinit the runtime runs it before a constructor or a static method, otherwise only before an access to a static field.</summary>
        private void RefuseInitializer(TypeDefinition type, string name)
        {
            if (MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false) && Initializer(type) is not null)
            {
                throw new Refused($"{name} has a static constructor; it can run before the method and can throw.");
            }
        }

        private ProgramClass Class(int token)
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
            reached.Add(handle);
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

                RequireKnown(MetadataFlags.UnknownOfType((int)type.Attributes), name);
                RefuseInitializer(type, name);
                bases.Add(MetadataTokens.GetToken(at));
                if (type.BaseType.Kind != HandleKind.TypeDefinition)
                {
                    // The constructor of such a class asks whether the object is of it.
                    if (IsException(type.BaseType))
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

        private MethodDefinitionHandle? Initializer(TypeDefinition type)
        {
            foreach (var handle in type.GetMethods())
            {
                if (md.StringComparer.Equals(md.GetMethodDefinition(handle).Name, ".cctor"))
                {
                    return handle;
                }
            }

            return null;
        }

        /// <summary>
        /// What a virtual call runs, for every class whose objects the program knows exactly: those it creates and the
        /// sealed ones. The methods found join the program.
        /// </summary>
        private void Dispatch()
        {
            foreach (var slot in disposes)
            {
                foreach (var type in classes.Values.Where(c => c.Token >> 24 == (int)HandleKind.TypeDefinition && !c.IsStruct && (c.IsSealed || created.Contains(c.Token)) && !overrides.ContainsKey((c.Token, slot))).ToList())
                {
                    if (Disposed(type) is { } target)
                    {
                        overrides[(type.Token, slot)] = target;
                        pending.Enqueue(target);
                    }
                }
            }

            foreach (var slot in virtuals.Where(v => methods[v].IsVirtual))
            {
                foreach (var type in classes.Values.Where(c => (c.IsSealed || created.Contains(c.Token)) && c.Bases.Contains(methods[slot].Owner)))
                {
                    if (overrides.TryAdd((type.Token, slot), 0))
                    {
                        var target = Override(type, slot);
                        overrides[(type.Token, slot)] = target;
                        pending.Enqueue(target);
                    }
                }
            }
        }

        /// <summary>
        /// What <c>IDisposable.Dispose</c> runs for an object of the class (ECMA-335 II.12.2): the public virtual method of that name in the last class that names the
        /// interface or below it, or the override of it. Null if the class is not disposable.
        /// </summary>
        private int? Disposed(ProgramClass type)
        {
            var names = type.Bases.Where(b => b >> 24 == (int)HandleKind.TypeDefinition).Select(b => (Token: b, Type: md.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(b)))).ToList();
            var at = names.FindIndex(b => b.Type.GetInterfaceImplementations().Select(md.GetInterfaceImplementation).Any(i => i.Interface.Kind == HandleKind.TypeReference && kinds.IsCore(i.Interface) && kinds.Parent(i.Interface).Name == "System.IDisposable"));
            if (at < 0)
            {
                return null;
            }

            foreach (var (owner, definition) in names.Skip(at))
            {
                if (definition.GetMethodImplementations().Select(md.GetMethodImplementation).Any(i => Declared(i.MethodDeclaration) == "Dispose"))
                {
                    throw new Refused($"{kinds.NameOf((TypeDefinitionHandle)MetadataTokens.EntityHandle(owner))} implements IDisposable.Dispose explicitly; that is outside the profile.");
                }

                foreach (var method in definition.GetMethods())
                {
                    var called = md.GetMethodDefinition(method);
                    if (md.StringComparer.Equals(called.Name, "Dispose") && MetadataFlags.IsPublicVirtual((int)called.Attributes)
                        && called.GetGenericParameters().Count == 0 && called.DecodeSignature(kinds, []) is { ParameterTypes.Length: 0 } signature && Returned(signature) is null)
                    {
                        var slot = MetadataTokens.GetToken(method);
                        if (!methods.ContainsKey(slot))
                        {
                            Method(slot);
                        }

                        // A row below can name the interface although its class does not list it again.
                        foreach (var below in names.Take(at).Where(b => b.Type.GetMethodImplementations().Select(i => md.GetMethodImplementation(i).MethodDeclaration).Any(IsOfDisposable)))
                        {
                            throw new Refused($"{Name(slot)} is overridden explicitly in {kinds.NameOf((TypeDefinitionHandle)MetadataTokens.EntityHandle(below.Token))}; that is outside the profile.");
                        }

                        return Override(type, slot);
                    }
                }
            }

            throw new Refused($"{type.Name} is IDisposable, but its method Dispose was not found in the assembly.");

            bool IsOfDisposable(EntityHandle method) => method.Kind == HandleKind.MemberReference && kinds.Parent(md.GetMemberReference((MemberReferenceHandle)method).Parent).Name == "System.IDisposable";
        }

        /// <summary>
        /// The last override of the slot from its class down to <paramref name="type"/> (ECMA-335 II.10.3). A method
        /// of the same name with <c>newslot</c> starts another slot: what follows it overrides that one.
        /// </summary>
        private int Override(ProgramClass type, int slot)
        {
            var called = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(slot));
            var name = md.GetString(called.Name);
            var signature = Signature(called, []);
            var target = slot;
            // The loop ends at a new slot and does not look at the class of the slot; a row can stand there as well.
            RefuseReplaced(slot, (TypeDefinitionHandle)MetadataTokens.EntityHandle(type.Token));
            foreach (var token in type.Bases.TakeWhile(b => b != methods[slot].Owner).Reverse())
            {
                var definition = md.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(token));
                if (definition.GetMethodImplementations().Select(md.GetMethodImplementation).Any(i => Declared(i.MethodDeclaration) == name))
                {
                    throw new Refused($"{Name(slot)} is overridden explicitly in {kinds.NameOf((TypeDefinitionHandle)MetadataTokens.EntityHandle(token))}; that is outside the profile.");
                }

                var same = definition.GetMethods().Select(h => (Handle: h, Method: md.GetMethodDefinition(h)))
                    .Where(m => (m.Method.Attributes & MethodAttributes.Virtual) != 0 && md.StringComparer.Equals(m.Method.Name, name)
                        && ((m.Method.Attributes & MethodAttributes.NewSlot) != 0 ? Signature(m.Method, []) == signature : IsSame(Signature(m.Method, []), signature, slot))).ToList();
                if (same.Exists(m => (m.Method.Attributes & MethodAttributes.NewSlot) != 0))
                {
                    break;
                }

                target = same.Count > 0 ? MetadataTokens.GetToken(same[0].Handle) : target;
            }

            return (md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(target)).Attributes & MethodAttributes.Abstract) == 0 ? target
                : throw new Refused($"{type.Name} can have objects, but {Name(target)} is abstract and has no override there; that is not valid code.");
        }

        private string Declared(EntityHandle method) => method.Kind == HandleKind.MethodDefinition
            ? md.GetString(md.GetMethodDefinition((MethodDefinitionHandle)method).Name)
            : md.GetString(md.GetMemberReference((MemberReferenceHandle)method).Name);

        /* Fields */

        private void Field(int token, string from, ProgramOp op = ProgramOp.Ldfld)
        {
            if (fields.ContainsKey(token))
            {
                return;
            }

            var handle = MetadataTokens.EntityHandle(token);
            if (PartOfTuple(token, handle, op, from))
            {
                return;
            }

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

            RequireKnown(MetadataFlags.UnknownOfField((int)definition.Attributes), $"{kinds.NameOf(definition.GetDeclaringType())}::{md.GetString(definition.Name)}");
            var owner = MetadataTokens.GetToken(definition.GetDeclaringType());
            // A struct in a field changes through the address of the field; the model has no such place.
            var kind = definition.DecodeSignature(kinds, []);
            fields[token] = new ProgramField(token, owner, kind.Shape == ProgramShape.Reference && kinds.IsStruct(kind.Class) ? ProgramKind.Other : kind, $"{Class(owner).Name}::{md.GetString(definition.Name)}");
        }

        private int Field(FieldName name)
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
                    AsksForTexts |= texts is null && md.GetFieldDefinition(field).DecodeSignature(new KindProvider(md, foreign, true, Types), []) is { Shape: ProgramShape.Array or ProgramShape.List, Class: ProgramStrings.Class };
                    return MetadataTokens.GetToken(field);
                }
            }

            throw new Refused($"The assembly has no field {name.Class}::{name.Name}, which the contract names.");
        }

        /* Static fields */

        /// <summary>Whether the field is one of the constants of decimal (ADR-48).</summary>
        private bool Constant(int token, MemberReferenceHandle handle)
        {
            var field = md.GetMemberReference(handle);
            var signature = md.GetBlobReader(field.Signature);
            if (!kinds.IsDecimal(field.Parent) || ProgramDecimal.Field(token, md.GetString(field.Name)) is not { } constant || !Bytes(ref signature, 0x06, 0x11) || !kinds.IsDecimal(signature.ReadTypeHandle()) || signature.RemainingBytes > 0)
            {
                return false;
            }

            externals[token] = constant;
            return true;
        }

        /// <summary>
        /// A constant or an object of a <c>static readonly</c> field (ADR-22, ADR-30), and the two static fields for which the C# compiler guarantees a fixed content: the cache of a delegate and
        /// the object a delegate without captured variables is called on. The content is not believed because of the name; every
        /// store to the field in the whole assembly is checked. The type is private to another one, so that no other assembly can store to it.
        /// </summary>
        private void Static(int token, string from)
        {
            if (externals.ContainsKey(token) || (Entity(token) is { Kind: HandleKind.MemberReference } reference && Constant(token, (MemberReferenceHandle)reference)))
            {
                return;
            }

            // First: under another token can stand a method of the program or a call of Array.Empty.
            if (Entity(token) is not { Kind: HandleKind.FieldDefinition } handle)
            {
                throw new Refused($"{from} uses a static field of a generic type or of another assembly; that is outside the profile.");
            }

            if (statics.ContainsKey(token) || methods.ContainsKey(token))
            {
                return;
            }

            var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
            var owner = field.GetDeclaringType();
            var type = md.GetTypeDefinition(owner);
            var name = $"{kinds.NameOf(owner)}::{md.GetString(field.Name)}";
            reached.Add(owner);
            // The runtime does not run such a method.
            if (MetadataFlags.IsInstanceField((int)field.Attributes))
            {
                throw new Refused($"{from} uses {name}, a field of an object, as a static field; that is not valid code.");
            }

            RequireKnown(CilExtractor.UnknownOfPlace(type), kinds.NameOf(owner));
            RequireKnown(UnknownOfStatic(field), name);
            if (Describe(token, field, type, name) is not { } reason)
            {
                return;
            }

            var refused = new Refused($"{from} uses the static field {name}; outside the profile is every static field but a readonly one with a constant or a new object: {reason}.");
            // What spoils a readonly field spoils one that C# writes as well: its name can stand in an attribute, and the code of another lambda can keep the class from loading.
            if (IsReachedOtherwise(field) || IsOfOneThread(field) || Loads(owner) is not null || MetadataFlags.OfNestedType((int)type.Attributes) != AccessScope.Type || !md.GetString(type.Name).StartsWith("<>", StringComparison.Ordinal)
                || MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false))
            {
                throw refused;
            }

            // An access runs the static constructor of the type. It must do nothing but create the one object.
            var instance = 0;
            if (Initializer(type) is { } initializer)
            {
                instance = Instance(initializer, owner) ?? throw refused;
            }

            var stores = Stores(token) ?? throw refused;
            if (token == instance)
            {
                if (stores.Count != 1)
                {
                    throw refused;
                }

                statics[token] = new ProgramStatic(token, 0, false, MetadataTokens.GetToken(owner), name) { Type = kinds.TypeOf(owner).Type };
                Class(MetadataTokens.GetToken(owner));
                return;
            }

            // Before every store the same delegate is made: the object or null, ldftn, newobj and mostly dup.
            var contents = stores.Select(s => Cached(s.Code, s.At, instance, owner)).Distinct().ToList();
            if (contents is not [{ } content])
            {
                throw new Refused($"{from} makes a delegate of another type than Action, Func or one of the assembly, or one to a method of another assembly or of another class than its object; that is outside the profile.");
            }

            statics[token] = new ProgramStatic(token, content.Method, content.Bound, 0, name) { Delegate = content.Type, Type = content.Exact };
            pending.Enqueue(content.Method);
        }

        /// <summary>The method and the type of the delegate the store at this position caches; <c>null</c> if it can store anything else.</summary>
        private (int Method, bool Bound, int Type, int Exact)? Cached(List<IlInstruction> code, int at, int instance, TypeDefinitionHandle owner)
        {
            // A delegate the method makes but never uses is stored without a copy.
            var create = at > 0 && code[at - 1].Op == ILOpCode.Dup ? at - 2 : at - 1;
            if (create < 2 || code[create].Op != ILOpCode.Newobj || DelegateMade(code[create].Operand) is not { } type
                || code[create - 1].Op != ILOpCode.Ldftn || Entity(code[create - 1].Operand).Kind != HandleKind.MethodDefinition)
            {
                return null;
            }

            var (first, last) = (code[create - 2], code[at]);
            var bound = first.Op == ILOpCode.Ldsfld && first.Operand == instance;
            if (bound && md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(code[create - 1].Operand)).GetDeclaringType() != owner)
            {
                return null;
            }

            return (bound || first.Op == ILOpCode.Ldnull) && !code.Exists(i => i.Targets.Any(t => t > first.Offset && t <= last.Offset)) ? (code[create - 1].Operand, bound, type.Delegate, type.Type) : null;
        }

        /// <summary>The delegate type whose member the token names, a mere object for a generic one of the assembly; <c>null</c> if it is no delegate.</summary>
        private ProgramKind? DelegateMade(int token)
        {
            var handle = Entity(token);
            return handle.Kind switch
            {
                HandleKind.MethodDefinition when md.GetMethodDefinition((MethodDefinitionHandle)handle).GetDeclaringType() is var type && kinds.IsDelegate(type) => kinds.DelegateTypeOf(type),
                HandleKind.MemberReference when md.GetMemberReference((MemberReferenceHandle)handle).Parent is var parent && kinds.IsCore(parent) && IsActionOrFunc(kinds.Parent(parent).Name) => kinds.DelegateTypeOf(parent),
                _ => null,
            };
        }

        /// <summary>The flags of a delegate type the model does not know. <c>Abstract</c> is one: the runtime makes no delegate of such a type.</summary>
        private int UnknownOfDelegate(TypeDefinitionHandle type)
        {
            var attributes = md.GetTypeDefinition(type).Attributes;
            return MetadataFlags.UnknownOfType((int)attributes) | (int)(attributes & TypeAttributes.Abstract);
        }

        /// <summary>The static field of the type in which its static constructor puts a new object of the type, if that is all it does.</summary>
        private int? Instance(MethodDefinitionHandle initializer, TypeDefinitionHandle owner)
        {
            // The runtime runs both only if they are marked as constructors.
            if (Straight(initializer)?.Code is not [{ Op: ILOpCode.Newobj } create, { Op: ILOpCode.Stsfld } store, { Op: ILOpCode.Ret }]
                || Entity(create.Operand) is not { Kind: HandleKind.MethodDefinition } constructor
                || md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType() != owner
                || Straight((MethodDefinitionHandle)constructor)?.Code is not [{ Op: ILOpCode.Ldarg_0 }, { Op: ILOpCode.Call } call, { Op: ILOpCode.Ret }]
                || Entity(call.Operand) is not { Kind: HandleKind.MemberReference } parent
                || !IsObjectConstructor((MemberReferenceHandle)parent) || (md.GetTypeDefinition(owner).Attributes & TypeAttributes.Abstract) != 0)
            {
                return null;
            }

            return IsOwn(store.Operand, owner) ? store.Operand : null;
        }

        /// <summary>The instructions of a body without <c>nop</c>.</summary>
        private List<IlInstruction> Body(MethodDefinitionHandle handle)
            => IlReader.Read(pe.GetMethodBody(md.GetMethodDefinition(handle).RelativeVirtualAddress).GetILReader()).Where(i => i.Op != ILOpCode.Nop).ToList();

        /// <summary>
        /// Every store to a static field in the assembly; <c>null</c> if anything else than <c>ldsfld</c> or <c>stsfld</c> names the field by its own token. The instructions for the
        /// fields of objects reach a static one too and ignore the object. A method that is not marked as IL does not run, whatever stands in it.
        /// </summary>
        private List<(List<IlInstruction> Code, int At)>? Stores(int field)
        {
            uses ??= md.MethodDefinitions.Where(h => md.GetMethodDefinition(h) is { RelativeVirtualAddress: not 0 } m && (m.ImplAttributes & MethodImplAttributes.CodeTypeMask) == MethodImplAttributes.IL)
                .Select(Body).SelectMany(code => code.Select((_, at) => (Code: code, At: at)))
                .Where(u => u.Code[u.At] is { Literal: null, Op: not ILOpCode.Ldsfld } i && i.Operand >> 24 == (int)HandleKind.FieldDefinition).ToLookup(u => u.Code[u.At].Operand);
            var found = uses[field].ToList();
            return found.Exists(u => u.Code[u.At].Op != ILOpCode.Stsfld) ? null : found;
        }

        private string Name(int token)
        {
            var definition = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
            return kinds.NameOf(definition.GetDeclaringType()) + "::" + md.GetString(definition.Name);
        }
    }

    /// <summary>Types as the model sees them. The context holds the type arguments of a generic delegate.</summary>
    private sealed class KindProvider(MetadataReader md, IReadOnlyDictionary<string, ProgramKind> foreign, bool texts, ProgramTypes types, bool floatingPoint = false) : ISignatureTypeProvider<ProgramKind, ImmutableArray<ProgramKind>>
    {
        private const int OpenAction = -1;
        private const int OpenFunc = -2;
        private readonly SortedSet<string> used = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> functions = new(StringComparer.Ordinal);

        public IReadOnlyCollection<string> ForeignEnums => used;

        /// <summary>The numbers for <see cref="ProgramKind.Type"/>.</summary>
        public ProgramTypes Types => types;

        /// <summary>The types of the assembly that were read.</summary>
        public HashSet<TypeDefinitionHandle> Defined { get; } = [];

        /// <summary>Whether a type of another assembly was read, apart from <c>List</c> and <c>Nullable</c>.</summary>
        public bool NamesOther { get; private set; }

        /// <summary>The result of a method without one; no slot has this kind.</summary>
        public static ProgramKind Void => new(ProgramShape.Other, -1);

        /// <summary>The two interfaces behind which the model takes a list for granted (ADR-61).</summary>
        [Verify]
        public static bool IsReadOnlyList(string type)
        {
            Spec.Ensures((bool r) => r == (type == "System.Collections.Generic.IReadOnlyList`1" || type == "System.Collections.Generic.IReadOnlyCollection`1"));

            return type is ProgramTypes.ReadOnlyIndexed or ProgramTypes.ReadOnlyCollection;
        }

        private bool? hasReadOnlyLists;

        /// <summary>
        /// Whether a type of the assembly names one of them as its interface. Then such a slot can hold an object of the assembly, which can count as it likes. The classes C# makes for
        /// <c>[a, b]</c> do not count: their names cannot stand in C#, and they answer like a list except for an index outside.
        /// </summary>
        public bool HasReadOnlyLists => hasReadOnlyLists ??= Implements(ProgramTypes.ReadOnlyIndexed) || Implements(ProgramTypes.ReadOnlyCollection);

        /// <summary>Whether a type of the assembly, apart from those classes, names this generic interface.</summary>
        public bool Implements(string type) => md.TypeDefinitions.Select(md.GetTypeDefinition)
            .Where(t => !md.GetString(t.Name).StartsWith("<>z__ReadOnly", StringComparison.Ordinal))
            .SelectMany(t => t.GetInterfaceImplementations()).Select(i => md.GetInterfaceImplementation(i).Interface)
            .Any(i => i.Kind == HandleKind.TypeSpecification && Generic(i) is { } generic && NameOf(generic) == type);

        /// <summary><c>List</c> before its type argument; no slot has this kind.</summary>
        private static ProgramKind OpenList => new(ProgramShape.List, -1);

        /// <summary><c>Nullable</c> before its type argument; no slot has this kind.</summary>
        private static ProgramKind OpenNullable => new(ProgramShape.Other, -2);

        /// <summary>The builder of an interpolated text (<see cref="ProgramBuilder"/>). A local variable gets <see cref="ProgramBuilder.Kind"/> for it; in every other place it is a type the model does not describe.</summary>
        public static ProgramKind Handler => new(ProgramShape.Other, -3);

        /// <summary>The kind of a <c>Nullable</c> whose value the model describes; null for another one.</summary>
        public static ProgramKind? Optional(ProgramKind value) => ProgramOptional.HasValue(value.Shape) ? ProgramKind.Of(ProgramOptional.Class(value.Shape)) : null;

        /// <summary>The delegate type a member belongs to, with <see cref="ProgramKind.Delegate"/> and <see cref="ProgramKind.Type"/>.</summary>
        public ProgramKind DelegateTypeOf(EntityHandle type) => TypeOf(type) is { Delegate: > 0 } known ? known : ProgramKind.Object;

        /// <summary>A class or an interface, as a signature names it.</summary>
        /// <param name="context">What stands for the type parameters in it.</param>
        public ProgramKind TypeOf(EntityHandle type, ImmutableArray<ProgramKind>? context = null) => type.Kind switch
        {
            HandleKind.TypeDefinition => GetTypeFromDefinition(md, (TypeDefinitionHandle)type, 0),
            HandleKind.TypeReference => GetTypeFromReference(md, (TypeReferenceHandle)type, (byte)SignatureTypeKind.Class),
            HandleKind.TypeSpecification => GetTypeFromSpecification(md, context ?? [], (TypeSpecificationHandle)type, 0),
            _ => ProgramKind.Object,
        };

        /// <summary>
        /// The number of the <c>Func</c> with these types, or of the <c>Action</c> if there is no result. Two types that differ in classes only have the same number: C# passes a
        /// <c>Func&lt;object, int&gt;</c> as a <c>Func&lt;string, int&gt;</c>, and the runtime handles both alike.
        /// </summary>
        public int Function(ImmutableArray<ProgramKind> parameters, ProgramKind? returns)
        {
            var key = string.Join(' ', parameters.Append(returns ?? Void).Select(k => k.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List && !IsNullableOrStruct(k)
                ? k.Delegate.ToString(CultureInfo.InvariantCulture) : $"{k.Shape}:{k.Class.ToString(CultureInfo.InvariantCulture)}"));
            functions.TryAdd(key, functions.Count + 1);
            return functions[key];
        }

        public ProgramKind GetPrimitiveType(PrimitiveTypeCode typeCode)
            => Primitive(typeCode, texts) with { Type = types.Of("System." + typeCode, typeCode is PrimitiveTypeCode.String or PrimitiveTypeCode.Object) };

        private ProgramKind Primitive(PrimitiveTypeCode typeCode, bool texts) => typeCode switch
        {
            PrimitiveTypeCode.Void => Void,
            PrimitiveTypeCode.Boolean => ProgramKind.Bool,
            PrimitiveTypeCode.Int32 => ProgramKind.Int32,
            PrimitiveTypeCode.Int64 => ProgramKind.Int64,
            PrimitiveTypeCode.Single when floatingPoint => new ProgramKind(ProgramShape.Single),
            PrimitiveTypeCode.Double when floatingPoint => new ProgramKind(ProgramShape.Double),
            // ECMA-335 I.12.1.2: a character is an unsigned number of 16 bits.
            PrimitiveTypeCode.Char => new ProgramKind(ProgramShape.UInt16),
            PrimitiveTypeCode.String when texts => ProgramKind.Of(ProgramStrings.Class),
            PrimitiveTypeCode.String or PrimitiveTypeCode.Object => ProgramKind.Object,
            _ => ProgramKind.Integer(typeCode.ToString()) ?? ProgramKind.Other,
        };

        public ProgramKind GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
            => Defines(reader, handle) with { Type = types.Of(MetadataTokens.GetToken(handle), !IsValueType(handle)) };

        private ProgramKind Defines(MetadataReader reader, TypeDefinitionHandle handle)
        {
            Defined.Add(handle);
            var type = reader.GetTypeDefinition(handle);
            if (!IsValueType(handle))
            {
                return (type.Attributes & TypeAttributes.Interface) != 0 || type.GetGenericParameters().Count > 0 ? ProgramKind.Object
                    : IsDelegate(handle) ? ProgramKind.Object with { Delegate = MetadataTokens.GetToken(handle) }
                    : ProgramKind.Of(MetadataTokens.GetToken(handle));
            }

            // An enum is the integer behind it: the type of its one instance field (ECMA-335 II.14.3).
            // The field is marked for the runtime (II.23.1.5); with any other flag the model does not know, nothing is known about the value.
            return BaseName(handle) == "System.Enum"
                ? MetadataFlags.UnknownOfType((int)type.Attributes) == 0 && type.GetFields().Select(reader.GetFieldDefinition).Where(f => MetadataFlags.IsInstanceField((int)f.Attributes)).ToList() is [var value]
                    && MetadataFlags.UnknownOfField((int)(value.Attributes & ~FieldAttributes.RTSpecialName)) == 0 ? value.DecodeSignature(this, []) : ProgramKind.Other
                : IsStruct(MetadataTokens.GetToken(handle)) ? ProgramKind.Of(MetadataTokens.GetToken(handle)) : ProgramKind.Other;
        }

        /// <summary>
        /// Whether the token names a struct of the assembly the model describes (ADR-23): no enum, without type parameters, with a place of its own for every
        /// field, and without a static constructor that a use of it would run.
        /// </summary>
        public bool IsStruct(int token)
        {
            if (Tuples.ContainsKey(token))
            {
                return true;
            }

            // Class 0 and the classes of Nullable are no rows of metadata.
            if (token >> 24 != (int)HandleKind.TypeDefinition || (token & 0xFFFFFF) == 0)
            {
                return false;
            }

            var handle = (TypeDefinitionHandle)MetadataTokens.EntityHandle(token);
            var type = md.GetTypeDefinition(handle);
            return BaseName(handle) == "System.ValueType" && type.GetGenericParameters().Count == 0 && MetadataFlags.HasPlainLayout((int)type.Attributes)
                && !type.GetMethods().Any(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, ".cctor"));
        }

        /// <summary>Whether it is one of the values that are references in the model. No array and no list it describes has one as an entry.</summary>
        public bool IsNullableOrStruct(ProgramKind kind) => ProgramOptional.IsClass(kind.Class) || IsStruct(kind.Class);

        public ProgramKind GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var name = Exact(handle);
            var kind = References(handle, rawTypeKind) with { Type = types.Of(name, rawTypeKind == (byte)SignatureTypeKind.Class) };
            if (ProgramQuestions.Types.Contains(name))
            {
                asked[kind.Type] = name;
            }

            return kind;
        }

        /// <summary>The name of a type of .NET, and that of another one with the assembly: two of them can have types of the same name.</summary>
        private string Exact(TypeReferenceHandle handle) => md.GetTypeReference(handle).ResolutionScope is var scope && scope.Kind == HandleKind.TypeReference
            ? Exact((TypeReferenceHandle)scope) + "/" + md.GetString(md.GetTypeReference(handle).Name)
            : IsCollections(handle) ? NameOf(handle) : MetadataTokens.GetToken(scope).ToString("X8", CultureInfo.InvariantCulture) + " " + NameOf(handle);

        private ProgramKind References(TypeReferenceHandle handle, byte rawTypeKind)
        {
            if (rawTypeKind == (byte)SignatureTypeKind.Class)
            {
                var type = NameOf(handle);
                var isList = (type == ProgramTypes.List || IsReadOnlyList(type)) && IsCollections(handle);
                NamesOther |= !isList;
                return isList && !(IsReadOnlyList(type) && HasReadOnlyLists) ? OpenList : !IsCore(handle) ? ProgramKind.Object : ProgramKind.Object with
                {
                    Delegate = type == "System.Action" ? Function([], null) : type.StartsWith("System.Action`", StringComparison.Ordinal) ? OpenAction : type.StartsWith("System.Func`", StringComparison.Ordinal) ? OpenFunc : 0,
                };
            }

            var name = NameOf(handle);
            if (name == "System.Nullable`1" && IsCollections(handle))
            {
                return OpenNullable;
            }

            NamesOther = true;
            if (IsBigInteger(handle))
            {
                return new ProgramKind(ProgramShape.BigInteger);
            }

            if (IsDecimal(handle))
            {
                return new ProgramKind(ProgramShape.Decimal);
            }

            if (IsBuilder(handle))
            {
                return Handler;
            }

            if (IsCore(handle) && ProgramTuple.Open(name) is { } open)
            {
                return open;
            }

            if (!foreign.TryGetValue(name, out var kind))
            {
                return ProgramKind.Other;
            }

            used.Add(name);
            return kind;
        }

        public ProgramKind GetTypeFromSpecification(MetadataReader reader, ImmutableArray<ProgramKind> genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        /// <summary>
        /// An array the model describes. Its entries have one type, from whatever place it is seen: an array of a class that can have
        /// derived ones may be an array of such a class (ECMA-335 I.8.7.1), so only a sealed class counts. Any other array is an object nothing is known about.
        /// </summary>
        /// <remarks>
        /// An array of a signed type of 8 or 16 bits is such an object as well: <c>sbyte[]</c> may be a <c>byte[]</c>, whose entries are other numbers. For 32 and 64 bits the
        /// model has the bits of an entry only (<see cref="ProgramKind.ToEntry"/>).
        /// </remarks>
        public ProgramKind GetSZArrayType(ProgramKind elementType)
            => (elementType.Shape is ProgramShape.Bool or ProgramShape.Byte or ProgramShape.UInt16 or ProgramShape.UInt32 or ProgramShape.UInt64
                || elementType == ProgramKind.Of(ProgramStrings.Class) || IsEntry(elementType) ? ProgramKind.ArrayOf(elementType.ToEntry()) : ProgramKind.Object) with
            { Type = types.ArrayOf(elementType.Type) };

        /// <summary>The kind of a type <c>newarr</c> or <c>initobj</c> names. In a signature a primitive type has a code of its own, here it is a type of the core library.
        /// Any other type of another assembly has none: whether the runtime finds it, and gives access to it, is not known here. <c>TryParse</c> alone
        /// also takes a number, blanks and a list, and so <c>8</c> for <c>Int32</c>.</summary>
        public ProgramKind Named(EntityHandle type) => type.Kind switch
        {
            HandleKind.TypeDefinition => GetTypeFromDefinition(md, (TypeDefinitionHandle)type, 0),
            HandleKind.TypeReference when IsCore(type) && NameOf((TypeReferenceHandle)type) is var name && name.StartsWith("System.", StringComparison.Ordinal)
                && Enum.TryParse<PrimitiveTypeCode>(name["System.".Length..], out var code) && name == "System." + code => GetPrimitiveType(code) is var kind && code == PrimitiveTypeCode.String ? ProgramKind.Of(ProgramStrings.Class) with { Type = kind.Type } : kind,
            _ => ProgramKind.Other,
        };

        /// <summary>The kind of the type an <c>initobj</c> names, as a signature gives it for a variable. Two types with one kind are equally long, except for the types the model does not describe.</summary>
        public ProgramKind Cleared(EntityHandle type) => type.Kind == HandleKind.TypeSpecification ? GetTypeFromSpecification(md, [], (TypeSpecificationHandle)type, 0)
            : Named(type) is var kind && kind == ProgramKind.Other && type.Kind == HandleKind.TypeReference ? GetTypeFromReference(md, (TypeReferenceHandle)type, 0) : kind;

        /// <summary>Whether it is an object of a class of the assembly or a string, and no value.</summary>
        public bool IsObject(ProgramKind type) => type is { Shape: ProgramShape.Reference, Class: not 0 } && !ProgramOptional.IsClass(type.Class) && !IsStruct(type.Class);

        /// <summary>The type an instruction names, for a message.</summary>
        public string Describe(EntityHandle type) => type.Kind == HandleKind.TypeDefinition ? NameOf((TypeDefinitionHandle)type) : type.Kind == HandleKind.TypeReference ? NameOf((TypeReferenceHandle)type) : "arrays or generic types";

        /// <summary>A list the model describes. Nothing converts a list to one of entries of another type, except to one of objects, which is not described; so strings need no shape of their own here as in an array.</summary>
        public ProgramKind ListOf(ProgramKind elementType) => IsEntry(elementType) || elementType == ProgramKind.Of(ProgramStrings.Class) || Tuples.ContainsKey(elementType.Class) ? ProgramKind.ListOf(elementType) : ProgramKind.Object;

        private bool IsEntry(ProgramKind type) => type.Shape is ProgramShape.Int32 or ProgramShape.Int64
            || (type is { Shape: ProgramShape.Reference, Class: not 0 and not ProgramStrings.Class } && !ProgramOptional.IsClass(type.Class) && !IsStruct(type.Class)
                && (md.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(type.Class)).Attributes & TypeAttributes.Sealed) != 0);

        public ProgramKind GetArrayType(ProgramKind elementType, ArrayShape shape)
            => ProgramKind.Object with { Type = types.Of($"[{shape.Rank.ToString(CultureInfo.InvariantCulture)}]", elementType.Type) };

        /// <summary>An address is outside the model, whatever it points to.</summary>
        [Verify]
        public ProgramKind GetByReferenceType(ProgramKind elementType)
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return ProgramKind.Other;
        }

        /// <summary>A pointer is outside the model, whatever it points to.</summary>
        [Verify]
        public ProgramKind GetPointerType(ProgramKind elementType)
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return ProgramKind.Other;
        }

        /// <summary>A pinned variable is outside the model, whatever it holds.</summary>
        [Verify]
        public ProgramKind GetPinnedType(ProgramKind elementType)
        {
            Spec.Ensures((ProgramKind r) => r.Shape == ProgramShape.Other && r.Class == 0 && r.Entries == ProgramShape.Bool && r.Delegate == 0 && r.Type == 0);

            return ProgramKind.Other;
        }
        public ProgramKind GetFunctionPointerType(MethodSignature<ProgramKind> signature) => ProgramKind.Other;
        public ProgramKind GetGenericMethodParameter(ImmutableArray<ProgramKind> genericContext, int index) => ProgramKind.Other;
        public ProgramKind GetGenericTypeParameter(ImmutableArray<ProgramKind> genericContext, int index) => index < genericContext.Length ? genericContext[index] : ProgramKind.Other;

        // A generic class of the assembly has no token of its own here, so its objects are of an unknown class.
        /// <summary>The sets and dictionaries that a signature names, by the number of the type (ADR-62).</summary>
        public Dictionary<int, string> Keyed { get; } = [];

        private readonly Dictionary<int, string> asked = [];

        public ProgramKind GetGenericInstantiation(ProgramKind genericType, ImmutableArray<ProgramKind> typeArguments)
        {
            var kind = Generic(genericType, typeArguments);
            if (kind.Type != 0 && asked.TryGetValue(genericType.Type, out var keyed) && ProgramQuestions.IsKey(typeArguments[0]) && !IsNullableOrStruct(typeArguments[0]))
            {
                Keyed[kind.Type] = ProgramQuestions.Name(keyed, typeArguments);
            }

            return kind;
        }

        private ProgramKind Generic(ProgramKind genericType, ImmutableArray<ProgramKind> typeArguments)
            => (genericType.Delegate == OpenAction ? ProgramKind.Object with { Delegate = Function(typeArguments, null) }
                : genericType.Delegate == OpenFunc && typeArguments.Length > 0 ? ProgramKind.Object with { Delegate = Function(typeArguments[..^1], typeArguments[^1]) }
                : genericType == OpenList ? ListOf(typeArguments[0]) : genericType == OpenNullable ? Optional(typeArguments[0]) ?? ProgramKind.Other : ProgramTuple.IsOpen(genericType, typeArguments.Length) ? TupleOf(genericType.Type, typeArguments) : genericType.Shape == ProgramShape.Reference ? ProgramKind.Object : ProgramKind.Other)
                with
            { Type = types.Of(genericType.Type, typeArguments.Select(a => a.Type)) };

        /// <summary>The tuples that a signature names (ADR-78).</summary>
        public Dictionary<int, ProgramTuple> Tuples { get; } = [];

        /// <summary>A tuple whose parts the model all describes. Two with the same types are one type, whatever their parts are called.</summary>
        private ProgramKind TupleOf(int generic, ImmutableArray<ProgramKind> parts)
        {
            if (types.Of(generic, parts.Select(p => p.Type)) is not (> 0 and var type) || parts.Any(p => p.Shape is ProgramShape.Other or ProgramShape.Builder))
            {
                return ProgramKind.Other;
            }

            var token = ProgramTuple.Class(type);
            Tuples.TryAdd(token, new ProgramTuple(token, types.NameOf(type, t => NameOf((TypeDefinitionHandle)MetadataTokens.EntityHandle(t))), parts));
            return ProgramKind.Of(token);
        }

        // The marker of an init accessor stands on its result; the calling code is the same.
        [Verify]
        public ProgramKind GetModifiedType(ProgramKind modifier, ProgramKind unmodifiedType, bool isRequired)
        {
            Spec.Ensures((ProgramKind r) => r.Shape == unmodifiedType.Shape && r.Class == unmodifiedType.Class && r.Entries == unmodifiedType.Entries);
            Spec.Ensures((ProgramKind r) => r.Delegate == unmodifiedType.Delegate && r.Type == unmodifiedType.Type);

            return unmodifiedType;
        }

        public bool IsValueType(TypeDefinitionHandle handle) => BaseName(handle) is "System.ValueType" or "System.Enum";

        public bool IsEnum(TypeDefinitionHandle handle) => BaseName(handle) == "System.Enum";

        public bool IsDelegate(TypeDefinitionHandle handle) => BaseName(handle) == "System.MulticastDelegate";

        /// <summary>
        /// The base if another assembly declares it. Three bases of .NET decide what the type itself is. One that only has the name is refused and does not
        /// count as an ordinary base: which type the runtime takes for it is not known here, and the type is a struct, an enum or a delegate or it is none.
        /// </summary>
        private string? BaseName(TypeDefinitionHandle handle)
        {
            if (md.GetTypeDefinition(handle).BaseType is not { Kind: HandleKind.TypeReference } parent)
            {
                return null;
            }

            var name = NameOf((TypeReferenceHandle)parent);
            return name is not ("System.ValueType" or "System.Enum" or "System.MulticastDelegate") || IsCore(parent) ? name
                : throw new Refused($"{NameOf(handle)} derives from {name}, which is not that of the core library; that is outside the profile.");
        }

        public string NameOf(TypeDefinitionHandle handle) => AssemblyImage.NameOf(md, handle);

        /// <summary>
        /// The runtime looks for the namespace and the name one by one, and so <c>Runtime.X</c> in <c>System</c> is not <c>X</c> in <c>System.Runtime</c>. No compiler writes a dot or a slash into a name;
        /// here it gets a mark, so that such a name is that of no type the extractor knows.
        /// </summary>
        private string NameOf(TypeReferenceHandle handle)
        {
            var type = md.GetTypeReference(handle);
            var name = md.GetString(type.Name).Replace(".", "\\.", StringComparison.Ordinal).Replace("/", "\\/", StringComparison.Ordinal);
            return type.ResolutionScope.Kind == HandleKind.TypeReference ? NameOf((TypeReferenceHandle)type.ResolutionScope) + "/" + name : Qualified(md.GetString(type.Namespace), name);
        }

        [Verify]
        private static string Qualified(string space, string name)
        {
            Spec.Requires(space != null);
            Spec.Ensures((string r) => space == "" ? r == name : r == space + "." + name);

            return space.Length == 0 ? name : space + "." + name;
        }

        /// <summary>The name of the type a member belongs to and, for a generic one, its type arguments.</summary>
        public (string Name, ImmutableArray<ProgramKind> Arguments) Parent(EntityHandle parent)
        {
            switch (parent.Kind)
            {
                case HandleKind.TypeReference:
                    return (NameOf((TypeReferenceHandle)parent), []);
                case HandleKind.TypeSpecification:
                    var arguments = md.GetTypeSpecification((TypeSpecificationHandle)parent).DecodeSignature(new ArgumentProvider(this), []).Arguments;
                    return Generic(parent) is { } generic ? (NameOf(generic), arguments) : (md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature).ReadSignatureTypeCode() == SignatureTypeCode.Array ? "an array with several dimensions" : "a generic type of the assembly", arguments);
                default:
                    return ("a type of the assembly", []);
            }
        }

        /// <summary>The generic type of another assembly behind a specification: ELEMENT_TYPE_GENERICINST, the kind, the type (ECMA-335 II.23.2.12).</summary>
        private TypeReferenceHandle? Generic(EntityHandle parent)
        {
            var blob = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
            return blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance && (SignatureTypeKind)blob.ReadByte() is SignatureTypeKind.Class or SignatureTypeKind.ValueType
                && blob.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type ? (TypeReferenceHandle)type : null;
        }

        /// <summary>
        /// Whether the type comes from the core library. An assembly for the frameworks of <see cref="RuntimeScope"/> refers to it through these two names;
        /// <c>mscorlib</c> and <c>netstandard</c> are for older ones.
        /// </summary>
        public bool IsCore(EntityHandle parent) => RuntimeScope(parent) is "System.Runtime" or "System.Private.CoreLib";

        /// <summary>The same for the collections, to which an assembly mostly refers through another name.</summary>
        public bool IsCollections(EntityHandle parent) => RuntimeScope(parent) is "System.Private.CoreLib" or "System.Runtime" or "System.Collections";

        /// <summary>The same for <c>Monitor</c>.</summary>
        public bool IsThreading(EntityHandle parent) => RuntimeScope(parent) is "System.Private.CoreLib" or "System.Runtime" or "System.Threading";

        public bool IsLinq(EntityHandle parent) => RuntimeScope(parent) == "System.Linq";

        /// <summary>Whether the type comes from an assembly of .NET, by its name and the keys Microsoft signs these assemblies with.</summary>
        public bool IsOfFramework(TypeReferenceHandle type)
        {
            var scope = md.GetTypeReference(type).ResolutionScope;
            if (scope.Kind == HandleKind.TypeReference)
            {
                return IsOfFramework((TypeReferenceHandle)scope);
            }

            if (scope.Kind != HandleKind.AssemblyReference)
            {
                return false;
            }

            var reference = md.GetAssemblyReference((AssemblyReferenceHandle)scope);
            var name = md.GetString(reference.Name);
            return (name is "System" or "mscorlib" or "netstandard" or "Microsoft.CSharp" || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal))
                && Convert.ToHexString(md.GetBlobBytes(reference.PublicKeyOrToken)) is "B03F5F7F11D50A3A" or "7CEC85D7BEA7798E" or "CC7B13FFCD2DDD51" or "B77A5C561934E089";
        }

        /// <summary>Whether the token names the <c>BigInteger</c> of .NET.</summary>
        public bool IsBigInteger(EntityHandle type) => type.Kind == HandleKind.TypeReference && RuntimeScope(type) == "System.Runtime.Numerics" && NameOf((TypeReferenceHandle)type) == ProgramBigInteger.Name;

        /// <summary>Whether the token names the <c>decimal</c> of .NET.</summary>
        public bool IsDecimal(EntityHandle type) => type.Kind == HandleKind.TypeReference && IsCore(type) && NameOf((TypeReferenceHandle)type) == ProgramDecimal.Name;

        /// <summary>Whether the token names the builder of interpolated texts of .NET.</summary>
        public bool IsBuilder(EntityHandle type) => type.Kind == HandleKind.TypeReference && IsCore(type) && NameOf((TypeReferenceHandle)type) == ProgramBuilder.Name;

        /// <summary>
        /// The assembly of .NET the reference names. The name alone says nothing: any library can have it, and the runtime loads the one with the version and the
        /// key of the reference. That the assembly it then loads is the one of .NET stays an assumption (A13); a key in a reference is no signature check.
        /// </summary>
        private string? RuntimeScope(EntityHandle parent)
        {
            var type = parent.Kind == HandleKind.TypeSpecification ? Generic(parent) : parent.Kind == HandleKind.TypeReference ? (TypeReferenceHandle)parent : null;
            if (type is null || md.GetTypeReference(type.Value).ResolutionScope is not { Kind: HandleKind.AssemblyReference } scope)
            {
                return null;
            }

            var reference = md.GetAssemblyReference((AssemblyReferenceHandle)scope);
            var name = md.GetString(reference.Name);
            var token = name == "System.Private.CoreLib" ? "7CEC85D7BEA7798E" : "B03F5F7F11D50A3A";
            return reference.Version is { Major: 10 or 11, Minor: 0, Build: 0, Revision: 0 } && reference.Culture.IsNil
                && reference.Flags == 0 && Convert.ToHexString(md.GetBlobBytes(reference.PublicKeyOrToken)) == token ? name : null;
        }

        /// <summary>A type together with the type arguments it was written with.</summary>
        private readonly record struct Applied(ProgramKind Kind, ImmutableArray<ProgramKind> Arguments);

        /// <summary>Keeps the type arguments of a generic type, which <see cref="ProgramKind"/> does not.</summary>
        private sealed class ArgumentProvider(KindProvider kinds) : ISignatureTypeProvider<Applied, ImmutableArray<ProgramKind>>
        {
            private static Applied Plain(ProgramKind kind) => new(kind, []);
            public Applied GetPrimitiveType(PrimitiveTypeCode typeCode) => Plain(kinds.GetPrimitiveType(typeCode));
            public Applied GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Plain(kinds.GetTypeFromDefinition(reader, handle, rawTypeKind));
            public Applied GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Plain(kinds.GetTypeFromReference(reader, handle, rawTypeKind));
            public Applied GetGenericInstantiation(Applied genericType, ImmutableArray<Applied> typeArguments)
                => new(kinds.GetGenericInstantiation(genericType.Kind, [.. typeArguments.Select(a => a.Kind)]), [.. typeArguments.Select(a => a.Kind)]);
            public Applied GetTypeFromSpecification(MetadataReader reader, ImmutableArray<ProgramKind> genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
                => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
            public Applied GetSZArrayType(Applied elementType) => Plain(ProgramKind.Object with { Type = kinds.GetSZArrayType(elementType.Kind).Type });
            public Applied GetArrayType(Applied elementType, ArrayShape shape) => Plain(kinds.GetArrayType(elementType.Kind, shape));
            public Applied GetByReferenceType(Applied elementType) => Plain(ProgramKind.Other);
            public Applied GetPointerType(Applied elementType) => Plain(ProgramKind.Other);
            public Applied GetPinnedType(Applied elementType) => Plain(ProgramKind.Other);
            public Applied GetFunctionPointerType(MethodSignature<Applied> signature) => Plain(ProgramKind.Other);
            public Applied GetGenericMethodParameter(ImmutableArray<ProgramKind> genericContext, int index) => Plain(ProgramKind.Other);
            public Applied GetGenericTypeParameter(ImmutableArray<ProgramKind> genericContext, int index) => Plain(ProgramKind.Other);
            public Applied GetModifiedType(Applied modifier, Applied unmodifiedType, bool isRequired) => unmodifiedType;
        }
    }
}
