namespace Selvage.Backend.Lean;

/// <summary>
/// The lists a program makes and changes itself (ADR-81): <c>new List&lt;T&gt;()</c> with and without a capacity, <c>Add</c> and the indexer, writing. What they do is stated in
/// <c>proofs/Selvage/Program/Model.lean</c> and was read in <c>List.cs</c> of dotnet/runtime v11.0.0. No other member that changes a list is described.
/// </summary>
public static class ProgramLists
{
    /// <summary>
    /// Why the program is outside the model although each of its members is described, or null. What <c>Contains</c> of a list answers is one answer for the whole run (ADR-62), so it may not be asked
    /// of a list of a type of which the program changes one. Two lists with entries of different kinds are of different types, so neither is the other.
    /// </summary>
    public static string? Changed(ProgramImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var changed = image.Externals.Where(e => e.Kind is ExternalKind.ListAdd or ExternalKind.ListSet).Select(e => Entries(e.Parameters[0])).ToHashSet();
        return image.Methods.FirstOrDefault(m => m.Name == ProgramTypes.List + "::Contains" && changed.Contains(Entries(m.Parameters[0]))) is null ? null
            : "The program asks a list with Contains and changes a list of the same type with Add or the indexer. The answer could be another one after that; that is outside the profile.";
    }

    private static (ProgramShape Entries, int Class) Entries(ProgramKind list) => (list.Entries, list.Class);
}

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary>A member that makes or changes a list (ADR-81). The open signature has to be the one of .NET (ECMA-335 II.23.2.2).</summary>
        private bool OwnList(int token, MemberReference member, string type, string name, ImmutableArray<ProgramKind> arguments, ProgramOp op)
        {
            if (type != ProgramTypes.List || !kinds.IsCollections(member.Parent) || arguments is not [{ Type: not 0 } entry])
            {
                return false;
            }

            var full = $"{type}::{name}";
            if (texts is null && entry == kinds.GetPrimitiveType(PrimitiveTypeCode.String))
            {
                // The code is read again with the strings described. Before that nothing is known about such a list, and no path with this member is valid.
                AsksForTexts = true;
                externals[token] = new ProgramExternal(token, ExternalKind.Opaque, [], null, full);
                return true;
            }

            var list = kinds.ListOf(entry) with { Type = Types.Of(type, entry.Type) };
            if (list.Shape != ProgramShape.List)
            {
                return false;
            }

            bool Is(params byte[] expected)
            {
                var signature = md.GetBlobReader(member.Signature);
                return Bytes(ref signature, expected) && signature.RemainingBytes == 0;
            }

            var described = (name, op) switch
            {
                (".ctor", ProgramOp.Newobj) when Is(0x20, 0, 0x01) => new ProgramExternal(token, ExternalKind.ListNew, [], list, full),
                (".ctor", ProgramOp.Newobj) when Is(0x20, 1, 0x01, 0x08) => new ProgramExternal(token, ExternalKind.ListNew, [ProgramKind.Int32], list, full),
                ("Add", ProgramOp.Callvirt) when Is(0x20, 1, 0x01, 0x13, 0) => new ProgramExternal(token, ExternalKind.ListAdd, [list, entry], null, full),
                ("set_Item", ProgramOp.Callvirt) when Is(0x20, 2, 0x01, 0x08, 0x13, 0) => new ProgramExternal(token, ExternalKind.ListSet, [list, ProgramKind.Int32, entry], null, full),
                _ => null,
            };
            if (described is null)
            {
                return false;
            }

            if (entry.Class != 0)
            {
                Class(entry.Class);
            }

            externals[token] = described;
            return true;
        }
    }
}
