using System.Numerics;

namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the runtime takes what a type says about its place in memory, and whether it fits (ADR-14, decision 10). C# compiles types of which the runtime loads none: too large, or with a number where another field has an object.
/// </summary>
/// <remarks>The rules are those of <c>methodtablebuilder.cpp</c>, <c>classlayoutinfo.cpp</c> and <c>array.cpp</c> of .NET 11 in a process of 64 bits. Where a size is not known exactly it is one from above, so that some types are refused that would fit.</remarks>
internal sealed partial class ReferencedAssemblies
{
    /// <summary>The bytes that the fields of an object take at most here. The runtime takes about 134 million together with those of the base classes, of which there are at most <see cref="MostSteps"/>.</summary>
    private const int MostOfAnObject = 1_000_000;

    /// <summary>The largest boundary that a value starts at: the size of the largest register.</summary>
    private const int MostOfABoundary = 64;

    /// <summary>The types of the core library that the runtime knows as numbers, with their bytes. What they hold is themselves again.</summary>
    private static readonly Dictionary<string, int> BytesOfNumbers = new()
    {
        ["Boolean"] = 1, ["Byte"] = 1, ["SByte"] = 1, ["Char"] = 2, ["Int16"] = 2, ["UInt16"] = 2, ["Int32"] = 4, ["UInt32"] = 4, ["Single"] = 4,
        ["Int64"] = 8, ["UInt64"] = 8, ["Double"] = 8, ["IntPtr"] = 8, ["UIntPtr"] = 8,
    };

    /// <summary>
    /// The structs of the core library that are longer than eight bytes and start at the boundary of their fields. The runtime gives some others a higher one (<c>CheckForSystemTypes</c>), such as <c>Int128</c> and the vectors; so that
    /// a later one is not missed, all but these count as if they were among them.
    /// </summary>
    private static readonly HashSet<string> Ordinary = ["Guid", "Decimal", "DateTimeOffset", "Nullable`1", .. Enumerable.Range(1, 8).Select(i => $"ValueTuple`{i}")];

    /// <summary>What a value of a struct takes.</summary>
    private readonly Dictionary<string, Space> sizes = [];

    /// <summary>What <see cref="HoldsOnlyBits"/> found for a struct.</summary>
    private readonly Dictionary<string, bool> onlyBits = [];

    /// <summary>A field of an object, or of a value, by what lies in it.</summary>
    /// <param name="Offset">Where it starts in an explicit layout. Without a place, as no compiler writes it, that is far behind the largest one.</param>
    /// <param name="Space">What it takes.</param>
    private readonly record struct Part(Shape Held, long Offset, Space Space)
    {
        /// <summary>The first byte behind it.</summary>
        public long End => Offset + Space.Bytes;
    }

    /// <summary>What a value takes in a field, neither of the two less than for the runtime.</summary>
    /// <param name="Bytes">How long it is.</param>
    /// <param name="Boundary">It starts at a multiple of this, a power of two.</param>
    private readonly record struct Space(long Bytes, long Boundary);

    /// <summary>Requires what the runtime asks of the layout a type names. One with an attribute of its own (<c>ExtendedLayoutAttribute</c>) is refused as for a type of the DLL.</summary>
    private void RequireLayout(Shape type)
    {
        var (definition, layout) = (type.Definition, Layout(type));
        // C# writes no packing but a power of two up to 128, and no size below 0.
        var isPacked = layout == TypeAttributes.AutoLayout || definition.GetLayout().PackingSize is 0 or 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128;
        if (!isPacked || definition.GetLayout().Size < 0 || layout == TypeAttributes.LayoutMask || (layout == TypeAttributes.ExplicitLayout && !type.Parts.IsEmpty) || (InlineArray(type) is { } length && (length == 0 || layout == TypeAttributes.ExplicitLayout || definition.GetLayout().Size != 0)))
        {
            throw new NotLoaded($"{type}, whose fields have a layout in {type.Module.Where} that .NET does not take there");
        }

        if (layout != TypeAttributes.AutoLayout && !type.IsValue && Parents(type).Base is { Type: not null } parent && !IsCore(parent, "Object") && Layout(parent) == TypeAttributes.AutoLayout)
        {
            throw new NotLoaded($"{type}, whose fields have a layout in {type.Module.Where}, and those of its base class {parent} have none");
        }
    }

    private static TypeAttributes Layout(Shape type) => type.Definition.Attributes & TypeAttributes.LayoutMask;

