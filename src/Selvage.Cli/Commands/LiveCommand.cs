using Selvage.Cli.Live;
using Selvage.Cli.Lsp;

namespace Selvage.Cli.Commands;

/// <summary>Starts, asks and stops the service that verifies edits, and runs it (<c>live serve</c>, for the tool itself).</summary>
public static class LiveCommand
{
    public const string Start = "start";
    public const string Status = "status";
    public const string Stop = "stop";
    public const string Verify = "verify";
    public const string Purge = "purge";
    public const string Serve = "serve";

    /// <summary>A service that nobody asks for so long ends itself.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(15);

    /// <summary>How long a started service may take until it answers.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public static async Task<int> RunAsync(Arguments a, CancellationToken ct = default)
    {
        var action = a.Positional(0);
        var project = action == Verify ? Path.GetFullPath(a.RequiredPath(OptionNames.Project)) : null;
        var trusted = action == Verify && a.Flag(OptionNames.Trust);
        a.RejectUnused();
        if (action is not (Start or Status or Stop or Verify or Purge or Serve))
        {
            throw new UsageException($"live expects {Start}, {Status}, {Stop}, {Verify} or {Purge}: '{action}'.");
        }

        if (action == Purge)
        {
            var (entries, _) = ProofStore.Trim(Toolchain.Home, 0);
            Console.Out.WriteLine(entries == 0 ? "The local proof store is empty. The next build proves everything anew that selvage.proofs.json does not name." : $"{entries} entries could not be deleted.");
            return entries == 0 ? ExitCodes.Fulfilled : ExitCodes.TechnicalError;
        }

        var (endpoint, problem) = LiveEndpoint.In(Toolchain.Home, VerifyPipeline.ToolVersion);
        if (endpoint is null)
        {
            return Unavailable(problem);
        }

        if (action == Serve)
        {
            return await ServeAsync(endpoint, ct).ConfigureAwait(false);
        }

        var (client, unreachable) = await LiveClient.ConnectAsync(endpoint, action is Start or Verify ? StartService : null, Patience, ct).ConfigureAwait(false);
        if (client is null)
        {
            if (action is Start or Verify)
            {
                return Unavailable(unreachable);
            }

            Console.Out.WriteLine("The service for the verification of edits does not run.");
            return ExitCodes.Fulfilled;
        }

        await using (client.ConfigureAwait(false))
        {
            try
            {
                return action switch
                {
                    Verify => await VerifyAsync(client, project!, trusted, ct).ConfigureAwait(false),
                    Stop => await StopAsync(client, ct).ConfigureAwait(false),
                    _ => await StatusAsync(client, ct).ConfigureAwait(false),
                };
            }
            catch (Exception e) when (e is IOException or ProtocolException)
            {
                return Unavailable(e.Message);
            }
        }
    }

