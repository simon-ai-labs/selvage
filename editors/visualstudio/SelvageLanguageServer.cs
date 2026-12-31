using System.Diagnostics;
using System.IO.Pipelines;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.LanguageServer;
using Microsoft.VisualStudio.RpcContracts.LanguageServerProvider;
using Microsoft.VisualStudio.ProjectSystem.Query;
using Nerdbank.Streams;

namespace Selvage.VisualStudio;

/// <summary>Starts <c>selvage lsp</c> for C# documents. It decides nothing about a rule.</summary>
[VisualStudioContribution]
internal sealed class SelvageLanguageServer : LanguageServerProvider
{
    /// <summary>The command line of the tool. It is a variable of the user and not of a solution, which must not name the program that runs.</summary>
    private const string Command = "SELVAGE_LSP_COMMAND";

    /// <summary>With the value 1 the solutions that are opened are trusted. Visual Studio does not tell an extension what the user answered when it asked.</summary>
    private const string Trust = "SELVAGE_LSP_TRUST";

    public override LanguageServerProviderConfiguration LanguageServerProviderConfiguration => new("%Selvage.LanguageServer%", new[] { DocumentFilter.FromDocumentType("CSharp") });

    public override async Task<IDuplexPipe?> CreateServerConnectionAsync(CancellationToken cancellationToken)
    {
        var command = Environment.GetEnvironmentVariable(Command) is { Length: > 0 } own ? own : "dotnet selvage";
        var parts = command.Split(' ', 2);
        // The local tool is found from the directory of the solution.
        var solution = (await Extensibility.Workspaces().QuerySolutionAsync(s => s.With(p => p.Path), cancellationToken)).FirstOrDefault()?.Path;
        var start = new ProcessStartInfo(parts[0], $"{(parts.Length == 2 ? parts[1] : "")} lsp --stdio{(Environment.GetEnvironmentVariable(Trust) == "1" ? " --trust" : "")}")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(solution) ?? "",
        };
        try
        {
            var process = Process.Start(start)!;
            return new DuplexPipe(PipeReader.Create(process.StandardOutput.BaseStream), PipeWriter.Create(process.StandardInput.BaseStream));
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Trace.WriteLine($"Selvage: '{command}' cannot be started. {e.Message}");
            return null;
        }
    }

    public override Task OnServerInitializationResultAsync(ServerInitializationResult serverInitializationResult, LanguageServerInitializationFailureInfo? initializationFailureInfo, CancellationToken cancellationToken)
    {
        if (serverInitializationResult == ServerInitializationResult.Failed)
        {
            // It is not asked again for this session. The build goes on without it.
            Enabled = false;
        }

        return base.OnServerInitializationResultAsync(serverInitializationResult, initializationFailureInfo, cancellationToken);
    }
}
