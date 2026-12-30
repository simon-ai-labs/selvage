namespace Selvage.Backend.Lean;

/// <summary>
/// The Lean of a proof package and where it finds the compiled files, as Lake names them. Nothing of this is worked out here: the layout belongs to Lake, and a
/// <c>lean</c> on the search path may be another one.
/// </summary>
/// <param name="Lean">The program itself.</param>
/// <param name="SearchPath">The value of <c>LEAN_PATH</c>. A wrong one would let Lean load another library, so there is no default for it.</param>
/// <param name="Prefix">The directory of the toolchain, if Lake names it.</param>
public sealed record LeanEnvironment(string Lean, string SearchPath, string? Prefix)
{
    /// <summary>What <c>lake env</c> is called in messages.</summary>
    public const string Command = "lake env";

    internal const string SearchPathVariable = "LEAN_PATH";
    private const string PrefixVariable = "LEAN_SYSROOT";

    /// <summary>The variables Lean is started with. What the caller has in their place never reaches it.</summary>
    public IReadOnlyDictionary<string, string?> Variables => new Dictionary<string, string?> { [SearchPathVariable] = SearchPath, [PrefixVariable] = Prefix };

    /// <summary>Reads the lines <c>NAME=value</c> of <c>lake env</c>.</summary>
    /// <returns>The environment, or what is wrong with it.</returns>
    public static (LeanEnvironment? Environment, string Problem) Read(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        string? Value(string name) => output.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(l => l.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

        return (Value("LEAN"), Value(SearchPathVariable)) switch
        {
            (null, _) => (null, $"{Command} names no LEAN."),
            (_, null) => (null, $"{Command} names no {SearchPathVariable}."),
            ({ } lean, _) when !File.Exists(lean) => (null, $"{Command} names a Lean that does not exist: {lean}"),
            ({ } lean, { } path) => (new LeanEnvironment(lean, path, Value(PrefixVariable)), ""),
        };
    }
}
