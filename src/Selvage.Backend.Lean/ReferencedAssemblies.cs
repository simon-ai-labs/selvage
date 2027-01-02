using System.Runtime.InteropServices;

namespace Selvage.Backend.Lean;

/// <summary>
/// What the assemblies a DLL refers to really declare. The runtime looks for a type by its name and for a member by its name and whole signature when it compiles a method that names it, also where the code never comes to it,
/// and throws if there is none. The files are those the runtime would take: that of .NET from the shared framework this tool runs on, any other one from the directory of the DLL. They are read as data and never loaded.
/// </summary>
/// <remarks>
/// If both have a file of the name, it is not always known which one runs (see <see cref="Taken"/>). Then every question is asked twice, for either file, and both have to have what the DLL names.
/// </remarks>
/// <param name="image">The DLL.</param>
/// <param name="beside">The directory of the DLL; null if it has none.</param>
/// <param name="takesInstalled">Whether the installed file counts where it is not known which one runs, and not the one next to the DLL.</param>
internal sealed partial class ReferencedAssemblies(AssemblyImage image, string? beside, bool takesInstalled = false)
{
    /// <summary>More than any chain of forwarded types or base classes has.</summary>
    private const int MostSteps = 100;

    /// <summary>The namespace of the attributes the runtime reads.</summary>
    private const string Services = "System.Runtime.CompilerServices";

    /// <summary>The namespace of the attributes for native methods.</summary>
    private const string Native = "System.Runtime.InteropServices";

    /// <summary>What the files of .NET are called in a message.</summary>
    private const string OfNet = ".NET";

    private static readonly Lazy<Dictionary<string, Lazy<Module>>> Framework = new(() => Files(RuntimeEnvironment.GetRuntimeDirectory(), OfNet));

    /// <summary>What is installed with .NET but is no part of it, such as ASP.NET Core in the same version.</summary>
    private static readonly Lazy<Dictionary<string, Lazy<Module>>> Shared = new(() => Beside(new DirectoryInfo(RuntimeEnvironment.GetRuntimeDirectory())));

    /// <summary>The architecture of this process.</summary>
    private static readonly Machine Here = RuntimeInformation.ProcessArchitecture switch { Architecture.X64 => Machine.Amd64, Architecture.Arm64 => Machine.Arm64, _ => Machine.Unknown };

    /// <summary>A ReadyToRun file names its operating system in the same field, by turning round some bits of the architecture. The core library of .NET is one.</summary>
    private static readonly Lazy<int> SystemHere = new(() => (int)Framework.Value["System.Private.CoreLib"].Value.Pe!.PEHeaders.CoffHeader.Machine ^ (int)Here);

    private readonly MetadataReader md = image.Metadata;
    private readonly Module own = new(image.Metadata, "the assembly", pe: image.Pe);
    private readonly Dictionary<(TypeReferenceHandle, SignatureTypeKind, int), string?> types = [];
    private readonly Lazy<ReferencedAssemblies> withInstalled = new(() => new(image, beside, takesInstalled: true));

    /// <summary>What <see cref="EarlyImport"/> found for an assembly.</summary>
    private readonly Dictionary<Module, string?> earlyImports = [];

    /// <summary>The files next to the DLL.</summary>
    private Dictionary<string, Lazy<Module>>? neighbours;

    /// <summary>Whether a file was asked for of which it is not known whether it is the one that runs.</summary>
    private bool isContested;

    /// <summary>One assembly.</summary>
    /// <param name="md">Its metadata; null if there is none that can be read.</param>
    /// <param name="where">What it is called in a message.</param>
    /// <param name="problem">Why the runtime does not take it, as the end of a sentence.</param>
    /// <param name="pe">The image. The metadata lies in its memory, which goes with it.</param>
    /// <param name="file">Where it is; null for the DLL itself and where there is none.</param>
    private sealed class Module(MetadataReader? md, string where, string? problem = null, PEReader? pe = null, FileInfo? file = null)
    {
        private static int numbers;

        /// <summary>
        /// Tells it from every other assembly in a key. Its name cannot: it can hold any character, also those a key is put together with, so that two types would have one key.
        /// </summary>
        public int Number { get; } = Interlocked.Increment(ref numbers);

        public PEReader? Pe { get; } = pe;

        public FileInfo? File { get; } = file;

        private readonly Lazy<Dictionary<(string Space, string Name), EntityHandle>> types = new(() => Outer(md!));

