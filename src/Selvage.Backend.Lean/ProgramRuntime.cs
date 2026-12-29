namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        // ADR-44. Match the complete static signature (ECMA-335 II.23.2.2), including the result.
        // Lean decodes these small bodies just like the ones for Nullable and string.
        private bool RuntimeCall(int token, MemberReference member, string type, string name, MethodSignature<ProgramKind> signature)
        {
            if (member.Parent.Kind != HandleKind.TypeReference || !kinds.IsCore(member.Parent))
            {
                return false;
            }

            var bytes = md.GetBlobBytes(member.Signature);
            byte[] il;
            ProgramKind? result;
            if (type == "System.ArgumentNullException" && name == "ThrowIfNull" && bytes is [0, 2, 1, 0x1C, 0x0E])
            {
                // ldarg.0, brtrue.s over newobj and throw, ret. Both arguments have already been evaluated.
                il = [0x02, 0x2D, 6, .. Raise(SyntheticTokens.Exceptions + 3, type), 0x2A];
                result = null;
            }
            else if (type == "System.Math" && name is "Min" or "Max" or "Clamp"
                && bytes.Length == (name == "Clamp" ? 6 : 5) && bytes[0] == 0 && bytes[1] == bytes.Length - 3
                && bytes[2] is >= 4 and <= 11 && bytes.AsSpan(3).IndexOfAnyExcept(bytes[2]) < 0)
            {
                result = signature.ReturnType;
                // Narrow integers are extended to int on the stack. Only uint and ulong need unsigned branches.
                var unsigned = signature.ReturnType.Shape is ProgramShape.UInt32 or ProgramShape.UInt64;
                byte ge = unsigned ? (byte)0x34 : (byte)0x2F;
                byte le = unsigned ? (byte)0x36 : (byte)0x31;
                il = name == "Clamp"
                    ? [
                        // min <= max or throw, then value >= min or return min, value <= max or return max.
                        0x03, 0x04, le, 6, .. Raise(SyntheticTokens.Exceptions + 4, "System.ArgumentException"),
                        0x02, 0x03, ge, 2, 0x03, 0x2A, 0x02, 0x04, le, 2, 0x04, 0x2A, 0x02, 0x2A,
                    ]
                    : [0x02, 0x03, name == "Min" ? le : ge, 2, 0x03, 0x2A, 0x02, 0x2A];
            }
            else
            {
                return false;
            }

            byte[] body = [(byte)(il.Length << 2 | 2), .. il];
            methods[token] = new ProgramMethod(token, 0, true, false, signature.ParameterTypes, result, 0, [], body,
                ProgramDecoder.Decode(body, false).Code!, $"{type}::{name}");
            return true;

            byte[] Raise(int constructor, string exception)
            {
                externals[constructor] = new ProgramExternal(constructor, ExternalKind.Exception, [], null, exception + "::.ctor") { Exception = Exceptions[exception] };
                return [0x73, .. BitConverter.GetBytes(constructor), 0x7A];
            }
        }
    }
}
