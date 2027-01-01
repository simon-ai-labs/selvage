namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary><c>CollectionExtensions.GetValueOrDefault</c> of a dictionary (ADR-62): the two questions about a key, with a value for one that is missing.</summary>
        private bool OrDefault(MethodSpecificationHandle handle, int token)
        {
            var specification = md.GetMethodSpecification(handle);
            if (specification.Method.Kind != HandleKind.MemberReference || specification.DecodeSignature(kinds, []) is not [var key, var value]
                || !ProgramQuestions.IsValue(value) || kinds.Implements(ProgramQuestions.ReadOnlyDictionary))
            {
                return false;
            }

            var member = md.GetMemberReference((MemberReferenceHandle)specification.Method);
            if (!md.StringComparer.Equals(member.Name, "GetValueOrDefault") || !kinds.IsCollections(member.Parent) || kinds.Parent(member.Parent).Name != "System.Collections.Generic.CollectionExtensions")
            {
                return false;
            }

            // A static method with two type parameters; the value for a missing key is the third parameter.
            var signature = md.GetBlobReader(member.Signature);
            var (header, generic, count) = (signature.ReadByte(), signature.ReadByte(), signature.ReadByte());
            if (header != 0x10 || generic != 2 || count is not (2 or 3) || !Bytes(ref signature, 0x1e, 1)
                || !GenericClass(ref signature, ProgramQuestions.ReadOnlyDictionary, 2, 0x1e, 0, 0x1e, 1) || !Bytes(ref signature, 0x1e, 0)
                || (count == 3 && !Bytes(ref signature, 0x1e, 1)) || signature.RemainingBytes != 0)
            {
                return false;
            }

            const string name = "System.Collections.Generic.CollectionExtensions::GetValueOrDefault";
            if (texts is null && key == kinds.GetPrimitiveType(PrimitiveTypeCode.String))
            {
                // The code is read again with the strings described. Before that a string is an object like any other.
                AsksForTexts = true;
                externals[token] = new ProgramExternal(token, ExternalKind.Opaque, [ProgramKind.Object, key, .. count == 3 ? [value] : Array.Empty<ProgramKind>()], value, name);
                return true;
            }

            if (!ProgramQuestions.IsKey(key) || kinds.IsNullableOrStruct(key))
            {
                return false;
            }

            if (key.Shape == ProgramShape.Reference)
            {
                Class(ProgramStrings.Class);
            }

            var self = ProgramKind.Object with { Type = Types.Of(ProgramQuestions.ReadOnlyDictionary, key.Type, value.Type) };
            methods[token] = ProgramQuestions.OrDefault(token, self, key, value, count == 3, name);
            foreach (var used in new[] { ProgramQuestions.Has, ProgramQuestions.Kept, ProgramQuestions.NoKey })
            {
                externals[used.Token] = used;
            }

            return true;
        }
    }
}