    /// <summary>How often the one field of an inline array stands in it; 0 if the runtime does not take what the attribute says, null for any other type. It reads the attribute only at a struct.</summary>
    private static int? InlineArray(Shape type)
    {
        if (!type.IsValue || type.Definition.GetCustomAttributes().Where(a => CilExtractor.IsNamed(type.Md, a, Services, "InlineArrayAttribute")).ToList() is not [var attribute, .. var others])
        {
            return null;
        }

        var value = type.Md.GetBlobReader(type.Md.GetCustomAttribute(attribute).Value);
        return others.Count == 0 && type.Definition.GetFields().Count(f => (type.Md.GetFieldDefinition(f).Attributes & FieldAttributes.Static) == 0) == 1 && value.Length >= 6 && value.ReadUInt16() == 1 ? Math.Max(value.ReadInt32(), 0) : 0;
    }

    /// <summary>Requires that a type is not too large. An array takes entries of up to 65 535 bytes, so a struct may take 32 000, as one of the DLL.</summary>
    private void RequireFit(Shape type)
    {
        // That of a struct is refused there. The fields of an object can start behind those of a base class, before the next boundary.
        var bytes = type.IsValue || !IsLookedAt(type) ? SpaceOf(type).Bytes : Measured(type).Bytes + MostOfABoundary;
        if (bytes > MostOfAnObject)
        {
            throw TooLarge(type);
        }
    }

    /// <summary>Requires that a class with its base classes has no more members than the runtime can count. It takes about 65 000 fields or methods, and counts one that gives back a <c>Task</c> several times.</summary>
    private void RequireFewMembers(Shape type)
    {
        if (Classes(type).Where(IsLookedAt).Sum(c => c.Definition.GetFields().Count + c.Definition.GetMethods().Count) > ProgramExtractor.MostMembers)
        {
            throw new NotLoaded($"{type}, which has too many members");
        }
    }

    private static NotLoaded TooLarge(Shape type) => new($"{type}, which may be too large to load");

    /// <summary>What the type takes in a field. A struct that is too large is refused.</summary>
    private Space SpaceOf(Shape type)
    {
        if (!type.IsValue)
        {
            return new(8, 8);
        }

        if (IsNumber(type))
        {
            var bytes = BytesOfNumbers[type.Md.GetString(type.Definition.Name)];
            return new(bytes, bytes);
        }

        if (!sizes.TryGetValue(type.Key, out var known))
        {
            RequireEnd(type, []);
            known = Measured(type);
            sizes[type.Key] = known.Bytes <= ProgramExtractor.MostBytes ? known : throw TooLarge(type);
        }

        return known;
    }

    private static bool IsNumber(Shape type) => type.Type is not null && type.Module == Core() && BytesOfNumbers.ContainsKey(type.Md.GetString(type.Definition.Name)) && IsCore(type, type.Md.GetString(type.Definition.Name));

    /// <summary>What the fields take together that the type itself declares.</summary>
    private Space Measured(Shape type)
    {
        var (parts, layout, isOfCore) = (Parts(type), Layout(type), type.Module == Core());
        var holdsObjects = !parts.TrueForAll(p => HoldsOnlyBits(p.Held));

        // With an object in it the runtime sorts the fields after all if they have no places. A reference in a ref struct is no object there, and may be all there is.
        var space = layout == TypeAttributes.ExplicitLayout ? Ended(type, parts, parts.Select(p => p.End).DefaultIfEmpty().Max()) : layout == TypeAttributes.AutoLayout || (holdsObjects && !IsRefStruct(type)) ? Sorted(parts) : InOrder(type, parts);
        if (layout == TypeAttributes.SequentialLayout && holdsObjects && Sorted(parts) is var sorted)
        {
            space = new(Math.Max(space.Bytes, sorted.Bytes), Math.Max(space.Boundary, sorted.Boundary));
        }

        // How long that one is depends on the processor; no register has more than 2048 bits. A struct with an object in it ends at a multiple of eight, whatever size it names.
        var bytes = isOfCore && type.Md.StringComparer.Equals(type.Definition.Name, "Vector`1") ? 256 : Up(Math.Max(space.Bytes, (uint)type.Definition.GetLayout().Size), holdsObjects ? 8 : 1);
        var least = Math.Max(space.Boundary, holdsObjects ? 8 : 1);
        var boundary = isOfCore && !Ordinary.Contains(type.Md.GetString(type.Definition.Name)) ? Math.Max(least, Math.Min(PowerOfTwo(bytes), MostOfABoundary)) : least;

        // So that no number of times makes that more than a long takes.
        return new(Math.Min(bytes, int.MaxValue) * (InlineArray(type) ?? 1), boundary);
    }

    /// <summary>The fields in the order of their declaration (<c>CalculateOffsetsForSequentialLayout</c>).</summary>
    private static Space InOrder(Shape type, List<Part> parts) => Ended(type, parts, parts.Aggregate(0L, (at, p) => Up(at, Packed(type, p)) + p.Space.Bytes));

