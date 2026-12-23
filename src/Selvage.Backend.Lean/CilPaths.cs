using System.Globalization;

namespace Selvage.Backend.Lean;

/// <summary>Width of a value on the evaluation stack; <c>bool</c> and <c>int</c> are 32 bits wide.</summary>
public enum CilWidth
{
    W32,
    W64,
}

/// <summary>
/// Checks that every path through a method is valid code, as <c>Selvage.Cil.Valid</c> in
/// <c>proofs/Selvage/Cil/Paths.lean</c> does. The runtime refuses a method as a whole when one path is
/// invalid, whatever the arguments are; where it tolerates different widths, it cuts values off. The result is not trusted: Lean checks the same as part of the
/// obligation. The check here names the reason before Lean runs.
/// </summary>
public static class CilPaths
{
    /// <summary>Why a path is invalid for these parameter and result types, or <c>null</c> if all are valid.</summary>
    public static string? Invalid(CilMethod method, IReadOnlyList<CilWidth> parameters, CilWidth returns)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(parameters);
        var code = method.Code.ToDictionary(i => (long)i.Offset);
        var shapes = new Dictionary<long, CilWidth[]>();
        var work = new Stack<(long Offset, CilWidth[] Stack)>([(0, [])]);
        while (work.TryPop(out var at))
        {
            if (shapes.TryGetValue(at.Offset, out var known))
            {
                if (!known.AsSpan().SequenceEqual(at.Stack))
                {
                    return Reason(at.Offset, "paths meet here with different values on the stack");
                }

                continue;
            }

            if (!code.TryGetValue(at.Offset, out var instruction))
            {
                return Reason(at.Offset, "no instruction starts here");
            }

            if (at.Stack.Length > method.MaxStack)
            {
                return Reason(at.Offset, "the stack is deeper than the method header allows");
            }

            shapes.Add(at.Offset, at.Stack);
            var (after, reason) = Follow(instruction, at.Stack, parameters, returns);
            if (after is null)
            {
                return Reason(at.Offset, reason!);
            }

            foreach (var next in after)
            {
                work.Push(next);
            }
        }

        return null;
    }

    private static string Reason(long offset, string what)
        => $"The method has an invalid path: {what} (IL offset {offset.ToString(CultureInfo.InvariantCulture)}).";

    /// <summary>Where the instruction continues and with which stack (the last value is on top), or why it is invalid here.</summary>
    private static ((long Offset, CilWidth[] Stack)[]? After, string? Reason) Follow(CilInstruction i, CilWidth[] stack, IReadOnlyList<CilWidth> parameters, CilWidth returns)
    {
        var takes = i.Op switch
        {
            CilOp.Nop or CilOp.Ldarg or CilOp.LdcI4 or CilOp.LdcI8 or CilOp.Br => 0,
            CilOp.Dup or CilOp.Pop or CilOp.ConvI8 or CilOp.Brfalse or CilOp.Brtrue or CilOp.Ret => 1,
            _ => 2,
        };
        if (stack.Length < takes)
        {
            return (null, "the instruction finds too few values on the stack");
        }

        if (takes == 2 && stack[^1] != stack[^2])
        {
            return (null, "the operands have different widths");
        }

        var rest = stack[..^takes];
        ((long, CilWidth[])[], string?) Next(params CilWidth[] results) => ([(i.Next, [.. rest, .. results])], null);
        switch (i.Op)
        {
            case CilOp.Nop or CilOp.Pop:
                return Next();
            case CilOp.Ldarg:
                return i.Operand < parameters.Count ? Next(parameters[(int)i.Operand]) : (null, "the method has no such parameter");
            case CilOp.LdcI4 or CilOp.Ceq or CilOp.Cgt or CilOp.Clt:
                return Next(CilWidth.W32);
            case CilOp.LdcI8 or CilOp.ConvI8:
                return Next(CilWidth.W64);
            case CilOp.Dup:
                return Next(stack[^1], stack[^1]);
            case CilOp.Br:
                return ([(i.Operand, stack)], null);
            case CilOp.Ret:
                return rest.Length == 0 && stack[0] == returns ? ([], null) : (null, "the method does not return exactly one value of its result type");
            case CilOp.Brfalse or CilOp.Brtrue or CilOp.Beq or CilOp.Bne or CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt:
                return ([(i.Operand, rest), (i.Next, rest)], null);
            default:
                return Next(stack[^1]);
        }
    }
}