        /// <summary>The notes for nested types, by the note for the type around them.</summary>
        private readonly Lazy<Dictionary<(ExportedTypeHandle Outer, string Name), ExportedTypeHandle>> inner = new(() => md!.ExportedTypes.Where(t => md.GetExportedType(t).Implementation.Kind == HandleKind.ExportedType)
            .DistinctBy(t => Nested(md, t)).ToDictionary(t => Nested(md, t)));

        private readonly Lazy<bool> initializer = new(() => md!.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1)).GetMethods().Any(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, ".cctor")));

        private readonly Lazy<bool> earlyImport = new(() => md!.MethodDefinitions.Select(md.GetMethodDefinition).Any(m => (m.Attributes & MethodAttributes.PinvokeImpl) != 0 && m.GetCustomAttributes().Any(a => IsWithoutTransition(md, a))));

        public MetadataReader Md { get; } = md!;

        public string Where { get; } = where;

        public string? Problem { get; } = problem;

        /// <summary>A file with the resources for a language has that as a part of its name; the runtime does not take it for the library.</summary>
        public string Name { get; } = md is { IsAssembly: true } && md.GetAssemblyDefinition() is var named ? md.GetString(named.Name) + (named.Culture.IsNil ? "" : ", Culture=" + md.GetString(named.Culture)) : "";

        /// <summary>If the file does not say it, the highest one, so that no other file counts in its place.</summary>
        public Version Version { get; } = md is { IsAssembly: true } ? md.GetAssemblyDefinition().Version : new Version(ushort.MaxValue, 0, 0, 0);

        /// <summary>Whether it has a module initializer: a static constructor of the first type, which is always the module itself (ECMA-335 II.22.37).</summary>
        public bool HasInitializer => initializer.Value;

        /// <summary>
        /// Whether it has a native method that the runtime looks for when it compiles a method that calls it, and not at the call (<c>PInvokeMethodDesc::TryGetResolvedPInvokeTarget</c>). If there is none, that method throws for every
        /// call. Such a one is called without telling the garbage collector.
        /// </summary>
        public bool HasEarlyImport => earlyImport.Value;

        /// <summary>The type that no other one is around, or the note that another assembly has it.</summary>
        public EntityHandle Find(string space, string name) => types.Value.GetValueOrDefault((space, name));

        /// <summary>Whether the assembly also has a note for each type nested in one that it says another assembly has. The runtime looks for the nested type there before it goes on.</summary>
        /// <param name="nested">The names of the types, each one nested in the one before it.</param>
        public bool Forwards(ExportedTypeHandle type, IEnumerable<string> nested)
        {
            var at = type;
            return nested.All(name => inner.Value.TryGetValue((at, name), out at));
        }

        /// <summary><c>SuppressGCTransition</c>, also as a calling convention: the second attribute holds the names of types as text.</summary>
        private static bool IsWithoutTransition(MetadataReader md, CustomAttributeHandle attribute) => CilExtractor.IsNamed(md, attribute, Native, "SuppressGCTransitionAttribute")
            || (CilExtractor.IsNamed(md, attribute, Native, "UnmanagedCallConvAttribute") && md.GetBlobBytes(md.GetCustomAttribute(attribute).Value).AsSpan().IndexOf("CallConvSuppressGCTransition"u8) >= 0);

        private static (ExportedTypeHandle Outer, string Name) Nested(MetadataReader md, ExportedTypeHandle handle)
            => md.GetExportedType(handle) is var type ? ((ExportedTypeHandle)type.Implementation, md.GetString(type.Name)) : default;

        private static Dictionary<(string Space, string Name), EntityHandle> Outer(MetadataReader md)
        {
            var found = new Dictionary<(string Space, string Name), EntityHandle>();
            foreach (var handle in md.ExportedTypes)
            {
                var type = md.GetExportedType(handle);
                if (type.IsForwarder && type.Implementation.Kind == HandleKind.AssemblyReference)
                {
                    found[(md.GetString(type.Namespace), md.GetString(type.Name))] = handle;
                }
            }

            foreach (var handle in md.TypeDefinitions)
            {
                var type = md.GetTypeDefinition(handle);
                if (type.GetDeclaringType().IsNil)
                {
                    found[(md.GetString(type.Namespace), md.GetString(type.Name))] = handle;
                }
            }

            return found;
        }
    }

    /// <summary>A type with the assembly that declares it, or why there is none.</summary>
    private readonly record struct Declared(Module Module, TypeDefinitionHandle Type, string? Problem)
    {
        public TypeDefinition Definition => Module.Md.GetTypeDefinition(Type);
    }

    /* Files */

    private static Dictionary<string, Lazy<Module>> Files(string directory, string? where, Func<PEReader, MetadataReader, string?>? problem = null)
    {
        var files = new Dictionary<string, Lazy<Module>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.dll"))
        {
            files[Path.GetFileNameWithoutExtension(file.Name)] = new(() => Open(file, where ?? file.Name, problem));
        }

        return files;
    }

    private static Dictionary<string, Lazy<Module>> Beside(DirectoryInfo framework)
        => framework is { Name: var version, Parent: { Name: "Microsoft.NETCore.App", Parent: { } shared } }
            ? shared.EnumerateDirectories().Where(d => d.Name != "Microsoft.NETCore.App").SelectMany(d => d.EnumerateDirectories(version)).SelectMany(d => Files(d.FullName, OfNet))
                .DistinctBy(f => f.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase)
            : [];

    /// <summary>The metadata stays in memory, the file does not stay open.</summary>
    private static Module Open(FileInfo file, string where, Func<PEReader, MetadataReader, string?>? problem)
    {
        try
        {
            var pe = new PEReader(file.OpenRead(), PEStreamOptions.PrefetchMetadata);
            var md = pe.HasMetadata ? AssemblyImage.Ask(() => pe.GetMetadataReader()) : null;
            return new(md, where, md is null ? "is no .NET assembly" : problem?.Invoke(pe, md), pe, file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return new(null, where, $"cannot be read: {e.Message}", file: file);
        }
    }

    /// <summary>
    /// Why no process loads the file that also loads the DLL. A DLL without an architecture of its own, as nearly all have none, runs in a process like this one. The runtime finds no file for another architecture, and it
    /// throws for a reference assembly, which has the members but no code.
    /// </summary>
    private string? Unloadable(PEReader file, MetadataReader library)
        => IsOutOfOrder(file) ? "has metadata that is not in order"
            : new MetadataLimits(library).Problem() is { } damaged ? $"is damaged: it has {damaged}"
            : HasAnUnreadableName(library) ? "has a name that is no valid text"
            : HasOneNameTwice(library) ? "has two types with one name"
            : library.IsAssembly && library.GetAssemblyDefinition().GetCustomAttributes().Any(a => CilExtractor.IsNamed(library, a, Services, "ReferenceAssemblyAttribute")) ? "is a reference assembly, which has no code"
            // A ReadyToRun file has its own flag in the place of that for pure IL.
            : (file.PEHeaders.CorHeader!.Flags & (CorFlags.ILOnly | CorFlags.ILLibrary)) == 0 ? "is no pure IL"
            : BuiltFor(file) is { } built && built != (BuiltFor(image.Pe) ?? Here) && (int)built != ((int)(BuiltFor(image.Pe) ?? Here) ^ SystemHere.Value) ? "is built for another platform"
            : null;

    /// <summary>The architecture a file is built for; null if it runs on every one. An <c>AnyCPU</c> file is marked like one for x86 and lacks a further flag, or has two of them.</summary>
    private static Machine? BuiltFor(PEReader file) => file.PEHeaders.CoffHeader.Machine is var built && built == Machine.I386
        && (file.PEHeaders.CorHeader!.Flags & (CorFlags.Requires32Bit | CorFlags.Prefers32Bit)) != CorFlags.Requires32Bit ? null : built;

    /// <summary>The assembly behind a reference. The runtime takes none with a lower version than the reference asks for.</summary>
    private Module Named(Module from, AssemblyReferenceHandle handle)
    {
        var reference = from.Md.GetAssemblyReference(handle);
        var name = from.Md.GetString(reference.Name);
        var found = Taken(name, reference.Version);
        return found is null ? new(null, name, $", but {name}.dll is neither next to the DLL nor part of .NET")
            : found.Problem is not null ? new(null, name, $", but {found.File!.Name} {found.Problem}")
            : !string.Equals(found.Name, name, StringComparison.OrdinalIgnoreCase) ? new(null, name, $", but {name}.dll is the assembly {found.Name}")
            : found.Version < reference.Version ? new(null, name, $", but {name} has the version {found.Version} in {found.Where} and not {reference.Version}")
            : found;
    }

    /// <summary>
    /// The file for a name. If .NET has one and the directory of the DLL, too, the runtime takes the latter only if it is higher and the application lists it with these versions in its <c>.deps.json</c> (sources of .NET 11.0.0,
    /// <c>deps_resolver.cpp</c>). ASP.NET Core and the like count only if the application asks for them. Neither is known here. A library can name the DLL itself; that is the one that is looked at, and not a file next to it.
    /// </summary>
    private Module? Taken(string name, Version asked)
    {
        neighbours ??= beside is null ? [] : Files(beside, null, Unloadable);
        var ofNet = Framework.Value.GetValueOrDefault(name)?.Value;
        var installed = ofNet ?? Shared.Value.GetValueOrDefault(name)?.Value;
        var isOwn = string.Equals(own.Name, name, StringComparison.OrdinalIgnoreCase);
        var other = isOwn ? own : neighbours.GetValueOrDefault(name)?.Value;
        if (installed is null || other is null || (ofNet is not null && !isOwn && !IsHigher(other, ofNet)))
        {
            return installed ?? other;
        }

        isContested = true;
        return takesInstalled && installed.Version >= asked ? installed : other;
    }

    /// <summary>
    /// The file with a native method that the runtime looks for early, if the assembly has one or a library that it leads to; null if there is none. The runtime can take the code of a short method into the one that calls it, through any
    /// number of libraries, and then looks for that native method already when it compiles the first one. Those of .NET itself are there.
    /// </summary>
    private string? EarlyImport(Module from)
    {
        if (!earlyImports.TryGetValue(from, out var known))
        {
            var (open, seen) = (new Queue<Module>([from]), new HashSet<Module>());
            while (known is null && open.TryDequeue(out var at))
            {
                // One that is not there is never compiled.
                if (at.Problem is null && at.Where != OfNet && seen.Add(at))
                {
                    known = at.HasEarlyImport ? at.Where : null;
                    at.Md.AssemblyReferences.Select(r => Named(at, r)).ToList().ForEach(open.Enqueue);
                }
            }

            earlyImports[from] = known;
        }

        return known;
    }

    /// <summary>The same for the DLL itself.</summary>
    public string? EarlyImport() => Ask(r => r.EarlyImport(r.own));

    /// <summary>First the version of the assembly counts, then that of the file.</summary>
    private static bool IsHigher(Module file, Module than) => file.Version != than.Version ? file.Version > than.Version : FileVersion(file) > FileVersion(than);

    private static Version FileVersion(Module module)
    {
        var file = FileVersionInfo.GetVersionInfo(module.File!.FullName);
        return new(file.FileMajorPart, file.FileMinorPart, file.FileBuildPart, file.FilePrivatePart);
    }

    /// <summary>The answer to a question that says what speaks against the DLL; null if nothing does, whichever file runs.</summary>
    private string? Ask(Func<ReferencedAssemblies, string?> question) => question(this) ?? (isContested ? question(withInstalled.Value) : null);

    /* Types */

    /// <summary>
    /// Why the runtime does not take the type a reference names, as the end of a sentence; null if it does. Whoever reads the reference may use the type if it is public, or if its assembly names the DLL as a friend. A nested
    /// type that is protected counts as closed, although a derived class could use it.
    /// </summary>
    /// <param name="kind">What a signature says the type is.</param>
    /// <param name="arguments">With how many type arguments it stands there.</param>
    public string? Lacks(TypeReferenceHandle type, SignatureTypeKind kind, int arguments)
        => types.TryGetValue((type, kind, arguments), out var known) ? known : types[(type, kind, arguments)] = Ask(r => r.Lacks(r.Resolve(r.own, type), kind, arguments));

    /// <summary>Why a class of the DLL cannot derive from the type, or not implement it as an interface; null if nothing speaks against it, or if there is no such type.</summary>
    public string? LacksAsParent(TypeReferenceHandle type, bool isInterface)
        => Ask(r => r.Resolve(r.own, type) is { Problem: null } found && (found.Definition.Attributes & (TypeAttributes.Interface | TypeAttributes.Sealed)) != (isInterface ? TypeAttributes.Interface : 0)
            ? $", which is {(isInterface ? "no interface" : "sealed or an interface")} in {found.Module.Where}" : null);

    /// <summary>That the type is a ref struct, as the end of a sentence; null if it is none.</summary>
    public string? RefStruct(TypeReferenceHandle type)
        => Ask(r => r.Resolve(r.own, type) is { Problem: null } found && CilExtractor.HasAttribute(found.Module.Md, found.Definition.GetCustomAttributes(), Services, "IsByRefLikeAttribute") ? $", which is a ref struct in {found.Module.Where}" : null);

    /// <summary>Whether a ref struct can be this type argument of the type.</summary>
    public bool TakesRefStructs(TypeReferenceHandle type, int argument)
        => Ask(r => r.Resolve(r.own, type) is { Problem: null } found && found.Definition.GetGenericParameters() is var parameters && argument < parameters.Count
            && (found.Module.Md.GetGenericParameter(parameters[argument]).Attributes & GenericParameterAttributes.AllowByRefLike) != 0 ? null : ", which takes no ref struct") is null;

    private string? Lacks(Declared type, SignatureTypeKind kind, int arguments)
    {
        if (type.Problem is not null)
        {
            return type.Problem;
        }

        if (!IsVisible(type, own))
        {
            return $", to which {type.Module.Where} gives no access";
        }

        if (kind != SignatureTypeKind.Unknown && IsValue(type) != (kind == SignatureTypeKind.ValueType))
        {
            return $", which is {(IsValue(type) ? "a struct" : "no struct")} in {type.Module.Where}";
        }

        return type.Definition.GetGenericParameters().Count == arguments ? null : $", which has another number of type parameters in {type.Module.Where}";
    }

    private Declared Resolve(Module from, TypeReferenceHandle handle)
    {
        var reference = from.Md.GetTypeReference(handle);
        // The names of the types it is nested in and its own, but for that of the outermost one.
        var nested = new Stack<string>();
        while (reference.ResolutionScope.Kind == HandleKind.TypeReference && nested.Count < MostSteps)
        {
            nested.Push(from.Md.GetString(reference.Name));
            reference = from.Md.GetTypeReference((TypeReferenceHandle)reference.ResolutionScope);
        }

        if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference)
        {
            return new(from, default, ", which is in no other assembly");
        }

        var (space, name) = (from.Md.GetString(reference.Namespace), from.Md.GetString(reference.Name));
        var at = Named(from, (AssemblyReferenceHandle)reference.ResolutionScope);
        for (var steps = 0; at.Problem is null && steps < MostSteps; steps++)
        {
            var found = at.Find(space, name);
            if (found.Kind != HandleKind.ExportedType)
            {
                return Inner(at, found, nested);
            }

            var forwarded = (ExportedTypeHandle)found;
            if (!at.Forwards(forwarded, nested))
            {
                return Missing(at);
            }

            // The library, or the facade of .NET, says that another assembly has the type now.
            at = Named(at, (AssemblyReferenceHandle)at.Md.GetExportedType(forwarded).Implementation);
        }

        return new(at, default, at.Problem ?? ", which is forwarded without an end");
    }

    /// <summary>The type nested in one that the assembly declares, by the names from outside to inside.</summary>
    private static Declared Inner(Module module, EntityHandle outer, IEnumerable<string> nested)
    {
        var type = outer.IsNil ? default : (TypeDefinitionHandle)outer;
        foreach (var name in nested)
        {
            type = type.IsNil ? type : module.Md.GetTypeDefinition(type).GetNestedTypes().FirstOrDefault(n => module.Md.StringComparer.Equals(module.Md.GetTypeDefinition(n).Name, name));
        }

        return type.IsNil ? Missing(module) : new(module, type, null);
    }

    private static Declared Missing(Module module) => new(module, default, $", which {module.Where} does not have");

    private static bool IsValue(Declared type)
    {
        var (reader, parent) = (type.Module.Md, type.Definition.BaseType);
        var (space, name) = parent.IsNil ? default : parent.Kind switch
        {
            HandleKind.TypeDefinition when reader.GetTypeDefinition((TypeDefinitionHandle)parent) is var definition => (definition.Namespace, definition.Name),
            HandleKind.TypeReference when reader.GetTypeReference((TypeReferenceHandle)parent) is var reference => (reference.Namespace, reference.Name),
            _ => default,
        };
        // Enum itself derives from ValueType and is a class.
        return reader.StringComparer.Equals(space, "System") && (reader.StringComparer.Equals(name, "Enum") || (reader.StringComparer.Equals(name, "ValueType") && !reader.StringComparer.Equals(type.Definition.Name, "Enum")));
    }

    /// <param name="from">The assembly that names the type.</param>
    /// <param name="isUnder">Whether the type that names it derives from another one, so that it can use what is protected there; null if that is not known.</param>
    private static bool IsVisible(Declared type, Module from, Func<Declared, bool>? isUnder = null)
    {
        for (var at = type.Definition; ; at = type.Module.Md.GetTypeDefinition(at.GetDeclaringType()))
        {
            var visibility = at.Attributes & TypeAttributes.VisibilityMask;
            if (visibility is not (TypeAttributes.Public or TypeAttributes.NestedPublic)
                && !(visibility is TypeAttributes.NotPublic or TypeAttributes.NestedAssembly or TypeAttributes.NestedFamORAssem && IsFriend(type.Module, from))
                && !((visibility is TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem || (visibility == TypeAttributes.NestedFamANDAssem && IsFriend(type.Module, from))) && isUnder?.Invoke(type with { Type = at.GetDeclaringType() }) == true))
            {
                return false;
            }

            if (at.GetDeclaringType().IsNil)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Whether the assembly lets another one use its internals: <c>InternalsVisibleTo</c> with the name of that one and, if there is one, its key. The runtime reads quotes, backslashes and the like in such a name in a way of
    /// its own, so one with other characters than those of an ordinary name counts as no friend.
    /// </summary>
    private static bool IsFriend(Module module, Module from)
    {
        foreach (var attribute in module.Md.GetAssemblyDefinition().GetCustomAttributes().Where(a => CilExtractor.IsNamed(module.Md, a, Services, "InternalsVisibleToAttribute")))
        {
            var value = module.Md.GetBlobReader(module.Md.GetCustomAttribute(attribute).Value);
            var friend = value.Length > 2 && value.ReadUInt16() == 1 ? value.ReadSerializedString()?.Split(',', StringSplitOptions.TrimEntries) ?? [] : [];
            if (friend.Length > 0 && friend[0].All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_') && string.Equals(friend[0], from.Name, StringComparison.OrdinalIgnoreCase)
                && friend.Skip(1).All(p => p.Equals("PublicKey=" + Convert.ToHexString(from.Md.GetBlobBytes(from.Md.GetAssemblyDefinition().PublicKey)), StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /* Members */

    /// <summary>
    /// Why the runtime does not find the method a reference names, as the end of a sentence; null if it does. It looks in the type and, but for a constructor, in its base classes. A protected method passes: the runtime
    /// asks only at the call itself whether the calling class derives from the other one, and the model has no next step there.
    /// </summary>
    /// <param name="op">The instruction with the reference; null for a row that ties a method of the DLL to the one named, which has to be one that can be overridden.</param>
    /// <param name="isDescribed">Whether the model describes the constructor of this struct also for a new value on the stack: the builder of interpolated texts (ADR-40), decimal (ADR-48) and a tuple (ADR-78).</param>
    public string? Lacks(MemberReferenceHandle handle, ProgramOp? op, bool isDescribed = false) => Ask(r => r.Member(handle, op, isDescribed));

    private string? Member(MemberReferenceHandle handle, ProgramOp? op, bool isDescribed)
    {
        var member = md.GetMemberReference(handle);
        var name = md.GetString(member.Name);
        var texts = new SignatureTexts(this, own);
        var blob = md.GetBlobReader(member.Signature);
        var signature = new SignatureDecoder<string, ImmutableArray<string>>(texts, md, []).DecodeMethodSignature(ref blob);
        // No signature has anything behind its last parameter.
        var wanted = SignatureTexts.Of(signature) + (blob.RemainingBytes == 0 ? "" : "?");
        if (op == ProgramOp.Newobj ? name != ".ctor" : op == ProgramOp.Callvirt && !signature.Header.IsInstance)
        {
            return op == ProgramOp.Newobj ? ", which is no constructor" : ", which is static";
        }

        if (texts.Problem is { } unknown)
        {
            return unknown;
        }

        if (member.Parent.Kind == HandleKind.TypeSpecification && md.GetTypeSpecification((TypeSpecificationHandle)member.Parent) is var parent && md.GetBlobReader(parent.Signature).ReadSignatureTypeCode() == SignatureTypeCode.Array)
        {
            return OfArray(parent.DecodeSignature(texts, []), name).Contains(wanted) ? texts.Problem : " with parameters or a result that such an array does not have there";
        }

        var first = Owner(own, member.Parent);
        // Nothing but a signature says that a type is a struct, and here is none. The model takes the new value, or the one that is called on, for an object. Nullable is described; its parent has a signature.
        if (first.Problem is null && op is ProgramOp.Newobj or ProgramOp.Callvirt && !(isDescribed && op == ProgramOp.Newobj) && IsValue(first) && !(member.Parent.Kind == HandleKind.TypeSpecification && first.Module.Md.StringComparer.Equals(first.Definition.Name, "Nullable`1") && first.Module.Md.StringComparer.Equals(first.Definition.Namespace, "System")))
        {
            return $", but its type is a struct in {first.Module.Where}";
        }

        return first.Problem ?? (op == ProgramOp.Newobj && (first.Definition.Attributes & TypeAttributes.Abstract) != 0 ? $", an abstract class in {first.Module.Where}" : Search(first, name, wanted, op));
    }

    private string? Search(Declared first, string name, string wanted, ProgramOp? op)
    {
        var (at, arguments, isNamed) = (first, ImmutableArray<string>.Empty, false);
        for (var steps = 0; at.Problem is null && steps < MostSteps; steps++)
        {
            var reader = at.Module.Md;
            var texts = new SignatureTexts(this, at.Module);
            foreach (var method in at.Definition.GetMethods().Select(reader.GetMethodDefinition).Where(m => reader.StringComparer.Equals(m.Name, name)))
            {
                isNamed = true;
                var signature = method.DecodeSignature(texts, arguments);
                if (SignatureTexts.Of(signature) == wanted)
                {
                    return !IsOpen(at.Module, method.Attributes & MethodAttributes.MemberAccessMask) ? $", to which {at.Module.Where} gives no access"
                        : op == ProgramOp.Call && (method.Attributes & MethodAttributes.Abstract) != 0 ? $", which is abstract in {at.Module.Where}"
                        : op is null && (method.Attributes & (MethodAttributes.Virtual | MethodAttributes.Final)) != MethodAttributes.Virtual ? $", which cannot be overridden in {at.Module.Where}"
                        : op is null ? null : Uncompiled(at.Module, method, signature.Header);
                }
            }

            var parent = at.Definition.BaseType;
            if (name == ".ctor" || parent.IsNil)
            {
                break;
            }

            if (parent.Kind == HandleKind.TypeSpecification)
            {
                reader.GetTypeSpecification((TypeSpecificationHandle)parent).DecodeSignature(texts, arguments);
            }

            (at, arguments) = (Owner(at.Module, parent), parent.Kind == HandleKind.TypeSpecification ? texts.Arguments : []);
        }

        return at.Problem ?? (isNamed ? $" with parameters or a result that {first.Module.Where} does not have there" : $", which {first.Module.Where} does not have");
    }

    /// <summary>
    /// Why the runtime can throw when it compiles a call of a method that is there, whether the code comes to the call or not. It asks for the convention of a native method there, and throws for two of them at once or for a call by
    /// <c>ThisCall</c> without an argument; as one of the DLL, none is a part of the model.
    /// </summary>
    private string? Uncompiled(Module module, MethodDefinition method, SignatureHeader signature)
        => signature.CallingConvention != SignatureCallingConvention.Default ? ", but it takes any number of arguments (__arglist), which .NET supports only on Windows"
            : (method.Attributes & MethodAttributes.PinvokeImpl) != 0 ? $", but it is a native method in {module.Where}"
            : module != own && EarlyImport(module) is { } file ? $", but {file} has a native method with SuppressGCTransition, for which .NET looks before the call" : null;

    /// <summary>What another assembly lets the DLL use. For a member of the DLL itself the runtime asks at the call.</summary>
    private bool IsOpen(Module module, MethodAttributes access) => module == own || access is MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem
        || (access is MethodAttributes.Assembly or MethodAttributes.FamANDAssem && IsFriend(module, own));

    /// <summary>The type that declares the members of a type as it is named; for a generic one without its type arguments.</summary>
    private Declared Owner(Module from, EntityHandle type)
    {
        if (type.Kind == HandleKind.TypeSpecification)
        {
            var blob = from.Md.GetBlobReader(from.Md.GetTypeSpecification((TypeSpecificationHandle)type).Signature);
            // ELEMENT_TYPE_GENERICINST, the kind, the type (ECMA-335 II.23.2.12).
            type = blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance && blob.ReadByte() != 0 ? blob.ReadTypeHandle() : default;
        }

        return type.Kind switch
        {
            HandleKind.TypeDefinition => new(from, (TypeDefinitionHandle)type, null),
            HandleKind.TypeReference => Resolve(from, (TypeReferenceHandle)type),
            _ => new(from, default, ", which belongs to no type"),
        };
    }

    /// <summary>The members the runtime itself gives an array with several dimensions (ECMA-335 II.14.2).</summary>
    private static string[] OfArray(string array, string name)
    {
        var at = array.LastIndexOf('[');
        var entry = array[..at];
        var indices = Enumerable.Repeat(nameof(PrimitiveTypeCode.Int32), int.Parse(array[(at + 1)..array.IndexOf(';', at)], CultureInfo.InvariantCulture)).ToList();
        return name switch
        {
            // The length of each dimension, or the first index and the length.
            ".ctor" => [SignatureTexts.OfInstance("Void", indices), SignatureTexts.OfInstance("Void", indices.Concat(indices))],
            "Get" => [SignatureTexts.OfInstance(entry, indices)],
            "Set" => [SignatureTexts.OfInstance("Void", indices.Append(entry))],
            "Address" => [SignatureTexts.OfInstance(entry + "&", indices)],
            _ => [],
        };
    }

    /// <summary>
    /// A signature as a text that is the same for the same signature, whichever assembly it stands in: a type is its place in the assembly that declares it, after all forwarding. As for the runtime, a modifier counts, and
    /// <c>string</c> is not the class <c>System.String</c>. The context are the type arguments with which a derived class names its generic base class.
    /// </summary>
    private sealed class SignatureTexts(ReferencedAssemblies assemblies, Module module) : ISignatureTypeProvider<string, ImmutableArray<string>>
    {
        /// <summary>Why a type in the signature is not there, as the end of a sentence.</summary>
        public string? Problem { get; private set; }

        /// <summary>The type arguments of the last generic type that was read; the outermost one ends last.</summary>
        public ImmutableArray<string> Arguments { get; private set; } = [];

        public static string Of(MethodSignature<string> signature) => $"{signature.Header.RawValue}`{signature.GenericParameterCount} {signature.ReturnType}({string.Join(", ", signature.ParameterTypes)})";

        /// <summary>That of a method of an object without type parameters.</summary>
        public static string OfInstance(string returns, IEnumerable<string> parameters) => $"{(int)SignatureAttributes.Instance}`0 {returns}({string.Join(", ", parameters)})";

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var found = assemblies.Resolve(module, handle);
            if (found.Problem is { } problem)
            {
                Problem ??= $", which needs {reader.GetString(reader.GetTypeReference(handle).Name)}{problem}";
                return "?";
            }

            return Placed(found.Module, found.Type, rawTypeKind);
        }

        public string GetTypeFromSpecification(MetadataReader reader, ImmutableArray<string> genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
        {
            Arguments = typeArguments;
            return $"{genericType}<{string.Join(", ", typeArguments)}>";
        }

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Placed(module, handle, rawTypeKind);

        [Verify]
        public string GetSZArrayType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "[]");

            return elementType + "[]";
        }

        public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{shape.Rank};{string.Join(',', shape.Sizes)};{string.Join(',', shape.LowerBounds)}]";

        [Verify]
        public string GetByReferenceType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "&");

            return elementType + "&";
        }

        [Verify]
        public string GetPointerType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "*");

            return elementType + "*";
        }

        [Verify]
        public string GetPinnedType(string elementType)
        {
            Spec.Ensures((string r) => r == elementType + "^");

            return elementType + "^";
        }

        public string GetFunctionPointerType(MethodSignature<string> signature) => $"*({Of(signature)})";
        public string GetGenericMethodParameter(ImmutableArray<string> genericContext, int index) => $"!!{index}";
        public string GetGenericTypeParameter(ImmutableArray<string> genericContext, int index) => index < genericContext.Length ? genericContext[index] : $"!{index}";

        [Verify]
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired)
        {
            Spec.Ensures((string r) => r == unmodifiedType + " " + (isRequired ? "modreq" : "modopt") + "(" + modifier + ")");

            return $"{unmodifiedType} {(isRequired ? "modreq" : "modopt")}({modifier})";
        }

        private static string Placed(Module module, TypeDefinitionHandle type, byte rawTypeKind) => $"{rawTypeKind} {module.Number}#{MetadataTokens.GetRowNumber(type)}";
    }
}
