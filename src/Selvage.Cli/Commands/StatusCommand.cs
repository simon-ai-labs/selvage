using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Says whether Selvage can be used in a project and what is set up. MSBuild only evaluates the project for it; no target runs and nothing is written.</summary>
public static class StatusCommand
{
    private static readonly string[] Settings = ["SelvageHints", "SelvageReuseProofs", "SelvageTimeoutSeconds", "SelvageProject", "SelvageRequired", "SelvageSecondKernel", "SelvageLeanArchive", "SelvageSkill", "SelvageOutput"];

    public static async Task<int> RunAsync(Arguments a)
    {
        var json = AnswerWriter.IsJson(a);
        var project = Path.GetFullPath(a.RequiredPath(OptionNames.Project));
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        a.RejectUnused();

        var read = await ToolchainLockFile.ReadAsync(lockPath).ConfigureAwait(false);
        if (read.Lock is not { } toolLock || InputLoader.LockProblem(toolLock) is not null)
        {
            return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.ToolchainMismatch, read.Lock is { } unusable ? InputLoader.LockProblem(unusable)! : read.Message);
        }

        if (!File.Exists(project))
        {
            return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, $"The project '{Path.GetFileName(project)}' was not found.");
        }

        var directory = Path.GetDirectoryName(project)!;
        var sdk = await ProcessRunner.RunAsync(Tools.Dotnet, ["--version"], directory, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        var selected = sdk is { Started: true, ExitCode: 0 } ? sdk.StandardOutput.Trim() : null;
        var facts = new ProjectFacts();
        if (selected is not null)
        {
            var asked = await ProcessRunner.RunAsync(Tools.Dotnet, ["msbuild", project, "-nologo", "-getProperty:" + string.Join(',', Settings.Concat(["TargetFramework", "TargetFrameworks", "UsingSelvageSdk"])), "-getItem:PackageReference,PackageVersion"],
                directory, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            var (known, problem) = asked is { Started: true, ExitCode: 0 } ? Read(asked.StandardOutput) : (null, asked.StandardOutput + asked.StandardError);
            if (known is null)
            {
                return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, "MSBuild cannot read the project: " + problem!.Trim().Replace(directory + Path.DirectorySeparatorChar, "", StringComparison.Ordinal));
            }

            facts = known;
        }

        var (last, unreadable) = LastResult.Find(directory, facts.Settings.GetValueOrDefault("SelvageOutput") is { } own ? Path.Combine(directory, own) : null);
        var (approved, refused) = Approved(Path.Combine(directory, "selvage.required.json"));
        facts = facts with
        {
            Sdk = selected,
            SdkProblem = selected is null ? null : InputLoader.SdkProblem(toolLock, selected),
            LeanInstalled = Toolchain.OwnLake is not null || Toolchain.FindLean(toolLock.LeanToolchain) is not null,
            Last = last,
            ApprovedRules = approved,
            Unreadable = [.. new[] { unreadable, refused }.OfType<string>()],
        };
        return AnswerWriter.Write(json, StatusAnswer.Of(facts, VerifyPipeline.ToolVersion), Text);
    }

    /// <summary>What MSBuild answers to <c>-getProperty</c> and <c>-getItem</c>.</summary>
    public static (ProjectFacts? Facts, string? Problem) Read(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var properties = document.RootElement.GetProperty("Properties").EnumerateObject().Where(p => p.Value.GetString() is { Length: > 0 }).ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
            var items = document.RootElement.GetProperty("Items");
            string? Version(string item) => items.GetProperty(item).EnumerateArray().Where(i => i.GetProperty("Identity").GetString()!.Equals("Selvage.Build", StringComparison.OrdinalIgnoreCase))
                .Select(i => i.TryGetProperty("Version", out var v) ? v.GetString() ?? "" : "").FirstOrDefault();
            var isSdk = properties.GetValueOrDefault("UsingSelvageSdk") == "true";
            var referenced = Version("PackageReference");
            var version = isSdk ? "" : referenced is { Length: > 0 } ? referenced : Version("PackageVersion");
            return (new ProjectFacts
            {
                Frameworks = (properties.GetValueOrDefault("TargetFrameworks") ?? properties.GetValueOrDefault("TargetFramework") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Package = isSdk ? "Selvage.Sdk" : referenced is null ? null : "Selvage.Build", PackageVersion = referenced is null && !isSdk || string.IsNullOrEmpty(version) ? null : version,
                Settings = Settings.Where(properties.ContainsKey).ToDictionary(s => s, s => properties[s], StringComparer.Ordinal),
            }, null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, "it did not answer as expected: " + e.Message);
        }
    }

    private static (int? Rules, string? Problem) Approved(string file)
    {
        try
        {
            return File.Exists(file) ? (EvidenceJson.Read<RequiredSet>(File.ReadAllText(file)).Rules.Count, null) : (null, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, $"selvage.required.json cannot be read: {e.Message}");
        }
    }

    private static string Text(StatusAnswer answer)
    {
        var text = new StringBuilder(answer.Summary).Append('\n');
        foreach (var problem in answer.Problems)
        {
            text.Append("  ").Append(problem).Append('\n');
        }

        text.Append(CultureInfo.InvariantCulture, $"\nFramework  {string.Join(", ", answer.Frameworks)}\nSDK        {answer.Sdk ?? "none"}\nPackage    {answer.Package ?? "none"} {answer.PackageVersion}\nTool       {answer.ToolVersion}\nLean       {(answer.LeanInstalled ? "installed" : "missing")}\n");
        text.Append(CultureInfo.InvariantCulture, $"Approved   {answer.ApprovedRules?.ToString(CultureInfo.InvariantCulture) ?? "none recorded"}\n");
        text.Append("Result     ").Append(answer.LastResult is not { } last ? "none" : last.Outdated ? "outdated" : $"{last.Status}, {last.Rules} rules, {last.Configuration}").Append('\n');
        foreach (var (name, value) in answer.Settings)
        {
            text.Append(name).Append(" = ").Append(value).Append('\n');
        }

        return text.Append('\n').Append(answer.Next!.Text).ToString();
    }
}
