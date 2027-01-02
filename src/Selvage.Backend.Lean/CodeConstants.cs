namespace Selvage.Backend.Lean;

/// <summary>
/// The integers a method and the methods of the same assembly it can call are written with. A special case in the code hangs on
/// one of them, so the search for a counterexample tries them. They say nothing about what the method does.
/// </summary>
public static class CodeConstants
{
    /// <param name="written">The number a text is the decimal text of, or null if it is none. The code can hang on such a text as well (ADR-71).</param>
    public static IReadOnlySet<long> Of(AssemblyImage image, int methodToken, Func<string, long?> written)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(written);
        var (pe, md) = (image.Pe, image.Metadata);
        var found = new SortedSet<long>();
        var seen = new HashSet<int>();
        var pending = new Queue<int>([methodToken]);
        while (pending.TryDequeue(out var token))
        {
            // Any four bytes can stand in the code as a token; the extraction refuses one that names nothing.
            if (!seen.Add(token) || !MethodFormat.IsMethodToken(token) || (token & 0xFFFFFF) > md.MethodDefinitions.Count
                || md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token)) is not { RelativeVirtualAddress: > 0 } definition)
            {
                continue;
            }

            List<IlInstruction> code;
            try
            {
                code = IlReader.Read(pe.GetMethodBody(definition.RelativeVirtualAddress).GetILReader());
            }
            catch (BadImageFormatException)
            {
                // The extraction reports a body that cannot be read; there are no constants to take from it.
                continue;
            }

            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].Literal is { } value)
                {
                    found.Add(value);
                }
                else if (code[i].Op == ILOpCode.Switch)
                {
                    // The compiler subtracts the smallest case before the jump, unless it is 0.
                    var first = i >= 2 && code[i - 1].Op == ILOpCode.Sub ? code[i - 2].Literal ?? 0 : 0;
                    found.UnionWith(code[i].Targets.Select((_, n) => unchecked(first + n)));
                }
                else if (code[i].Op == ILOpCode.Ldstr)
                {
                    if (Text(md, code[i].Operand) is { } text && written(text) is { } number)
                    {
                        found.Add(number);
                    }
                }
                else if (code[i].Op is ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Newobj or ILOpCode.Ldftn)
                {
                    pending.Enqueue(code[i].Operand);
                }
            }
        }

        return found;
    }

    /// <summary>The text of an <c>ldstr</c>, or null if its token names none; the extraction refuses such a method.</summary>
    private static string? Text(MetadataReader md, int token)
    {
        try
        {
            return md.GetUserString(MetadataTokens.UserStringHandle(token & 0xFFFFFF));
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }
}
