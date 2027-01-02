namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        private const int QueryMembers = 32;

        /// <summary>Where the tokens of a type of entries, or of a pair of them for <c>Select</c>, start in <see cref="SyntheticTokens.Queries"/>.</summary>
        private readonly Dictionary<(int From, int To), int> queries = [];

        /// <summary>The classes and methods for a query with entries of one type: the base class with the entry it has found last, and the query that goes through an array or a list.</summary>
        private sealed record Query(int Own, ProgramKind Entry, ProgramKind Sequence, ProgramKind Self)
        {
            public int Where => Own + 2;

            public int Current => Own + 3;

            public int Length => Own + 7;

            public int Take => Own + 8;

            public int OfSource => Own + 13;

            public int OfWhere => Own + 14;
        }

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
            if (types.Length is not (1 or 2) || types.Any(t => t.Type == 0 || kinds.IsNullableOrStruct(t)) || !kinds.IsLinq(c.Member.Parent) || kinds.Parent(c.Member.Parent).Name != enumerable || !Bytes(ref signature, 0x10, (byte)types.Length))
            {
                return false;
            }

            var (name, entry) = (md.GetString(c.Member.Name), types[0]);
            byte[] refuse = [0x2D, 6, .. Raise(DescribedExceptions.NullArgument)];
            switch (name)
            {
                case "Where" when types.Length == 1 && Bytes(ref signature, 2) && GenericClass(ref signature, sequence, 1, 0x1e, 0) && GenericClass(ref signature, sequence, 1, 0x1e, 0) && GenericClass(ref signature, "System.Func`2", 2, 0x1e, 0, 0x02) && signature.RemainingBytes == 0:
                {
                    var query = Of(entry);
                    Method(query.Sequence, Function(entry, ProgramKind.Bool with { Type = Types.Of("System.Boolean", false) }), query.Self, query, query.OfWhere);
                    return true;
                }

                case "Select" when types.Length == 2 && Bytes(ref signature, 2) && GenericClass(ref signature, sequence, 1, 0x1e, 1) && GenericClass(ref signature, sequence, 1, 0x1e, 0) && GenericClass(ref signature, "System.Func`2", 2, 0x1e, 0, 0x1e, 1) && signature.RemainingBytes == 0:
                {
                    var (query, made) = (Of(entry), Of(types[1]));
                    Method(query.Sequence, Function(entry, types[1]), made.Self, query, Selecting(query, made));
                    return true;
                }

                case "ToArray" when types.Length == 1 && Bytes(ref signature, 1, 0x1d, 0x1e, 0) && GenericClass(ref signature, sequence, 1, 0x1e, 0) && signature.RemainingBytes == 0:
                case "ToList" when types.Length == 1 && Bytes(ref signature, 1) && GenericClass(ref signature, ProgramTypes.List, 1, 0x1e, 0) && GenericClass(ref signature, sequence, 1, 0x1e, 0) && signature.RemainingBytes == 0:
                {
                    var isList = name == "ToList";
                    var result = isList ? kinds.ListOf(entry) with { Type = Types.Of(ProgramTypes.List, entry.Type) } : kinds.GetSZArrayType(entry);
                    if (result.Shape is not (ProgramShape.Array or ProgramShape.List) || result.Element != (entry with { Type = 0 }))
                    {
                        return false;
                    }

                    var query = Of(entry);
                    // An empty result of ToArray is the one empty array: dup, ldlen, conv.i4, brtrue.s over (pop, ldsfld).
                    byte[] empty = isList ? [] : [0x25, 0x8E, 0x69, 0x2D, 6, 0x26, 0x7E, .. BitConverter.GetBytes(EmptyArray(query, result))];
                    Add(c.Token, 0, true, [query.Sequence], result, $"{enumerable}::{name}", [0x02, .. refuse, .. Wrap(query), 0x28, .. BitConverter.GetBytes(Gathering(query, result)), .. empty, 0x2A]);
                    return true;
                }

                default:
                    return false;
            }

            // Neither the source nor the function is null, which .NET asks at once and not at the end. Then the new query, over the one there is or over the array or the list.
            void Method(ProgramKind source, ProgramKind function, ProgramKind returns, Query query, int constructor)
            {
                Add(c.Token, 0, true, [source, function], returns, $"{enumerable}::{name}", [0x02, .. refuse, 0x03, .. refuse, .. Wrap(query), 0x03, 0x73, .. BitConverter.GetBytes(constructor), 0x2A]);
                // The run knows the source and the function: one way goes on, and the others end here.
                methods[c.Token] = methods[c.Token] with { PathsOfACall = 1 };
            }
        }

        /// <summary>ldarg.0, isinst, dup, brtrue.s over (pop, ldarg.0, newobj): the query, or one that goes through the array or the list.</summary>
        private static byte[] Wrap(Query query) => [0x02, 0x75, .. BitConverter.GetBytes(query.Own), 0x25, 0x2D, 7, 0x26, 0x02, 0x73, .. BitConverter.GetBytes(query.OfSource)];

        private ProgramKind Function(ProgramKind from, ProgramKind to)
            => ProgramKind.Object with { Delegate = kinds.Function([from], to), Type = Types.Of(ProgramTypes.Function + "2", from.Type, to.Type) };

        private int Tokens(int from, int to)
        {
            if (!queries.TryGetValue((from, to), out var own))
            {
                queries[(from, to)] = own = SyntheticTokens.Queries + queries.Count * QueryMembers;
            }

            return own;
        }

        private Query Of(ProgramKind entry)
        {
            var own = Tokens(entry.Type, 0);
            var sequence = ProgramKind.Object with { Type = Types.Of(ProgramTypes.Sequence, entry.Type) };
            var query = new Query(own, entry, sequence, ProgramKind.Of(own));
            if (classes.ContainsKey(own))
            {
                return query;
            }

            const string name = "a query of System.Linq.Enumerable";
            Types.Query(Types.Of(own, true), sequence.Type);
            classes[own] = new ProgramClass(own, [own], false, name);
            fields[query.Current] = new ProgramField(query.Current, own, entry, name + "::the entry");
            foreach (var (slot, more, returns) in new (int, IReadOnlyList<ProgramKind>, ProgramKind)[] { (query.Length, [], ProgramKind.Int32), (query.Take, [ProgramKind.Int32], ProgramKind.Bool) })
            {
                // Only a virtual call names it; what runs is an override.
                methods[slot] = new ProgramMethod(slot, own, false, true, [query.Self, .. more], returns, 0, [], [], new ProgramCode(0, []), name + (slot == query.Length ? "::the positions" : "::the entry at a position"));
            }

            // The query over an array or a list: each position has an entry.
            var (type, source, length, item) = (own + 1, own + 4, own + 15, own + 16);
            externals[length] = new ProgramExternal(length, ExternalKind.SequenceLength, [sequence], ProgramKind.Int32, "System.Linq.Enumerable::the length of the sequence");
            externals[item] = new ProgramExternal(item, ExternalKind.SequenceItem, [sequence, ProgramKind.Int32], entry, "System.Linq.Enumerable::an entry of the sequence");
            byte[] read = [0x02, 0x7B, .. BitConverter.GetBytes(source)];
            Derived(query, type, name + " over an array or a list", query.OfSource, [(source, sequence)], own + 9, [.. read, 0x6F, .. BitConverter.GetBytes(length), 0x2A],
                // ldarg.0, the source, ldarg.1, callvirt, stfld, ldc.i4.1, ret
                [0x02, .. read, 0x03, 0x6F, .. BitConverter.GetBytes(item), 0x7D, .. BitConverter.GetBytes(query.Current), 0x17, 0x2A]);

            // Where: an entry of the query in front that meets the condition.
            var (inner, condition, invoke) = (own + 5, own + 6, own + 17);
            var function = Function(entry, ProgramKind.Bool with { Type = Types.Of("System.Boolean", false) });
            externals[invoke] = new ProgramExternal(invoke, ExternalKind.DelegateInvoke, [entry], ProgramKind.Bool, "delegate Invoke") { Delegate = function.Delegate, Type = function.Type };
            byte[] before = [0x02, 0x7B, .. BitConverter.GetBytes(inner)];
            byte[] found = [.. before, 0x7B, .. BitConverter.GetBytes(query.Current)];
            // brtrue.s over (ldc.i4.0, ret)
            byte[] orNothing = [0x2D, 2, 0x16, 0x2A];
            Derived(query, query.Where, name + "::Where", query.OfWhere, [(inner, query.Self), (condition, function)], own + 11, [.. before, 0x6F, .. BitConverter.GetBytes(query.Length), 0x2A],
            [
                .. before, 0x03, 0x6F, .. BitConverter.GetBytes(query.Take), .. orNothing,
                0x02, 0x7B, .. BitConverter.GetBytes(condition), .. found, 0x6F, .. BitConverter.GetBytes(invoke), .. orNothing,
                0x02, .. found, 0x7D, .. BitConverter.GetBytes(query.Current), 0x17, 0x2A,
            ]);
            return query;
        }

        /// <summary>The query of <c>Select</c>: where the one in front has an entry, what the function makes of it. Its constructor is the result.</summary>
        private int Selecting(Query from, Query to)
        {
            var own = Tokens(from.Entry.Type, to.Entry.Type);
            var (inner, function, constructor, invoke) = (own + 1, own + 2, own + 5, own + 6);
            if (classes.ContainsKey(own))
            {
                return constructor;
            }

            var projection = Function(from.Entry, to.Entry);
            externals[invoke] = new ProgramExternal(invoke, ExternalKind.DelegateInvoke, [from.Entry], to.Entry, "delegate Invoke") { Delegate = projection.Delegate, Type = projection.Type };
            byte[] before = [0x02, 0x7B, .. BitConverter.GetBytes(inner)];
            Derived(to, own, "a query of System.Linq.Enumerable::Select", constructor, [(inner, from.Self), (function, projection)], own + 3, [.. before, 0x6F, .. BitConverter.GetBytes(from.Length), 0x2A],
            [
                .. before, 0x03, 0x6F, .. BitConverter.GetBytes(from.Take), 0x2D, 2, 0x16, 0x2A,
                0x02, 0x02, 0x7B, .. BitConverter.GetBytes(function), .. before, 0x7B, .. BitConverter.GetBytes(from.Current), 0x6F, .. BitConverter.GetBytes(invoke), 0x7D, .. BitConverter.GetBytes(to.Current), 0x17, 0x2A,
            ]);
            return constructor;
        }

        /// <summary>A class of queries with its fields, which only the constructor sets, and its two methods, the first of them under the token <paramref name="length"/>.</summary>
        private void Derived(Query query, int type, string name, int constructor, IReadOnlyList<(int Token, ProgramKind Kind)> parts, int length, byte[] positions, byte[] take)
        {
            var self = ProgramKind.Of(type);
            Types.Derives(Types.Of(type, true), [Types.Of(query.Own, true)], true);
            classes[type] = new ProgramClass(type, [type, query.Own], true, name);
            foreach (var (token, kind) in parts)
            {
                fields[token] = new ProgramField(token, type, kind, name + "::a part");
            }

            // For each part ldarg.0, ldarg, stfld. Then ret.
            Add(constructor, type, false, [self, .. parts.Select(p => p.Kind)], null, name + "::.ctor", [.. parts.SelectMany((p, at) => (byte[])[0x02, (byte)(0x03 + at), 0x7D, .. BitConverter.GetBytes(p.Token)]), 0x2A]);
            Add(length, type, false, [self], ProgramKind.Int32, name + "::the positions", positions);
            Add(length + 1, type, false, [self, ProgramKind.Int32], ProgramKind.Bool, name + "::the entry at a position", take);
            overrides[(type, query.Length)] = length;
            overrides[(type, query.Take)] = length + 1;
        }

        /// <summary>The loop behind both ends. The model knows an array or a list with the entries so far, which nobody else has before it is complete.</summary>
        private int Gathering(Query query, ProgramKind result)
        {
            var own = query.Own + (result.Shape == ProgramShape.List ? 23 : 19);
            var (make, add, gather, locals) = (own, own + 1, own + 2, own + 3);
            externals[make] = new ProgramExternal(make, ExternalKind.SequenceNew, [], result, "System.Linq.Enumerable::the new result");
            externals[add] = new ProgramExternal(add, ExternalKind.SequenceAdd, [result, query.Entry], null, "System.Linq.Enumerable::an entry more in the result");
            // Lean asks for a parameter of any type (gatherOf): the theorem is about what the object answers.
            Add(gather, 0, true, [ProgramKind.Object with { Type = Types.Of(query.Own, true) }], result, "System.Linq.Enumerable::the entries of a query",
            [
                // Local variable 0 is the number of positions, 1 the position, 2 the result.
                0x02, 0x6F, .. BitConverter.GetBytes(query.Length), 0x0A, 0x28, .. BitConverter.GetBytes(make), 0x0C, 0x16, 0x0B,
                // ldloc.1, ldloc.0, bge.s behind the loop, ldarg.0, ldloc.1, callvirt, brfalse.s over (ldloc.2, the entry, call)
                0x07, 0x06, 0x2F, 27, 0x02, 0x07, 0x6F, .. BitConverter.GetBytes(query.Take), 0x2C, 12, 0x08, 0x02, 0x7B, .. BitConverter.GetBytes(query.Current), 0x28, .. BitConverter.GetBytes(add),
                // ldloc.1, ldc.i4.1, add, stloc.1, br.s to the head; behind the loop ldloc.2, ret
                0x07, 0x17, 0x58, 0x0B, 0x2B, 0xE1, 0x08, 0x2A,
            ], locals, [ProgramKind.Int32, ProgramKind.Int32, result]);
            return gather;
        }

        private int EmptyArray(Query query, ProgramKind array)
        {
            var token = query.Own + 18;
            statics[token] = new ProgramStatic(token, 0, false, 0, "System.Array::Empty") { Empty = array.Element, Type = array.Type };
            return token;
        }

        private void Add(int token, int owner, bool isStatic, IReadOnlyList<ProgramKind> parameters, ProgramKind? returns, string title, byte[] il, int localsToken = 0, params IReadOnlyList<ProgramKind> locals)
        {
            var (body, code) = DescribedCode.Of(title, il, localsToken);
            methods[token] = new ProgramMethod(token, owner, isStatic, false, parameters, returns, localsToken, locals, body, code, title) { IsSearch = localsToken != 0, TakesQuery = true };
        }
    }
}
