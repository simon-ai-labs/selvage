using Selvage.Cli.Answers;

namespace Selvage.Cli.Commands;

/// <summary>Says whether Selvage can be used in a project and what is set up. MSBuild only evaluates the project for it; no target runs and nothing is written. .NET looks for the SDK from the current directory upwards, and a <c>global.json</c> of the repository can name one of its own. So everything here runs in a directory of its own, with what that file says about the version alone.</summary>
public static class StatusCommand
{
    private const string GlobalJson = "global.json";

    private static readonly string[] Settings = ["SelvageHints", "SelvageReuseProofs", "SelvageTimeoutSeconds", Required, "SelvageSecondKernel", "SelvageLeanArchive", "SelvageSkill", "SelvageOutput"];

    private const string Required = "SelvageRequired";

    /// <summary>An item and no property. It is shown with the settings.</summary>
    private const string RuleProjects = "SelvageProject";

    private const string Profile = "SelvageProfile";

    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var json = AnswerWriter.IsJson(a);
        var project = Path.GetFullPath(a.RequiredPath(OptionNames.Project));
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        a.RejectUnused();

        var read = await ToolchainLockFile.ReadAsync(lockPath, ct).ConfigureAwait(false);
        if (read.Lock is not { } toolLock || InputLoader.LockProblem(toolLock) is not null)
        {
            return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.ToolchainMismatch, read.Lock is { } unusable ? InputLoader.LockProblem(unusable)! : read.Message);
        }

        if (!File.Exists(project))
        {
            return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, $"The project '{Path.GetFileName(project)}' was not found.");
        }

        var directory = Path.GetDirectoryName(project)!;
        string? globalJson;
        try
        {
            globalJson = NearestGlobalJson(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, $"The {GlobalJson} cannot be read: {e.Message}");
        }

        var (wish, namesSdks) = SdkWish(globalJson);
        var (selected, known, problem) = await AskAsync(project, wish, ct).ConfigureAwait(false);
        if (problem is not null)
        {
            return AnswerWriter.Fail(json, StatusAnswer.ToolName, AnswerScope.Project, Codes.CatalogInvalid, "MSBuild cannot read the project: " + problem.Trim().Replace(directory + Path.DirectorySeparatorChar, "", StringComparison.Ordinal));
        }

        var facts = known ?? new ProjectFacts();
        var (last, unreadable) = LastResult.Find(project);
        var (approved, refused) = Approved(project, facts);
        facts = facts with
        {
            Sdk = selected,
            SdkProblem = selected is not null ? InputLoader.SdkProblem(toolLock, selected)
                : namesSdks ? "No installed .NET SDK fits the global.json. The ones it names itself (sdk.paths) are not started for this answer."
                : null,
            LeanInstalled = Toolchain.OwnLake is not null || Toolchain.FindLean(toolLock.LeanToolchain) is not null,
            Last = last,
            ApprovedRules = approved,
            Unreadable = [.. new[] { unreadable, refused }.OfType<string>()],
        };
        return AnswerWriter.Write(json, StatusAnswer.Of(facts, VerifyPipeline.ToolVersion), Text);
    }

    /// <summary>The version of the SDK and what the project says, or why MSBuild cannot read it. Without an SDK there is neither.</summary>
    private static async Task<(string? Sdk, ProjectFacts? Facts, string? Problem)> AskAsync(string project, string wish, CancellationToken ct)
    {
        var apart = Directory.CreateTempSubdirectory("selvage-status-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(apart, GlobalJson), wish, ct).ConfigureAwait(false);
            var sdk = await ProcessRunner.RunAsync(Tools.Dotnet, ["--version"], apart, TimeSpan.FromMinutes(1), null, ct).ConfigureAwait(false);
            if (sdk is not { Started: true, ExitCode: 0 })
            {
                return (null, null, null);
            }

            var asked = await ProcessRunner.RunAsync(Tools.Dotnet,
                ["msbuild", project, "-nologo", "-noAutoResponse", "-nodeReuse:false", "-getProperty:" + string.Join(',', Settings.Concat(["TargetFramework", "TargetFrameworks", "UsingSelvageSdk", Profile])), "-getItem:PackageReference,PackageVersion," + RuleProjects],
                apart, TimeSpan.FromMinutes(5), null, ct).ConfigureAwait(false);
            var (facts, problem) = asked is { Started: true, ExitCode: 0 } ? Read(asked.StandardOutput) : (null, asked.StandardOutput + asked.StandardError);
            return (sdk.StandardOutput.Trim(), facts, facts is null ? problem ?? "" : null);
        }
        finally
        {
            Directory.Delete(apart, recursive: true);
        }
    }

    private static string? NearestGlobalJson(string directory)
    {
        for (var at = directory; at is not null; at = Path.GetDirectoryName(at))
        {
            var file = Path.Combine(at, GlobalJson);
            if (File.Exists(file))
            {
                return File.ReadAllText(file);
            }
        }

        return null;
    }

    /// <summary>
    /// What a <c>global.json</c> says about the version of the SDK, as a file of its own, and whether it also names directories with SDKs (<c>sdk.paths</c>). Those are left out: .NET would start what lies there. Only what is known to be harmless is
    /// taken over, so a further setting cannot do the same. .NET ignores a file it cannot read, and so does this.
    /// </summary>
    public static (string Text, bool NamesSdks) SdkWish(string? globalJson)
    {
        var wish = new JsonObject();
        var namesSdks = false;
        try
        {
            using var document = JsonDocument.Parse(globalJson ?? "{}", new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("sdk", out var sdk) && sdk.ValueKind == JsonValueKind.Object)
            {
                namesSdks = sdk.TryGetProperty("paths", out _);
                foreach (var name in new[] { "version", "rollForward" })
                {
                    if (sdk.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                    {
                        wish[name] = value.GetString();
                    }
                }

                if (sdk.TryGetProperty("allowPrerelease", out var allowed) && allowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    wish["allowPrerelease"] = allowed.GetBoolean();
                }
            }
        }
        catch (JsonException)
        {
            return ("{}", false);
        }

        return (new JsonObject { ["sdk"] = wish }.ToJsonString(), namesSdks);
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
            var ruleProjects = items.TryGetProperty(RuleProjects, out var others) ? others.EnumerateArray().ToList() : [];
            if (ruleProjects.Count > 0)
            {
                properties[RuleProjects] = string.Join(';', ruleProjects.Select(p => p.GetProperty("Identity").GetString()));
            }

            return (new ProjectFacts
            {
                Frameworks = (properties.GetValueOrDefault("TargetFrameworks") ?? properties.GetValueOrDefault("TargetFramework") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Package = isSdk ? "Selvage.Sdk" : referenced is null ? null : "Selvage.Build", PackageVersion = referenced is null && !isSdk || string.IsNullOrEmpty(version) ? null : version,
                Profile = properties.GetValueOrDefault(Profile), RuleProjects = [.. ruleProjects.Select(p => p.GetProperty("FullPath").GetString()!)],
                Settings = Settings.Append(RuleProjects).Where(properties.ContainsKey).ToDictionary(s => s, s => properties[s], StringComparer.Ordinal),
            }, null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, "it did not answer as expected: " + e.Message);
        }
    }

    /// <summary>The rules in the files that a build compares. A file that the build refuses approves nothing here either.</summary>
    private static (int? Rules, string? Problem) Approved(string project, ProjectFacts facts)
    {
        var directory = Path.GetDirectoryName(project)!;
        int? rules = null;
        foreach (var file in ApprovedContracts.Files(facts.Settings.GetValueOrDefault(Required) is { } named ? Path.GetFullPath(Path.Combine(directory, named)) : null, [project, .. facts.RuleProjects]))
        {
            var name = ForecastPlace.Relative(directory, file);
            try
            {
                var (set, problem) = ApprovedContracts.Read(File.ReadAllText(file), name, facts.Profile ?? Defaults.Profile);
                if (set is null)
                {
                    return (null, problem);
                }

                rules = (rules ?? 0) + set.Rules.Count;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return (null, $"The approved rules '{name}' were not found.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return (null, $"The approved rules '{name}' cannot be read: {e.Message}");
            }
        }

        return (rules, null);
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