    /// <summary>What a struct takes whose last field ends there: with a size of its own no more than that, else up to the next boundary.</summary>
    private static Space Ended(Shape type, List<Part> parts, long end)
    {
        var boundary = parts.Select(p => Packed(type, p)).DefaultIfEmpty(1).Max();
        return new(Math.Max(type.Definition.GetLayout().Size != 0 ? end : Up(end, boundary), 1), boundary);
    }

    /// <summary>The boundary of a field with the packing that the type names.</summary>
    private static long Packed(Shape type, Part part) => type.Definition.GetLayout().PackingSize is > 0 and var packing ? Math.Min(part.Space.Boundary, packing) : part.Space.Boundary;

    /// <summary>First all numbers, addresses and objects, the largest first, so that nothing is between them, then the structs (<c>HandleAutoLayout</c>). A short struct is made as long as the next power of two.</summary>
    private Space Sorted(List<Part> parts)
    {
        var isStruct = parts.ToLookup(p => p.Held.IsValue && !IsNumber(p.Held) && !IsEnum(p.Held), p => p.Space);
        var end = Math.Max(isStruct[true].Aggregate(isStruct[false].Sum(s => s.Bytes), (at, s) => Up(at, s.Boundary) + s.Bytes), 1);
        var boundary = end <= 8 ? PowerOfTwo(end) : isStruct[true].Select(s => s.Boundary).Append(8).Max();
        return new(Up(end, boundary), boundary);
    }

    private bool IsEnum(Shape type) => type.Type is not null && Parents(type).Base is { } parent && IsCore(parent, "Enum");

    /// <summary>The next multiple of a boundary, which is a power of two. That it is none too small is the rule; that it is a multiple the prover does not show in time, and the sizes of the runtime in the tests do.</summary>
    [Verify]
    internal static long Up(long at, long boundary)
    {
        Spec.Requires(at >= 0 && at <= 1L << 40);
        Spec.Requires(boundary > 0 && boundary <= 64 && (boundary & (boundary - 1)) == 0);
        Spec.Ensures((long r) => r >= at && r - at < boundary);

        return at + (-at & (boundary - 1));
    }

    /// <summary>The next power of two.</summary>
    private static long PowerOfTwo(long number) => (long)BitOperations.RoundUpToPowerOf2((ulong)number);

    private List<Part> Parts(Shape type)
        => [.. type.Definition.GetFields().Select(type.Md.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.Static) == 0).Select(f => (Held: Held(type, f), Offset: (long)(uint)f.GetOffset())).Select(f => new Part(f.Held, f.Offset, SpaceOf(f.Held)))];

    /// <summary>
    /// Requires that an explicit layout puts nothing on the bytes of an object, and every object where the runtime looks for one: at a multiple of eight (<c>ValidateExplicitLayout</c>). Two fields for objects can have the same place.
    /// A struct with an object in it has its bytes for itself here, also where the runtime would let others lie on its numbers. In a class the places count from behind the base classes, and where one with fields or a size ends is not known here.
    /// </summary>
    private void RequirePlaces(Shape type)
    {
        if (Layout(type) != TypeAttributes.ExplicitLayout || Parts(type) is var parts && parts.TrueForAll(p => HoldsOnlyBits(p.Held)))
        {
            return;
        }

        static bool IsObject(Part part) => !part.Held.IsValue && !IsAddress(part.Held);
        var isBehind = Classes(type).Skip(1).Any(c => Parts(c).Count > 0 || c.Definition.GetLayout().Size != 0);
        foreach (var part in parts.Where(p => !HoldsOnlyBits(p.Held)))
        {
            // The field itself is among them; another one with the same type and place is no harm either.
            if (isBehind || part.Offset % 8 != 0 || parts.Exists(p => p.Offset < part.End && part.Offset < p.End && !(IsObject(part) && IsObject(p)) && !(p.Offset == part.Offset && p.Held.Key == part.Held.Key)))
            {
                throw new NotLoaded($"{type}, whose fields lie on an object or beside its place in {type.Module.Where}");
            }
        }
    }

    /// <summary>Whether there is no object and no reference in what a field holds.</summary>
    private bool HoldsOnlyBits(Shape type)
    {
        if (!type.IsValue || IsNumber(type))
        {
            return type.IsValue || type.Form is "*" or "()";
        }

        if (!onlyBits.TryGetValue(type.Key, out var known))
        {
            onlyBits[type.Key] = known = Parts(type).TrueForAll(p => HoldsOnlyBits(p.Held));
        }

        return known;
    }
}
