namespace Selvage.Cli.Pipeline;

/// <summary>Where a project says its toolchain lock, its Lean package and the output of its Release build are. A place it does not name is empty.</summary>
public sealed record ProjectPlaces(string Lock, string Proofs, string Output)
{
    /// <summary>Asks MSBuild. The project is restored for it, because a package can set the places, but not built.</summary>
    public static async Task<(ProjectPlaces? Places, string? Problem)> AskAsync(string projectPath, CancellationToken ct = default)
    {
        var run = await ProcessRunner.RunAsync(Tools.Dotnet,
            [
                "msbuild", projectPath, "-restore", "-nologo", "-v:q", ContractProject.Property("Configuration", Defaults.Configuration), "-t:_SelvagePlaces",
                ContractProject.Property("CustomAfterMicrosoftCSharpTargets", Path.Combine(AppContext.BaseDirectory, "Selvage.Capture.targets")),
                "-getProperty:SelvageLock,SelvageProofs,SelvageOutput",
            ],
            Path.GetDirectoryName(projectPath), TimeSpan.FromMinutes(10), ContractProject.WithoutWorkers, ct).ConfigureAwait(false);
        return !run.Started || run.TimedOut || run.ExitCode != 0
            ? (null, $"The project '{projectPath}' cannot be read: {(run.StandardOutput + run.StandardError).Trim()}") : Read(run.StandardOutput);
    }

    /// <param name="output">The answer of MSBuild. Messages can stand before it.</param>
    public static (ProjectPlaces? Places, string? Problem) Read(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output[Math.Max(output.IndexOf('{'), 0)..]);
            var properties = document.RootElement.GetProperty("Properties");
            string Of(string name) => properties.GetProperty(name).GetString()!;
            return (new ProjectPlaces(Of("SelvageLock"), Of("SelvageProofs"), Of("SelvageOutput")), null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, "The answer of MSBuild about the project is not readable: " + e.Message);
        }
    }
}