    /// <summary><c>selvage lsp</c>: the language server on the standard streams. It starts the service with the first change that it has to verify.</summary>
    public static async Task<int> ServeEditorAsync(Arguments a, CancellationToken ct = default)
    {
        var trusted = a.Flag(OptionNames.Trust);
        _ = a.Flag("stdio");
        a.RejectUnused();
        var output = Console.OpenStandardOutput();

        // Whatever else writes to the console would break the protocol.
        Console.SetOut(TextWriter.Null);
        return await LspServer.RunAsync(Console.OpenStandardInput(), output, Console.Error, trusted, async stop =>
        {
            var (endpoint, problem) = LiveEndpoint.In(Toolchain.Home, VerifyPipeline.ToolVersion);
            return endpoint is null ? (null, problem) : await LiveClient.ConnectAsync(endpoint, StartService, Patience, stop).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private static int Unavailable(string? problem)
    {
        Console.Error.WriteLine($"Error: {Codes.LiveUnavailable}: {problem}");
        return ExitCodes.TechnicalError;
    }

    private static async Task<int> StatusAsync(LiveClient client, CancellationToken ct)
    {
        await client.SendAsync(new LiveRequest.Status(Status), ct).ConfigureAwait(false);
        if (await client.ReceiveAsync(ct).ConfigureAwait(false) is not LiveEvent.Status { Now: var status })
        {
            return Unavailable("The service ended.");
        }

        Console.Out.Write(EvidenceJson.Write(status));
        return ExitCodes.Fulfilled;
    }

    private static async Task<int> StopAsync(LiveClient client, CancellationToken ct)
    {
        await client.SendAsync(new LiveRequest.Shutdown(Stop), ct).ConfigureAwait(false);

        // It closes the connection as the last thing: the processes of its jobs are gone then, and the next service can take the lock.
        while (await client.ReceiveAsync(ct).ConfigureAwait(false) is not null)
        {
        }

        Console.Out.WriteLine("The service for the verification of edits was stopped.");
        return ExitCodes.Fulfilled;
    }

    /// <summary>Verifies the files as they are on the disk, in the way an editor does. The exit code is the one of a build.</summary>
    private static async Task<int> VerifyAsync(LiveClient client, string project, bool trusted, CancellationToken ct)
    {
        await client.SendAsync(new LiveRequest.Submit(Verify, project, new Dictionary<string, string>(), trusted), ct).ConfigureAwait(false);
        IReadOnlyList<LiveRule> rules = [];
        while (await client.ReceiveAsync(ct).ConfigureAwait(false) is { } said)
        {
            var exit = said switch
            {
                LiveEvent.Verdict verdict => Remember(verdict.Rules),
                LiveEvent.Done { Outcome: LiveOutcome.Judged } judged => Judged(rules, judged.Prepared),
                LiveEvent.Done done => Unavailable(done.Text is null ? $"The verification ended without a verdict: {done.Outcome}." : done.Code is null ? done.Text : $"{done.Code}: {done.Text}"),
                LiveEvent.Error error => Unavailable(error.Text),
                LiveEvent.Hello or LiveEvent.Progress or LiveEvent.Status or LiveEvent.Stopping => (int?)null,
            };
            if (exit is { } code)
            {
                return code;
            }
        }

        return Unavailable("The service ended before it had a verdict.");

        int? Remember(IReadOnlyList<LiveRule> heard)
        {
            rules = heard;
            return null;
        }
    }

    private static int Judged(IReadOnlyList<LiveRule> rules, int? prepared)
    {
        foreach (var message in rules.SelectMany(r => r.Messages))
        {
            Console.Out.WriteLine($"{message.Origin}: {(message.IsHint ? "message" : "error")} {message.Code}: {message.Text}");
        }

        Console.Out.WriteLine($"Selvage: {rules.Count(r => r.Status == ResultStatus.Proven)} of {rules.Count} rules are proven for this state of the files; {prepared} proofs are prepared. Only a build confirms them.");
        return ExitCodes.From(rules.Select(r => r.Status));
    }

    /// <summary>Starts this tool once more as the service, without a window and without the streams of this process, which can belong to an editor.</summary>
    internal static string? StartService()
    {
        var own = typeof(LiveCommand).Assembly.Location;
        var host = Environment.ProcessPath is { } path && Path.GetFileNameWithoutExtension(path).Equals(Tools.Dotnet, StringComparison.OrdinalIgnoreCase) ? path : Tools.Dotnet;
        var start = new ProcessStartInfo(host, [own, CommandNames.Live, Serve])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Toolchain.Home,
            // On Windows the service would otherwise hold the output of its caller open, and whoever reads that to its end would wait until the service ends.
            InheritedHandles = [],
        };
        try
        {
            using var service = Process.Start(start)!;
            service.StandardInput.Close();
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return e.Message;
        }
    }

    private static async Task<int> ServeAsync(LiveEndpoint endpoint, CancellationToken ct)
    {
        // Nobody reads the streams of the service. What ends it unexpectedly is found here.
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => File.WriteAllText(endpoint.Crash, e.ExceptionObject.ToString());

        var verifier = new LiveVerifier(Toolchain.Home, endpoint.Work);
        var server = new LiveServer(endpoint, verifier.RunAsync, load => new LiveStatus
        {
            Process = Environment.ProcessId, Clients = load.Clients, Waiting = load.Waiting, Running = load.Running, Started = load.Started, Judged = load.Judged, Cancelled = load.Cancelled, Superseded = load.Superseded,
            MemoryBytes = Environment.WorkingSet,
            Projects = verifier.Projects, FreshProofs = verifier.FreshProofs, KeptProofs = verifier.KeptProofs, StoredProofs = verifier.StoredProofs, ParsedFiles = verifier.ParsedFiles,
            LeanStarts = ProcessRunner.Starts("lean") + ProcessRunner.Starts(Tools.Lake), ProbeStarts = ProcessRunner.Starts(Tools.Dotnet),
        }, token => Task.Delay(Idle, token));
        await server.RunAsync(ct).ConfigureAwait(false);
        return ExitCodes.Fulfilled;
    }
}
