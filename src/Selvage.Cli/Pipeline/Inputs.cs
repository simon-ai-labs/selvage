namespace Selvage.Cli.Pipeline;

/// <summary>What <see cref="InputLoader"/> read for a run or a decision.</summary>
internal sealed record Inputs(Catalog Catalog, ToolchainLock Lock, BoundContracts Contracts)
{
    public IReadOnlyDictionary<string, CodeRule> Sources { get; init; } = new Dictionary<string, CodeRule>();

    /// <summary>The DLLs the caller named with <c>--assembly</c>, without those the projects contributed.</summary>
    public IReadOnlyDictionary<string, string> DeclaredAssemblies { get; init; } = new Dictionary<string, string>();

    /// <summary>What <see cref="CodeCatalogResult.ForeignAssemblies"/> says about the DLLs.</summary>
    public IReadOnlyList<string> ForeignAssemblies { get; init; } = [];

    /// <summary><see cref="CodeCatalogResult.Compared"/>: the DLLs that were compared with the sources, by assembly name.</summary>
    public IReadOnlyDictionary<string, string> Compared { get; init; } = new Dictionary<string, string>();

    /// <summary><see cref="CodeCatalogResult.Besides"/>.</summary>
    public IReadOnlyDictionary<string, string> Besides { get; init; } = new Dictionary<string, string>();

    /// <summary><see cref="CodeCatalogResult.OptimisedForms"/>.</summary>
    public IReadOnlySet<string> OptimisedForms { get; init; } = new HashSet<string>();

    /// <summary>The directory in which the DLLs lie that this one refers to: its own, unless the build that compiled it says another one.</summary>
    public string Beside(string assembly) => Path.GetFullPath(assembly) is var full && Besides.TryGetValue(full, out var directory) ? directory : Path.GetDirectoryName(full)!;

    /// <summary>The .NET SDK that supplied the compiler inputs, by assembly name. From a contract project it holds for every assembly.</summary>
    public IReadOnlyDictionary<string, string> Sdks { get; init; } = new Dictionary<string, string>();

    /// <summary><see cref="LibrarySources"/> right before the library was compared with the one of this version.</summary>
    public string LibrarySources { get; init; } = "";
    public string LockDigest { get; init; } = "";
    public ProofIndex? Index { get; init; }

    /// <summary>The approved rules, those of several files together. Null without a file.</summary>
    public RequiredSet? Approved { get; init; }

    /// <summary>The digest of each file with approved rules, of the very bytes that were read.</summary>
    public IReadOnlyList<string> ApprovedSha256 { get; init; } = [];
}
