namespace Selvage.Cli.Commands;

/// <summary>Compares the tools of this machine and the proof package with the toolchain lock.</summary>
public static class DoctorCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var lockPath = ToolchainLockFile.Choose(a, AppContext.BaseDirectory);
        // The full path, as verify takes it: Lean started behind a link followed by ".." would be asked in another directory than the one checked below.
        var proofRoot = a.SinglePath(OptionNames.Proofs) is { } named ? Path.GetFullPath(named) : null;
        var lake = a.Single(OptionNames.Lake) ?? Toolchain.Lake;
        a.RejectUnused();

        var ok = true;
        void Line(bool good, string text)
        {
            ok &= good;
            Console.Out.WriteLine((good ? "  ok       " : "  MISSING  ") + text);
        }

        var read = await ToolchainLockFile.ReadAsync(lockPath, ct).ConfigureAwait(false);
        var toolLock = read.Lock;
        if (toolLock is not null)
        {
            Line(true, $"Toolchain lock read: {toolLock.LeanToolchain}, .NET SDK {toolLock.VerifierSdk.Version}");
            if (InputLoader.LockProblem(toolLock) is { } problem)
            {
                Line(false, problem);
            }

            Toolchain.UseLean(toolLock.LeanToolchain);
        }
        else
        {
            Line(false, "Toolchain lock is not readable: " + read.Failure);
        }

        // The SDK that a build started here would use (global.json decides). That the right one is installed
        // somewhere is not enough.
        var sdk = await ProcessRunner.RunAsync(Tools.Dotnet, ["--version"], null, TimeSpan.FromMinutes(1), null, ct).ConfigureAwait(false);
        var selected = sdk.ExitCode == 0 ? sdk.StandardOutput.Trim() : null;
        var refused = toolLock is not null && !toolLock.VerifierSdk.Accepts(selected);

        var package = proofRoot is not null && Directory.Exists(proofRoot);

        // A proof package names its toolchain itself. Without one the pinned toolchain is asked for:
        // the setup installs it without making it the default of elan.
        var pinned = !package && toolLock is not null ? new Dictionary<string, string?> { [EnvironmentVariables.ElanToolchain] = toolLock.LeanToolchain } : null;
        // With an SDK that is refused anyway Lean is not asked: elan would fetch the toolchain first.
        var runner = new LeanRunner(lake, TimeSpan.FromMinutes(1), pinned);
        var lean = refused ? new ToolCall<string>(ToolOutcome.NotFound, null, "Lean is not looked for until the selected .NET SDK is one that the toolchain lock admits.", null)
            : await runner.ToolchainAsync(package ? proofRoot! : Directory.GetCurrentDirectory(), ct).ConfigureAwait(false);
        if (lean.Value is null)
        {
            Line(false, lean.Diagnostic);
        }
        else if (toolLock is not null)
        {
            Line(lean.Value == toolLock.LeanToolchain, $"Lean toolchain {lean.Value} (pinned {toolLock.LeanToolchain})");
        }
        else
        {
            Line(true, $"Lean toolchain {lean.Value} found");
        }

        if (toolLock is not null)
        {
            Line(!refused, $".NET SDK {toolLock.VerifierSdk.Version} for the verifier, rollForward {toolLock.VerifierSdk.RollForward} (selected here: {selected ?? "none"})"
                + (refused ? ". " + InputLoader.SdkAdvice(toolLock) : ""));
        }

        if (proofRoot is not null && !package)
        {
            Line(false, "proof directory present (otherwise: 'selvage init')");
        }
        else if (proofRoot is { } proofs)
        {
            Line(File.Exists(Path.Combine(proofs, "lakefile.toml")), "proofs/lakefile.toml present");
            var ((hasLibrary, violations), unreadable) = ProofDirectory.AskProofs(proofs, root => (ProofWorkspace.HasLibrary(root, ProofWorkspace.DefaultLibrary), ProofPolicy.Check(root)));
            if (unreadable is not null)
            {
                Line(false, unreadable);
            }
            else
            {
                Line(hasLibrary, ProofWorkspace.Description(ProofWorkspace.DefaultLibrary));
                Line(violations.Count == 0, violations.Count == 0 ? "Source rules of the proof modules observed" : $"{violations[0].File}:{violations[0].Line}: {violations[0].Message}");
            }
        }

        // Compiled when the first rule is proven; until then nothing is missing.
        var library = ProofWorkspace.DefaultLibrary;
        if (proofRoot is null && ProofWorkspace.Brings(library) && ProofWorkspace.SharedRoot(library, null) is var shared && Directory.Exists(shared))
        {
            var (other, unreadable) = ProofDirectory.AskProofs(shared, root => SharedLibrary.Difference(root, library));
            Line(other is null && unreadable is null, unreadable ?? (other is null ? $"Compiled proof library of this version in {shared}" : $"'{other}' in {shared} is not the file that belongs there; the next proof compiles the library again, or 'selvage init' does it now"));
        }

        Console.Out.WriteLine(ok ? "Environment complete." : "Environment incomplete; verification runs would end with SEL4009, SEL4010, SEL4011 or SEL4029.");
        return ok ? 0 : ExitCodes.TechnicalError;
    }
}
