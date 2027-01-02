namespace Selvage.Backend.Lean;

/// <summary>
/// Writes an extracted program as the Lean section <c>Extracted</c>: its name, the raw bytes of every body and the tables
/// about their metadata tokens. Lean decodes the bytes itself.
/// </summary>
public static class ProgramText
{
    /// <param name="labels">The numbers of the tokens, if other parts of the file name some as well.</param>
    public static string Section(ProgramExtraction extraction, string signature, TokenLabels? labels = null)
    {
        ArgumentNullException.ThrowIfNull(extraction);
        var image = extraction.Image ?? throw new ArgumentException("Only a program inside the profile can be written.", nameof(extraction));
        var sb = new StringBuilder();
        Section(sb, image, signature, (labels ?? new TokenLabels(image)).Text);
        return sb.ToString();
    }

    /// <summary>The same section about the program without the tokens of the DLL. It has no names either: those the compiler makes up count the members in front.</summary>
    public static string Section(PortableProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var sb = new StringBuilder();
        Section(sb, program.Image, null, program.Text);
        return sb.ToString();
    }

    /// <param name="signature">Null: neither the signature nor any other name is written.</param>
    /// <param name="token">The only way of a token into the text.</param>
    internal static void Section(StringBuilder sb, ProgramImage image, string? signature, Func<int, string> token)
    {
        string Token(int of) => token(of);
        string Kind(ProgramKind kind) => ProgramText.Kind(kind, token);
        string Kinds(IReadOnlyList<ProgramKind> kinds) => "[" + string.Join(", ", kinds.Select(Kind)) + "]";
        string? Named(string name) => signature is null ? null : name;
        string Returned(ProgramKind? kind) => kind is { } k ? $"(some ({Kind(k)}))" : "none";
        sb.Append("namespace Extracted\nopen Selvage.Program\n\n");
        // Regenerating the hull during reuse and release binds the BCL binaries used for the runtime checks.
        if (image.Externals.Any(e => e.Kind is ExternalKind.ListCount or ExternalKind.ListItem or ExternalKind.ReadOnlyItem or ExternalKind.SequenceLength or ExternalKind.ComparerNew
            or ExternalKind.SequenceEqual or ExternalKind.ReverseInts or ExternalKind.IteratorEqual or ExternalKind.Ask or ExternalKind.TryGet or ExternalKind.EachStart) || image.Optionals.Count > 0 || image.HasTexts || image.Statics.Any(s => s.Empty is not null))
        {
            foreach (var library in new[] { typeof(List<>).Assembly, typeof(Enumerable).Assembly })
            {
                sb.Append(BaseLibrary(library));
            }
        }

        if (image.Externals.Any(e => e.Kind == ExternalKind.BigInteger))
        {
            sb.Append(BaseLibrary(typeof(System.Numerics.BigInteger).Assembly));
        }

        if (image.Externals.Any(e => e.Kind == ExternalKind.Decimal))
        {
            sb.Append(BaseLibrary(typeof(decimal).Assembly));
        }

        if (signature is not null)
        {
            sb.Append("/-- The method in the assembly, as the inspector names it. -/\n");
            sb.Append("def signature : String := ").Append(ExtractedText.Quote(signature)).Append("\n\n");
        }

        sb.Append("/-- The method and everything it can reach: the bodies with their headers, ").Append(signature is null ? "numbers in place of their tokens" : "unchanged").Append(", and what the tokens in them name. -/\n");
        sb.Append("def body : Image where\n");
        sb.Append("  entry := ").Append(Token(image.Entry)).Append('\n');
        Table(sb, "methods", image.Methods, m => Named(m.Name), m => $"⟨{Token(m.Token)}, {Token(m.Owner)}, {Flag(m.IsStatic)}, {Flag(m.IsVirtual)}, {Kinds(m.Parameters)}, {Returned(m.Returns)}, "
            + $"{Token(m.LocalsToken)}, {Kinds(m.Locals)},\n      [{string.Join(", ", m.Body.Select(b => "0x" + b.ToString("X2", CultureInfo.InvariantCulture)))}]⟩");
        Table(sb, "externals", image.Externals, e => Named(e.Name), e => $"({Token(e.Token)}, {e.Kind switch
        {
            ExternalKind.ObjectInit => ".objectInit",
            ExternalKind.DelegateNew => ".delegateNew",
            ExternalKind.DelegateInvoke => $".delegateInvoke {Kinds(e.Parameters)} {Returned(e.Returns)}",
            ExternalKind.ListCount => ".listCount",
            ExternalKind.ListItem => $".listItem ({Kind(e.Returns!.Value)}) .argumentOutOfRange",
            ExternalKind.ReadOnlyItem => $".listItem ({Kind(e.Returns!.Value)}) .other",
            ExternalKind.SequenceLength => ".sequenceLength",
            ExternalKind.SequenceItem => $".sequenceItem ({Kind(e.Returns!.Value)})",
            ExternalKind.SequenceNew => $".sequenceNew {Flag(e.Returns!.Value.Shape == ProgramShape.List)} ({Kind(e.Returns!.Value.Element)})",
            ExternalKind.SequenceAdd => $".sequenceAdd ({Kind(e.Parameters[1])})",
            ExternalKind.ComparerNew => ".comparerNew",
            ExternalKind.ReverseInts => ".reverseInts",
            ExternalKind.IteratorEqual => ".iteratorEqual",
            ExternalKind.MonitorEnter => ".monitorEnter",
            ExternalKind.MonitorExit => ".monitorExit",
            ExternalKind.SequenceEqual => ".sequenceEqual",
            ExternalKind.Join => $".join {e.Parameters.Count.ToString(CultureInfo.InvariantCulture)}",
            ExternalKind.JoinAll => ".joinAll",
            ExternalKind.Character => $".character {e.Index.ToString(CultureInfo.InvariantCulture)}",
            ExternalKind.Ask => $".ask {e.Index.ToString(CultureInfo.InvariantCulture)}",
            ExternalKind.TryGet => $".tryGet {Kind(e.Returns!.Value)}",
            ExternalKind.IntText => $".decimal {Flag(e.Parameters[0].IsWide)}",
            ExternalKind.Invariant => ".invariant",
            ExternalKind.NameOf => ".nameOf",
            ExternalKind.EachStart => ".eachStart",
            ExternalKind.EachNext => ".eachNext",
            ExternalKind.EachEntry => ".eachEntry",
            ExternalKind.EachEnd => ".eachEnd",
            ExternalKind.BigInteger or ExternalKind.Decimal or ExternalKind.TextNumber => $".big ({e.Operation})",
            ExternalKind.Builder => $".builder {e.Operation}",
            ExternalKind.Exception => $".exception .{e.Exception} {e.Parameters.Count.ToString(CultureInfo.InvariantCulture)}",
            _ => $".opaque {Kinds(e.Parameters)} {Returned(e.Returns)}",
        }})");
        Table(sb, "fields", image.Fields, f => Named(f.Name), f => $"⟨{Token(f.Token)}, {Token(f.Owner)}, {Kind(f.Kind)}⟩");
        Table(sb, "classes", image.Classes, c => Named(c.Name), c => $"⟨{Token(c.Token)}, [{string.Join(", ", c.Bases.Select(Token))}], {Flag(c.IsSealed)}⟩");
        Table(sb, "overrides", image.Overrides, _ => null, o => $"({Token(o.Class)}, {Token(o.Method)}, {Token(o.Target)})");
        Table(sb, "statics", image.Statics, s => Named(s.Name), s => $"({Token(s.Token)}, {(s.Empty is { } entry ? $".emptyArray ({Kind(entry)})" : s.Method == 0 ? ".instance " + Token(s.Class) : $".cache {Token(s.Method)} {Flag(s.Bound)}")})");
        if (image.Optionals.Count > 0)
        {
            sb.Append("  optionals := [").Append(string.Join(", ", image.Optionals.Select(Token))).Append("]\n");
        }

