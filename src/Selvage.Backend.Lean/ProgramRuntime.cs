namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary>
        /// The constructor of <c>System.Exception</c> or of an exception the model tells apart, called for an object of a class that derives from it (issue 234). It writes only its own fields and
        /// <c>HResult</c>, which no verified code can read. C# calls it only for the object that is being made; other IL can call it for any object. For null it throws, and for an object of another class it would
        /// write over the fields of that object: there the cast has no result, so nothing is proven about such a call.
        /// </summary>
        private bool BaseOfException(int token, MemberReference member, string type, string name, MethodSignature<ProgramKind> signature)
        {
            if (name != ".ctor" || !signature.Header.IsInstance || !IsException(member.Parent) || Returned(signature) is not null || signature.ParameterTypes.Any(p => p.Shape != ProgramShape.Reference))
            {
                return false;
            }

            const int isNull = SyntheticTokens.Exceptions + 5;
            var parent = MetadataTokens.GetToken(member.Parent);
            // ldarg.0, brtrue.s over (newobj NullReferenceException, throw), ldarg.0, castclass, pop, ret
            byte[] il = [0x02, 0x2D, 6, 0x73, .. BitConverter.GetBytes(isNull), 0x7A, 0x02, 0x74, .. BitConverter.GetBytes(parent), 0x26, 0x2A];
            byte[] body = [(byte)(il.Length << 2 | 2), .. il];
            externals[isNull] = new ProgramExternal(isNull, ExternalKind.Exception, [], null, "System.NullReferenceException::.ctor") { Exception = Exceptions["System.NullReferenceException"] };
            classes[parent] = new ProgramClass(parent, [parent], false, type);
            methods[token] = new ProgramMethod(token, parent, false, false, [ProgramKind.Object with { Type = kinds.TypeOf(member.Parent).Type }, .. signature.ParameterTypes], null, 0, [], body,
                ProgramDecoder.Decode(body, false).Code!, $"{type}::{name}");
            AsksForTexts |= texts is null;
            return true;
        }

        /// <summary>Whether the reference names <c>System.Exception</c> or one of the exceptions the model tells apart, those of .NET itself.</summary>
        private bool IsException(EntityHandle type)
            => type.Kind == HandleKind.TypeReference && kinds.IsCollections(type) && kinds.Parent(type).Name is var name && (name == "System.Exception" || Exceptions.ContainsKey(name));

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
