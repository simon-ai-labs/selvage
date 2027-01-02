namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary>
        /// <c>Where</c>, <c>Select</c>, <c>ToArray</c> and <c>ToList</c> of <c>Enumerable</c> (ADR-75, assumption A49), as the source of .NET has them (Where.cs, Where.SpeedOpt.cs, Select.cs, Select.SpeedOpt.cs, ToCollection.cs).
        /// A query is an object that has its source and its function and has read nothing yet. An end asks it at each position, from the first one on, whether there is an entry: the filter says it, and only then the
        /// projection runs, before the next position is read. The loop that puts the entries into the new array or list is the same for all of them. The instructions are trusted. That Lean recognises the loop
        /// (<c>gatherOf</c> in <c>proofs/Selvage/Program/Gathers.lean</c>) is not: what follows from it is proven there.
        /// </summary>
        private bool Queried(GenericCall c)
        {
            const string enumerable = "System.Linq.Enumerable";
            const string sequence = ProgramTypes.Sequence;
            var types = c.Specification.DecodeSignature(kinds, []);
            var signature = md.GetBlobReader(c.Member.Signature);
            if (types.Length is not (1 or 2) || types.Any(t => t.Type == 0 || kinds.IsNullableOrStruct(t) || kinds.IsImmutable(t)) || !kinds.IsLinq(c.Member.Parent) || kinds.Parent(c.Member.Parent).Name != enumerable || !ProgramKinds.Bytes(ref signature, 0x10, (byte)types.Length)
                || md.GetString(c.Member.Name) is not ("Where" or "Select" or "ToArray" or "ToList"))
            {
                return false;
            }

            var (name, entry) = (md.GetString(c.Member.Name), types[0]);
            byte[] refuse = [0x2D, 6, .. Raise(DescribedExceptions.NullArgument)];
            switch (name)
            {
                case "Where" when types.Length == 1 && ProgramKinds.Bytes(ref signature, 2) && kinds.GenericClass(ref signature, sequence, 1, 0x1e, 0) && kinds.GenericClass(ref signature, sequence, 1, 0x1e, 0) && kinds.GenericClass(ref signature, "System.Func`2", 2, 0x1e, 0, 0x02) && signature.RemainingBytes == 0:
                {
                    var query = queries.Of(entry);
                    Method(query.Sequence, queries.Function(entry, ProgramKind.Bool with { Type = Types.Of("System.Boolean", false) }), query.Self, query, query.OfWhere);
                    return true;
                }

                case "Select" when types.Length == 2 && ProgramKinds.Bytes(ref signature, 2) && kinds.GenericClass(ref signature, sequence, 1, 0x1e, 1) && kinds.GenericClass(ref signature, sequence, 1, 0x1e, 0) && kinds.GenericClass(ref signature, "System.Func`2", 2, 0x1e, 0, 0x1e, 1) && signature.RemainingBytes == 0:
                {
                    var (query, made) = (queries.Of(entry), queries.Of(types[1]));
                    Method(query.Sequence, queries.Function(entry, types[1]), made.Self, query, queries.Selecting(query, made));
                    return true;
                }

                case "ToArray" when types.Length == 1 && ProgramKinds.Bytes(ref signature, 1, 0x1d, 0x1e, 0) && kinds.GenericClass(ref signature, sequence, 1, 0x1e, 0) && signature.RemainingBytes == 0:
                case "ToList" when types.Length == 1 && ProgramKinds.Bytes(ref signature, 1) && kinds.GenericClass(ref signature, ProgramTypes.List, 1, 0x1e, 0) && kinds.GenericClass(ref signature, sequence, 1, 0x1e, 0) && signature.RemainingBytes == 0:
                {
                    var isList = name == "ToList";
                    var result = isList ? kinds.ListOf(entry) with { Type = Types.Of(ProgramTypes.List, entry.Type) } : kinds.GetSZArrayType(entry);
                    if (result.Shape is not (ProgramShape.Array or ProgramShape.List) || result.Element != (entry with { Type = 0 }))
                    {
                        return false;
                    }

                    var query = queries.Of(entry);
                    var title = $"{enumerable}::{name}";
                    byte[] entries = [0x02, .. refuse, .. QueryRows.Wrap(query), 0x28, .. BitConverter.GetBytes(queries.Gathering(query, result))];
                    if (isList)
                    {
                        queries.Add(c.Token, 0, true, [query.Sequence], result, title, [.. entries, 0x2A]);
                    }
                    else
                    {
                        queries.EndWithArray(c.Token, query, result, title, entries);
                    }

                    return true;
                }

                default:
                    return false;
            }

            // Neither the source nor the function is null, which .NET asks at once and not at the end. Then the new query, over the one there is or over the array or the list.
            void Method(ProgramKind source, ProgramKind function, ProgramKind returns, QueryRows.Query query, int constructor)
            {
                queries.Add(c.Token, 0, true, [source, function], returns, $"{enumerable}::{name}", [0x02, .. refuse, 0x03, .. refuse, .. QueryRows.Wrap(query), 0x03, 0x73, .. BitConverter.GetBytes(constructor), 0x2A]);
                // The run knows the source and the function: one way goes on, and the others end here.
                tables.Set(tables.Methods[c.Token] with { PathsOfACall = 1 });
            }
        }
    }
}
