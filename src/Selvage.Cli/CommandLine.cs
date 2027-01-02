namespace Selvage.Cli;

/// <summary>Chooses the command and turns an unusable argument, and a file that cannot be used, into its diagnostic.</summary>
public static class CommandLine
{
    public static Task<int> RunAsync(string[] args, CancellationToken ct) => RunAsync(args, DispatchAsync, ct);

    /// <param name="args">The arguments as the user gave them.</param>
    /// <param name="dispatch">Runs the command with the arguments behind it.</param>
    public static async Task<int> RunAsync(string[] args, Func<string, string[], CancellationToken, Task<int>> dispatch, CancellationToken ct)
    {
        // Only a request for help and nothing else is answered with success. As the value of an option, or next
        // to other arguments, the word must not turn a verification into a run that checked nothing.
        if (args.Length == 0 || args is [CommandNames.Help or "-h" or "--help"] or [_, "-h" or "--help"])
        {
            Console.Out.WriteLine(HelpText.Usage);
            return args.Length == 0 ? ExitCodes.TechnicalError : 0;
        }

        try
        {
            Toolchain.Prepare();
            return await dispatch(args[0], args[1..], ct).ConfigureAwait(false);
        }
        catch (UsageException e)
        {
            Console.Error.WriteLine($"Error: {Codes.InvalidArguments}: {e.Message}");
            return ExitCodes.TechnicalError;
        }
        catch (RunFileException e)
        {
            Console.Error.WriteLine($"Error: {Codes.ToolFailure}: {e.Message}");
            return ExitCodes.TechnicalError;
        }
    }

    /// <summary>These commands start nothing that has to end with them, so a signal ends them at once. <c>start</c> waits for one after its last question, and the others end with their input or service.</summary>
    private static async Task<int> DispatchAsync(string command, string[] rest, CancellationToken ct) => command switch
    {
        CommandNames.Probe => Prober.RunChild(rest),
        CommandNames.Inspect => InspectCommand.Run(Arguments.Parse(rest)),
        CommandNames.Result => ResultCommand.Run(Arguments.Parse(rest)),
        CommandNames.Guide => GuideCommand.Run(Arguments.Parse(rest)),
        CommandNames.Explain => ExplainCommand.Run(Arguments.Parse(rest)),
        CommandNames.Mcp => await McpCommand.RunAsync(Arguments.Parse(rest)).ConfigureAwait(false),
        CommandNames.Start => await StartCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Live => await LiveCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Lsp => await LiveCommand.ServeEditorAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Version => Version(),
        _ => await StopSignal.RunAsync(stop => RunToolsAsync(command, rest, stop), ct).ConfigureAwait(false),
    };

    /// <summary>The commands that start tools and hand the token on to them.</summary>
    private static async Task<int> RunToolsAsync(string command, string[] rest, CancellationToken ct) => command switch
    {
        CommandNames.OptimisedForm => await OptimisedFormCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Doctor => await DoctorCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Bind => await BindCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.EmitLean => await EmitLeanCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        "build-verify" when rest is ["debug" or "release", ..] => await BuildPolicy.RunAsync(rest[0], rest[1..], ct).ConfigureAwait(false),
        "publish-open" => await BuildPolicy.RunAsync("publish", rest, ct).ConfigureAwait(false),
        CommandNames.Verify => await VerifyPipeline.RunAsync(PipelineOptions.Read(Arguments.Parse(rest)), ct).ConfigureAwait(false),
        CommandNames.Prove => await ProveCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Check => await Decision.DecideAsync(PipelineOptions.Read(Arguments.Parse(rest)), ct).ConfigureAwait(false),
        CommandNames.Accept => await VerifyPipeline.AcceptAsync(PipelineOptions.Read(Arguments.Parse(rest)), ct).ConfigureAwait(false),
        CommandNames.Approve => await VerifyPipeline.ApproveAsync(PipelineOptions.Read(Arguments.Parse(rest)), ct).ConfigureAwait(false),
        CommandNames.Candidates => await CandidatesCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Status => await StatusCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Method => await MethodCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Catalog => await CatalogCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Setup => await SetupCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        CommandNames.Init => await InitCommand.RunAsync(Arguments.Parse(rest), ct).ConfigureAwait(false),
        _ => Unknown(command),
    };

    private static int Version()
    {
        Console.Out.WriteLine("selvage " + VerifyPipeline.ToolVersion);
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Error: {Codes.InvalidArguments}: Unknown command '{command}'.\n\n{HelpText.Usage}");
        return ExitCodes.TechnicalError;
    }
}
