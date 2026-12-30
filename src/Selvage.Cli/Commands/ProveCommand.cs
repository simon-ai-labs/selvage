namespace Selvage.Cli.Commands;

/// <summary>
/// Proves one method while somebody writes its contract. It decides about no release and leaves nothing behind that a release check reads: no result, no report and no receipt.
/// </summary>
public static class ProveCommand
{
    /// <summary>The directory below the output of the project. A build and <c>selvage check</c> look only into the one of a profile beside it.</summary>
    private const string OutputDirectory = "prove";

    public static async Task<int> RunAsync(Arguments a)
    {
        var method = a.Positional(0) is { } named && !Arguments.IsBlank(named) ? named : throw new UsageException("prove needs the name of a method: selvage prove <method>.");
        var project = Path.GetFullPath(a.SinglePath(OptionNames.Project) ?? OnlyProject(Environment.CurrentDirectory));
        var proofs = a.SinglePath(OptionNames.Proofs);
        var toolchainLock = a.SinglePath(OptionNames.Lock);
        var timeout = a.Single(OptionNames.Timeout);
        a.RejectUnused();
        var seconds = timeout is null ? (int?)null : PipelineOptions.Seconds(OptionNames.Timeout, timeout);

        var (places, problem) = await ProjectPlaces.AskAsync(project).ConfigureAwait(false);
        if (places is null)
        {
            Console.Out.WriteLine($"Error: {Codes.CatalogInvalid}: {problem}");
            return ExitCodes.TechnicalError;
        }

        var directory = Path.GetDirectoryName(project)!;
        var o = new VerifyOptions
        {
            Projects = [project],
            LockPath = Path.GetFullPath(toolchainLock ?? (places.Lock.Length > 0 ? Path.Combine(directory, places.Lock) : ToolchainLockFile.Choose(a, AppContext.BaseDirectory))),
            Profile = Defaults.Profile,
            ProofRoot = Path.GetFullPath(proofs ?? (places.Proofs.Length > 0 ? Path.Combine(directory, places.Proofs) : throw new UsageException("The option --proofs is missing, and the project does not say where its Lean package is (SelvageProofs)."))),
            OutDir = Path.GetFullPath(Path.Combine(directory, places.Output.Length > 0 ? places.Output : Path.Combine("obj", "selvage"), OutputDirectory)),
            Reuse = true,
            ProofFile = Path.Combine(directory, ProofIndex.FileName),
        };
        return await VerifyPipeline.ProveOneAsync(seconds is { } s ? o with { Timeout = TimeSpan.FromSeconds(s) } : o, method).ConfigureAwait(false);
    }

    public static string OnlyProject(string directory)
        => Directory.GetFiles(directory, "*.csproj") switch
        {
            [var only] => only,
            [] => throw new UsageException($"There is no project file in '{directory}'. Name one with --project."),
            var several => throw new UsageException($"There are several project files in '{directory}': {string.Join(", ", several.Select(Path.GetFileName).Order(StringComparer.Ordinal))}. Name one with --project."),
        };

    /// <summary>
    /// The rules that <paramref name="method"/> can mean: by ID, by the full signature, or by the name of the method with or without its type and namespace and with or without the parameters.
    /// </summary>
    public static IReadOnlyList<CatalogRule> Choose(string method, IEnumerable<CatalogRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var all = rules.ToList();
        var exact = all.Where(r => r.Id == method || r.Target.Signature == method).ToList();
        return exact.Count > 0 ? exact : [.. all.Where(r => IsNamed(Readable(r.Target.Signature), Plain(method)))];
    }

    /// <summary>The error for a name that is not the one of exactly one rule.</summary>
    /// <param name="unmarked">Whether the project has such a method without <c>[Verify]</c>.</param>
    public static string Refusal(string method, IReadOnlyCollection<CatalogRule> chosen, bool unmarked)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        return chosen.Count > 0
            ? $"{chosen.Count} methods with [Verify] are called '{method}'. Name one by its signature or its ID: {string.Join("; ", chosen.Select(r => $"\"{r.Target.Signature}\" ({r.Id})"))}."
            : unmarked ? $"The method '{method}' has no [Verify], so there is no rule to prove."
            : $"The project has no method '{method}'.";
    }

    /// <summary>Whether the assembly has a method of this name.</summary>
    public static bool HasMethod(string method, string assembly)
    {
        var plain = Plain(method.Split('(')[0]);
        using var image = AssemblyImage.Read(assembly);
        var md = image.Metadata;
        return md.TypeDefinitions.Any(t => md.GetTypeDefinition(t).GetMethods()
            .Any(m => IsNamed(Plain(AssemblyImage.NameOf(md, t)) + "." + md.GetString(md.GetMethodDefinition(m).Name), plain)));
    }

    /// <summary>The signature as a user writes the method: without the return type, and with a dot before every name.</summary>
    private static string Readable(string signature)
    {
        var parameters = signature.IndexOf('(', StringComparison.Ordinal);
        return Plain(signature[(signature.LastIndexOf(' ', parameters) + 1)..]);
    }

    private static string Plain(string name) => name.Replace("::", ".", StringComparison.Ordinal).Replace('/', '.').Replace(" ", "", StringComparison.Ordinal);

    private static bool IsNamed(string full, string name)
    {
        var whole = name.Contains('(', StringComparison.Ordinal) ? full : full.Split('(')[0];
        return whole == name || whole.EndsWith("." + name, StringComparison.Ordinal);
    }
}
