namespace Selvage.Backend.Lean;

/// <summary>Ends the reading of a program at something a table could not state exactly. <see cref="ProgramExtractor"/> turns it into the reason of the extraction; it never leaves it.</summary>
/// <param name="offset">The instruction that the reason is about, where that is not the one the reader is at.</param>
internal sealed class Refused(string reason, int? offset = null) : Exception(reason)
{
    public int? Offset { get; } = offset;

    /// <summary>The opcode that the model does not have, if that is the reason.</summary>
    public int? Opcode { get; init; }

    /// <summary>Refuses a row of the metadata with a flag the model does not know.</summary>
    public static void IfUnknown(int flags, string name)
    {
        if (ProgramExtractor.Unknown(flags, name) is { } reason)
        {
            throw new Refused(reason);
        }
    }
}
