using System.IO.Pipelines;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Selvage.Cli.Mcp;

namespace Selvage.Cli.Commands;

/// <summary>Gives an assistant the commands as tools of a local MCP server (ADR-69), or enters this server in <c>.mcp.json</c>.</summary>
public static class McpCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var configure = a.Flag(OptionNames.Configure);
        var directory = Path.GetFullPath(a.SinglePath(OptionNames.Root) ?? ".");
        var lockPath = configure || a.SinglePath(OptionNames.Lock) is not { } named ? null : Path.GetFullPath(named);
        a.RejectUnused();
        if (!Directory.Exists(directory))
        {
            throw new UsageException($"The directory '{directory}' of --root was not found.");
        }

        if (configure)
        {
            return Configure(directory);
        }

        var input = Console.OpenStandardInput();
        var output = Console.OpenStandardOutput();
        await using (input.ConfigureAwait(false))
        await using (output.ConfigureAwait(false))
        {
            await ServeAsync(input, output, new ProjectRoot(directory), lockPath, (arguments, ct) => StartAsync(arguments, directory, ct)).ConfigureAwait(false);
        }

        return ExitCodes.Fulfilled;
    }

    /// <summary>Answers until the client closes the input. Then every command that still runs is ended with everything it started.</summary>
    public static async Task ServeAsync(Stream input, Stream output, ProjectRoot root, string? lockPath, Func<IReadOnlyList<string>, CancellationToken, Task<ProcessResult>> run)
    {
        // Not disposed: if the server fails, PassAsync goes on until the input ends, and cancels it then.
        var closed = new CancellationTokenSource();
        using var calls = new ToolCalls(root, lockPath, run);
        var running = new ConcurrentDictionary<Task, bool>();
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "selvage", Version = VerifyPipeline.ToolVersion },
            ServerInstructions = ToolCatalog.Instructions,
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. ToolCatalog.All.Select(ToolCatalog.Describe)] }),
                CallToolHandler = async (request, ct) =>
                {
                    var tool = ToolCatalog.All.FirstOrDefault(t => t.Name == request.Params.Name) ?? throw new McpProtocolException($"There is no tool '{request.Params.Name}'.", McpErrorCode.InvalidParams);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, closed.Token);
                    var call = calls.CallAsync(tool, request.Params.Arguments, either.Token);
                    running[call] = true;
                    try
                    {
                        return await call.ConfigureAwait(false);
                    }
                    finally
                    {
                        running.TryRemove(call, out var _);
                    }
                },
            },
        };
        // The SDK lets a call finish after the input has ended. The end is therefore noticed here, where the bytes pass.
        var passed = new Pipe();
        var passing = PassAsync(input, passed.Writer, closed.CancelAsync);
        var transport = new StreamServerTransport(passed.Reader.AsStream(), output, "selvage");
        await using (transport.ConfigureAwait(false))
        {
            var server = McpServer.Create(transport, options);
            await using (server.ConfigureAwait(false))
            {
                await server.RunAsync(CancellationToken.None).ConfigureAwait(false);
                await Task.WhenAll(running.Keys).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        // An input that failed for another reason than its end is an error of this process.
        await passing.ConfigureAwait(false);
    }

    private static async Task PassAsync(Stream input, PipeWriter passed, Func<Task> ended)
    {
        try
        {
            await input.CopyToAsync(passed).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // An input that can no longer be read has ended.
        }
        finally
        {
            // Whatever went wrong: without its end the server would wait for the next message forever.
            await ended().ConfigureAwait(false);
            await passed.CompleteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>One process for each command. The commands write to the console and change the search path of their process; both would be wrong in here.</summary>
    private static Task<ProcessResult> StartAsync(IReadOnlyList<string> arguments, string directory, CancellationToken ct)
        => ProcessRunner.RunAsync(Prober.Host, ["exec", "--roll-forward", "LatestMajor", Prober.Self, .. arguments], directory, Timeout.InfiniteTimeSpan, null, ct);

    private static int Configure(string directory)
    {
        var file = Path.Combine(directory, McpConfiguration.FileName);
        try
        {
            var text = McpConfiguration.Complete(File.Exists(file) ? File.ReadAllText(file) : null);
            if (text is null)
            {
                Console.Out.WriteLine($"{McpConfiguration.FileName} has an entry selvage already. It was not changed.");
                return ExitCodes.Fulfilled;
            }

            File.WriteAllText(file, text);
            Console.Out.Write($"Written to {McpConfiguration.FileName}:\n\n{text}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new UsageException($"{McpConfiguration.FileName} was not changed: {e.Message.TrimEnd('.')}.");
        }

        var hasManifest = File.Exists(Path.Combine(directory, ".config", "dotnet-tools.json")) || File.Exists(Path.Combine(directory, "dotnet-tools.json"));
        Console.Out.Write(hasManifest ? "" : "There is no tool manifest here. The entry needs one: dotnet new tool-manifest, then dotnet tool install selvage.\n");
        return ExitCodes.Fulfilled;
    }
}
