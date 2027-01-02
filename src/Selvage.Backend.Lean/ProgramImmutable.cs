namespace Selvage.Backend.Lean;

/// <summary>
/// The <c>ImmutableArray</c> of .NET (ADR-77). It is a struct with one field, the array, and no member changes it. In the model the value is the reference to that array, and the one of <c>default</c>, which has
/// none, is null. Its members are described as IL on the array; they end in the <c>NullReferenceException</c> of that reference, as in .NET (sources of the runtime: ImmutableArray_1.Minimal.cs). <see cref="ProgramPaths"/>
/// keeps the value apart from an array: nothing but these members takes it.
/// </summary>
public static class ProgramImmutable
{
    /// <summary>The class that has the members. It has no objects; Lean reads the address a member is called on because of it.</summary>
    public const int Class = SyntheticTokens.Immutables;

    private const string Name = "System.Collections.Immutable.ImmutableArray";

    /// <summary>The line of the table for <see cref="Class"/>.</summary>
    public static ProgramClass Row { get; } = new(Class, [Class], true, Name);

    /// <summary>What a member does, or null for one that is not described.</summary>
    /// <param name="self">The type with its entries.</param>
    /// <param name="entry">The type of an entry as the program names it.</param>
    /// <param name="signature">The member with the type arguments in the place of the type parameters.</param>
    /// <param name="isValue">Whether the entries are structs. What the array holds is a reference for the model, and <see cref="ProgramPaths"/> takes no reference from it for a struct.</param>
    public static ProgramMethod? Member(int token, string name, ProgramKind self, ProgramKind entry, MethodSignature<ProgramKind> signature, bool isValue = false)
    {
        var (isInstance, parameters, returns) = (signature.Header.IsInstance, signature.ParameterTypes, signature.ReturnType);
        return (name, isInstance, parameters.Length) switch
        {
            // ldarg.0, ldlen, conv.i4, ret
            ("get_Length", true, 0) when returns == ProgramKind.Int32 => Described(ProgramKind.Int32, 0x02, 0x8E, 0x69, 0x2A),
            // ldarg.0, ldlen, conv.i4, ldc.i4.0, ceq, ret
            ("get_IsEmpty", true, 0) when returns == ProgramKind.Bool => Described(ProgramKind.Bool, 0x02, 0x8E, 0x69, 0x16, 0xFE, 0x01, 0x2A),
            // ldarg.0, ldnull, ceq, ret
            ("get_IsDefault", true, 0) when returns == ProgramKind.Bool => Described(ProgramKind.Bool, 0x02, 0x14, 0xFE, 0x01, 0x2A),
            // ldarg.0, brtrue.s over (ldc.i4.1, ret), then as for IsEmpty
            ("get_IsDefaultOrEmpty", true, 0) when returns == ProgramKind.Bool => Described(ProgramKind.Bool, 0x02, 0x2D, 0x02, 0x17, 0x2A, 0x02, 0x8E, 0x69, 0x16, 0xFE, 0x01, 0x2A),
            // ldarg.0, ldarg.1, ldelem, ret. In the described method a string would be an object that can be compared (shapeOf in proofs/Selvage/Program/Paths.lean).
            ("get_Item", true, 1) when parameters[0] == ProgramKind.Int32 && !isValue && Load(entry) is { } load => Described(entry, 0x02, 0x03, load, 0x2A),
            // ldarg.0, ldarg.1, ceq, ret, and with ldc.i4.0, ceq for the other one. They take the values and no addresses.
            ("op_Equality", false, 2) when returns == ProgramKind.Bool && parameters.All(p => p.Type == self.Type) => Described(ProgramKind.Bool, 0x02, 0x03, 0xFE, 0x01, 0x2A),
            ("op_Inequality", false, 2) when returns == ProgramKind.Bool && parameters.All(p => p.Type == self.Type) => Described(ProgramKind.Bool, 0x02, 0x03, 0xFE, 0x01, 0x16, 0xFE, 0x01, 0x2A),
            _ => null,
        };

        ProgramMethod Described(ProgramKind result, params byte[] il)
        {
            var (body, code) = DescribedCode.Of($"{Name}::{name}", il);
            return new(token, isInstance ? Class : 0, !isInstance, false, isInstance ? [self, .. parameters] : parameters, result, 0, [], body, code, $"{Name}::{name}") { ReadsImmutable = true };
        }
    }

    /// <summary>The <c>ldelem</c> for an entry.</summary>
    private static byte? Load(ProgramKind entry) => entry.Shape switch
    {
        ProgramShape.Bool or ProgramShape.Byte => 0x91,
        ProgramShape.UInt16 => 0x93,
        ProgramShape.Int32 => 0x94,
        ProgramShape.UInt32 => 0x95,
        ProgramShape.Int64 or ProgramShape.UInt64 => 0x96,
        ProgramShape.Reference when entry.Class != ProgramStrings.Class => 0x9A,
        _ => null,
    };
}
