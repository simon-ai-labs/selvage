namespace Selvage.Backend.Lean;

/// <summary>
/// The constructors of the exceptions that described methods throw, each with its number, its name in .NET and its name in the model (<c>Selvage.Program.Exn</c>). The numbers stand in proofs, so none of them
/// changes, and a new one takes the next number: of two with the same number, the second would take the place of the first.
/// </summary>
public static class DescribedExceptions
{
    /// <summary>What <c>Nullable.Value</c> throws for null, and <c>First</c> if no entry meets the condition.</summary>
    public static ProgramExternal NoValue { get; } = Of(1, "System.InvalidOperationException", "invalidOperation");

    /// <summary>What reading a character behind the end of a string throws.</summary>
    public static ProgramExternal NoCharacter { get; } = Of(2, "System.IndexOutOfRangeException", "indexOutOfRange");

    /// <summary>What <c>ArgumentNullException.ThrowIfNull</c> and the described methods of <c>Enumerable</c> throw for null.</summary>
    public static ProgramExternal NullArgument { get; } = Of(3, "System.ArgumentNullException", "argumentNull");

    /// <summary>What <c>Math.Clamp</c> throws for a minimum above the maximum.</summary>
    public static ProgramExternal WrongBounds { get; } = Of(4, "System.ArgumentException", "argument");

    /// <summary>What a constructor throws that is called for null.</summary>
    public static ProgramExternal NoObject { get; } = Of(5, "System.NullReferenceException", "nullReference");

    /// <summary>What a dictionary throws for a key that is null. It is the exception of <see cref="NullArgument"/> under a second number.</summary>
    public static ProgramExternal NoKey { get; } = Of(6, "System.ArgumentNullException", "argumentNull");

    /// <summary>What the indexer of a dictionary throws for a key that is missing. The model does not name it.</summary>
    public static ProgramExternal MissingKey { get; } = Of(7, "System.Collections.Generic.KeyNotFoundException", "other");

    /// <summary>All of them, by number.</summary>
    public static IReadOnlyList<ProgramExternal> All { get; } = [NoValue, NoCharacter, NullArgument, WrongBounds, NoObject, NoKey, MissingKey];

    private static ProgramExternal Of(int number, string name, string exception)
        => new(SyntheticTokens.Exceptions + number, ExternalKind.Exception, [], null, name + "::.ctor") { Exception = exception };
}