        if (image.HasTexts)
        {
            sb.Append("  text := some ").Append(Token(ProgramStrings.Class)).Append('\n');
        }

        if (image.Structs.Count > 0)
        {
            sb.Append("  structs := [").Append(string.Join(", ", image.Structs.Select(Token))).Append("]\n");
        }

        if (image.HasCatch)
        {
            sb.Append("  caught := [").Append(string.Join(", ", image.Caught.OrderBy(c => c.Key).Select(c => $"({Token(c.Key)}, [{string.Join(", ", c.Value.Select(e => "." + e))}])"))).Append("]\n");
        }

        if (image.HasTexts)
        {
            // Lean wants them in the order of their numbers, so that it sees at once that no two are the same.
            sb.Append("  literals := ").Append(Texts(image.Texts.Concat(image.RuleTexts))).Append('\n');
        }

        if (image.Entries.Count > 0)
        {
            sb.Append("  entries := [").Append(string.Join(", ", image.Entries.OrderBy(e => e.Key).Select(e => $"({Token(e.Key)}, {Kind(e.Value)})"))).Append("]\n");
        }

        sb.Append("\nend Extracted\n");
    }

    /// <summary>Texts as Lean has them: the number and the UTF-16 code units, in the order of the numbers.</summary>
    public static string Texts(IEnumerable<KeyValuePair<BigInteger, string>> texts)
        => "[" + string.Join(",\n    ", texts.Distinct().OrderBy(t => t.Key).ThenBy(t => t.Value, StringComparer.Ordinal)
            .Select(t => $"(0x{t.Key.ToString("X25", CultureInfo.InvariantCulture)[1..]}, [{string.Join(", ", t.Value.Select(c => ((int)c).ToString(CultureInfo.InvariantCulture)))}])")) + "]";

    private static readonly ConcurrentDictionary<System.Reflection.Assembly, Lazy<string>> Libraries = new();

    /// <summary>
    /// The line of a proof file that names a file of the base library and its digest. This process has loaded the file, so the line is the same for every
    /// proof file of a run, and the file is read once.
    /// </summary>
    public static string BaseLibrary(System.Reflection.Assembly library)
        => Libraries.GetOrAdd(library, named => new Lazy<string>(() =>
        {
            using var stream = File.OpenRead(named.Location);
            return $"-- {named.FullName} SHA-256 {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream))}\n";
        })).Value;

    /// <summary>One entry per line, after a comment with its name in the assembly.</summary>
    private static void Table<T>(StringBuilder sb, string field, IReadOnlyList<T> entries, Func<T, string?> name, Func<T, string> text)
    {
        sb.Append("  ").Append(field).Append(" := [");
        for (var i = 0; i < entries.Count; i++)
        {
            sb.Append('\n');
            if (name(entries[i]) is { } comment)
            {
                sb.Append("    -- ").Append(string.Concat(comment.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? '?' : c))).Append('\n');
            }

            sb.Append("    ").Append(text(entries[i])).Append(i == entries.Count - 1 ? "" : ",");
        }

        sb.Append("]\n");
    }

    public static string Token(int token) => "0x" + token.ToString("X8", CultureInfo.InvariantCulture);

    /// <param name="token">How the token of a class is written.</param>
    public static string Kind(ProgramKind kind, Func<int, string> token) => kind.Shape switch
    {
        ProgramShape.Bool => ".bool",
        ProgramShape.Int32 => ".int32",
        ProgramShape.Int64 => ".int64",
        ProgramShape.SByte => ".num .i8",
        ProgramShape.Byte => ".num .u8",
        ProgramShape.Int16 => ".num .i16",
        ProgramShape.UInt16 => ".num .u16",
        ProgramShape.UInt32 => ".num .u32",
        ProgramShape.UInt64 => ".num .u64",
        ProgramShape.Reference => kind.Class == 0 ? ".ref none" : $".ref (some {token(kind.Class)})",
        ProgramShape.Array => $".array ({Kind(kind.Element, token)})",
        ProgramShape.List => $".list ({Kind(kind.Element, token)})",
        ProgramShape.Single => ".single",
        ProgramShape.Double => ".double",
        ProgramShape.BigInteger => ".big",
        ProgramShape.Decimal => ".dec",
        ProgramShape.Builder => ".builder",
        _ => ".other",
    };

    [Verify]
    internal static string Flag(bool value)
    {
        Spec.Ensures((string r) => r == (value ? "true" : "false"));

        return value ? "true" : "false";
    }
}
