namespace Selvage.Cli.Pipeline;

/// <summary>Only the build and delivery commands consult the nearest file. Each setting defaults to error.</summary>
public sealed record BuildPolicy(string? FileName, bool Debug, bool Release, bool Publish)
{
    public static BuildPolicy Read(string directory)
    {
        for (var parent = new DirectoryInfo(directory); parent is not null; parent = parent.Parent)
        {
            var path = Path.Join(parent.FullName, "selvage.config");
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { AllowDuplicateProperties = false });
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new JsonException("Expected an object.");
                }

                var warnings = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in document.RootElement.EnumerateObject())
                {
                    if (item.Name is not ("debug" or "release" or "publish"))
                    {
                        throw new JsonException($"Unknown setting '{item.Name}'.");
                    }

                    if (item.Value.ValueKind != JsonValueKind.String || item.Value.GetString() is not ("error" or "warning"))
                    {
                        throw new JsonException($"Expected 'error' or 'warning' for '{item.Name}'.");
                    }

                    if (item.Value.ValueEquals("warning"))
                    {
                        warnings.Add(item.Name);
                    }
                }

                return new(path, warnings.Contains("debug"), warnings.Contains("release"), warnings.Contains("publish"));
            }
            catch (FileNotFoundException)
            {
                // Only absence allows the parent to decide.
            }
            catch (JsonException e)
            {
                throw new JsonException($"{path}: {e.Message}", e);
            }
        }

        return new(null, false, false, false);
    }

    public static async Task<int> RunAsync(string mode, string[] arguments)
    {
        BuildPolicy policy;
        try
        {
            policy = Read(Environment.CurrentDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Selvage: error SEL4031: Cannot read selvage.config. {e.Message.ReplaceLineEndings(" ")}");
            return ExitCodes.TechnicalError;
        }

        if (mode == "publish")
        {
            if (policy.Publish)
            {
                Console.WriteLine($"Selvage: {policy.FileName} permits delivery with open rules.");
                return 0;
            }

            return ExitCodes.TechnicalError;
        }

        var a = Arguments.Parse(arguments);
        var (ask, sdk) = (a.Flag(OptionNames.IfPrepared), a.Single(OptionNames.Sdk));
        var options = PipelineOptions.Read(a);
        if (ask && (await Preparation.LockAsync(options.LockPath, sdk).ConfigureAwait(false)).Refused is { Length: > 0 } refused)
        {
            BuildMessages.WriteLoadErrors(options, [$"{Codes.ToolchainMismatch}: {refused}"]);
            return ExitCodes.TechnicalError;
        }

        return await VerifyPipeline.RunAsync(options with
        {
            AsksForLean = ask,
            WarningFile = (mode == "release" ? policy.Release : policy.Debug) ? policy.FileName : null,
        }).ConfigureAwait(false);
    }

    public static bool CanWarn(ResultDocument result, string run)
        => !result.Released && result.Problems.Count == 0 && result.Results.Any(r => r.Status != ResultStatus.Proven)
            && result.Results.All(r => r.Run == run && r.Subject is not null && (r.Status, r.Code) is
                (ResultStatus.Proven, _) or
                (ResultStatus.Refuted, Codes.Refuted or Codes.ExampleViolated) or
                (ResultStatus.Unknown, Codes.ProofOpen or Codes.ProofResourceLimit or Codes.ClassRuleOpen) or
                (ResultStatus.Unsupported, Codes.UnsupportedExtraction));
}
