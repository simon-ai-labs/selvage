namespace Selvage.Cli;

/// <summary>
/// The user gave an argument that cannot be used. The command line turns it into SEL4022, and nothing else: an <see cref="ArgumentException"/> can also
/// come from a mistake in the tool, so this one does not derive from it.
/// </summary>
public sealed class UsageException(string message) : Exception(message);
