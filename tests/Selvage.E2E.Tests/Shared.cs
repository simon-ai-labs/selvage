using System.Text.RegularExpressions;

namespace Selvage.E2E.Tests;

/// <summary>A project whose rules were proven once by the real prover, with its evidence directory.</summary>
internal sealed record ProvenProject(Fixture Fixture, string OutDir, CliResult Run)
{
    /// <summary>A private copy of the evidence directory that a test may tamper with.</summary>
    public string CopyEvidence(string name)
    {
        var copy = Fixture.NewOut(name);
        E2E.CopyTree(OutDir, copy, _ => true);
        return copy;
    }
}

/// <summary>The contract-chain project of the catalog mode, built once, with the digest of its rule L01.</summary>
internal sealed record LegacyProject(Fixture Fixture, string Digest);

/// <summary>Results of expensive runs that several tests build on. Each is produced once, on first use.</summary>
internal static partial class Shared
{
    private static readonly Lazy<Task<ProvenProject>> Sample = new(CreateSampleAsync);
    private static readonly Lazy<Task<LegacyProject>> Legacy = new(CreateLegacyAsync);

    public static Task<ProvenProject> SampleAsync() => Sample.Value;

    public static Task<LegacyProject> LegacyAsync() => Legacy.Value;

    [GeneratedRegex(@"^L01\s+([0-9a-f]{64})\s+System\.Int64 Legacy\.Calc::Twice\(System\.Int64\)\s*$", RegexOptions.Multiline)]
    private static partial Regex BoundLine();

    private static async Task<ProvenProject> CreateSampleAsync()
    {
        var fixture = Fixture.Create("Sample", Sources.Sample);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir);
        return run.ExitCode == 0
            ? new ProvenProject(fixture, outDir, run)
            : throw new InvalidOperationException("The sample project was not proven by the real prover:\n" + run);
    }

    private static async Task<LegacyProject> CreateLegacyAsync()
    {
        var fixture = Fixture.Create("Legacy", Sources.Legacy);
        var bound = await Cli.RunAsync("bind", "--contracts", fixture.ProjectPath);
        var match = BoundLine().Match(bound.Out);
        return bound.ExitCode == 0 && match.Success
            ? new LegacyProject(fixture, match.Groups[1].Value)
            : throw new InvalidOperationException("The contract project could not be bound:\n" + bound);
    }
}
