using System.Runtime.InteropServices;

namespace Selvage.Cli;

/// <summary>A signal that is to end Selvage ends the command first, with every tool it has started. Only a command that hands its token on may run here: another one would swallow the signal.</summary>
public static class StopSignal
{
    /// <summary>The first SIGINT or SIGTERM cancels the token of the command, the second one ends the process as without this.</summary>
    /// <param name="ct">Counts like a signal.</param>
    public static async Task<int> RunAsync(Func<CancellationToken, Task<int>> command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Not disposed: a signal can still arrive while the command ends.
        var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = !stop.IsCancellationRequested;
            stop.Cancel();
        }

        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        try
        {
            return await command(stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Console.Error.WriteLine($"Error: {Codes.Stopped}: The command was stopped before it was done, and the tools it had started were ended. It decided nothing.");
            return ExitCodes.TechnicalError;
        }
    }
}
