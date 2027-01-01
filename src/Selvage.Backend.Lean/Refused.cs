namespace Selvage.Backend.Lean;

/// <summary>Ends the reading of a program at something a table could not state exactly. <see cref="ProgramExtractor"/> turns it into the reason of the extraction; it never leaves it.</summary>
internal sealed class Refused(string reason) : Exception(reason);
