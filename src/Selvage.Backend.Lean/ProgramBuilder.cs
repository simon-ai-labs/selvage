namespace Selvage.Backend.Lean;

/// <summary>
/// <c>System.Runtime.CompilerServices.DefaultInterpolatedStringHandler</c>, with which C# puts an interpolated text of five and more parts together (ADR-40). The model
/// states the meaning of the members that C# calls for holes that are strings, read in the sources of the runtime. Every other member stays outside.
/// </summary>
public static class ProgramBuilder
{
    public const string Name = "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler";

    /// <summary>The constructor. C# calls it on the variable, or in a <c>try</c> with <c>newobj</c> and stores the new value.</summary>
    public const string Start = ".start";

    /// <summary>What a local variable of the type holds. Lean finds the address of such a variable by this type.</summary>
    public static ProgramKind Kind => new(ProgramShape.Builder);

    /// <summary>The members with their signatures as they stand in the metadata (ECMA-335 II.23.2.1): an instance method, the number of parameters, the result, the parameters.</summary>
    private static readonly (string Name, byte[] Signature, string Operation)[] Members =
    [
        (".ctor", [0x20, 2, 0x01, 0x08, 0x08], Start),
        ("AppendLiteral", [0x20, 1, 0x01, 0x0E], ".literal"),
        ("AppendFormatted", [0x20, 1, 0x01, 0x0E], ".part"),
        ("ToStringAndClear", [0x20, 0, 0x0E], ".finish"),
    ];

    /// <summary>The member as <c>Selvage.Program.BuilderOp</c>; null for one that is not described. Its first parameter is the variable it is called on.</summary>
    public static ProgramExternal? Member(int token, string name, ReadOnlySpan<byte> signature)
    {
        foreach (var member in Members)
        {
            if (member.Name == name && signature.SequenceEqual(member.Signature))
            {
                var text = ProgramKind.Of(ProgramStrings.Class);
                ProgramKind[] more = member.Operation switch { Start => [ProgramKind.Int32, ProgramKind.Int32], ".finish" => [], _ => [text] };
                return new(token, ExternalKind.Builder, [Kind, .. more], member.Operation == ".finish" ? text : null, $"{Name}::{name}") { Operation = member.Operation };
            }
        }

        return null;
    }

    /// <summary>The address of a variable that builds a text is a value of its own in the model, as <c>markPlaces</c> in <c>proofs/Selvage/Program/Decode.lean</c> has it.</summary>
    public static ProgramCode Resolve(ProgramCode code, IReadOnlyList<ProgramKind> locals)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(locals);
        return code with { Instructions = [.. code.Instructions.Select(i => i.Op == ProgramOp.Ldloca && i.Operand < locals.Count && locals[(int)i.Operand] == Kind ? i with { Op = ProgramOp.Place } : i)] };
    }
}
