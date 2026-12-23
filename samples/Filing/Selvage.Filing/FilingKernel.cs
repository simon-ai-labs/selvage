using Selvage.Filing.Encoding;

namespace Selvage.Filing;

/// <summary>The decision kernel reported the error value or an output that cannot be decoded.</summary>
public sealed class FilingKernelException(string message) : InvalidOperationException(message);

/// <summary>
/// The application's only access to the proven decision kernel. Encodes the inputs, calls
/// <c>Filing.Core.Decide</c> and checks for the error value before the output is read.
/// </summary>
public static class FilingKernel
{
    /// <summary>Decides an event. Throws <see cref="FilingKernelException"/> instead of passing on an error value.</summary>
    public static FilingDecision Decide(FilingState state, FilingAction action)
    {
        int output = global::Filing.Core.Decide(FilingCodec.Encode(state), FilingCodec.Encode(action));
        if (output == global::Filing.Core.Error)
        {
            throw new FilingKernelException($"The decision kernel rejected ({state}, {action}) as invalid input.");
        }

        if (!FilingCodec.TryDecodeOutput(output, out var decision))
        {
            throw new FilingKernelException($"The output {output} of the decision kernel is not a valid encoding.");
        }

        return decision;
    }
}
