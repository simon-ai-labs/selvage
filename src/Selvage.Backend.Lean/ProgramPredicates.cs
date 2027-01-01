namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        private const int PredicateMembers = 8;

        /// <summary>
        /// <c>Enumerable.All</c> and <c>Enumerable.Any</c> with a condition (ADR-63). The model knows how <c>SequenceEqual</c> goes through two sequences: from the front, one call of the comparer for each pair,
        /// until the first one that says false. With the sequence twice and a comparer that asks the condition for the first of its two entries, that is what <c>All</c> does (sources of the runtime:
        /// AnyAll.cs and SequenceEqual.cs). <c>Any</c> is false exactly if all entries miss the condition, and stops at the first that meets it.
        /// </summary>
        private bool Predicate(GenericCall c)
        {
            if (OfEntries(c, out var signature) is not { } entry)
            {
                return false;
            }

            var isAny = md.StringComparer.Equals(c.Member.Name, "Any");
            if (!(isAny || md.StringComparer.Equals(c.Member.Name, "All")) || !Bytes(ref signature, 2, 0x02) || !GenericClass(ref signature, "System.Collections.Generic.IEnumerable`1", 1, 0x1e, 0)
                || !GenericClass(ref signature, "System.Func`2", 2, 0x1e, 0, 0x02) || signature.RemainingBytes != 0)
            {
                return false;
            }

            var truth = Types.Of("System.Boolean", false);
            var sequence = ProgramKind.Object with { Type = Types.Of(ProgramTypes.Sequence, entry.Type) };
            var condition = ProgramKind.Object with { Delegate = kinds.Function([entry], ProgramKind.Bool), Type = Types.Of(ProgramTypes.Function + "2", entry.Type, truth) };
            var comparing = ProgramKind.Object with { Delegate = kinds.Function([entry, entry], ProgramKind.Bool), Type = Types.Of(ProgramTypes.Function + "3", entry.Type, entry.Type, truth) };
            var comparer = ProgramKind.Object with { Type = Types.Of(ProgramTypes.DefaultComparer, entry.Type) };
            var own = SyntheticTokens.Predicates + entry.Type * PredicateMembers;
            var (invoke, make, compare, equal, asks) = (own, own + 1, own + 2, own + 3, own + (isAny ? 5 : 4));
            externals[invoke] = new ProgramExternal(invoke, ExternalKind.DelegateInvoke, [entry], ProgramKind.Bool, "delegate Invoke") { Delegate = condition.Delegate, Type = condition.Type };
            externals[make] = new ProgramExternal(make, ExternalKind.DelegateNew, [entry, entry], ProgramKind.Bool, "delegate constructor") { Delegate = comparing.Delegate, Type = comparing.Type };
            externals[compare] = new ProgramExternal(compare, ExternalKind.ComparerNew, [comparing, ProgramKind.Object], comparer, "System.Collections.Generic.EqualityComparer::Create");
            externals[equal] = new ProgramExternal(equal, ExternalKind.SequenceEqual, [sequence, sequence, ProgramKind.Object with { Type = Types.Of(ProgramTypes.Comparer, entry.Type) }], ProgramKind.Bool, "System.Linq.Enumerable::SequenceEqual");

            // ldc.i4.0, ceq
            byte[] not = isAny ? [0x16, 0xFE, 0x01] : [];
            // ldarg.0, ldarg.1, callvirt Invoke, ret
            Described(asks, false, [condition, entry, entry], "the condition of System.Linq.Enumerable::" + (isAny ? "Any" : "All"), [0x02, 0x03, 0x6F, .. BitConverter.GetBytes(invoke), .. not, 0x2A]);
            byte[] refuse = [0x2D, 6, .. Raise(DescribedExceptions.NullArgument)];
            Described(c.Token, true, [sequence, condition], "System.Linq.Enumerable::" + (isAny ? "Any" : "All"),
            [
                // Neither the sequence nor the condition is null.
                0x02, .. refuse, 0x03, .. refuse,
                // ldarg.0, ldarg.0, ldarg.1, ldftn, newobj, ldnull, call Create, call SequenceEqual, ret
                0x02, 0x02, 0x03, 0xFE, 0x06, .. BitConverter.GetBytes(asks), 0x73, .. BitConverter.GetBytes(make), 0x14, 0x28, .. BitConverter.GetBytes(compare), 0x28, .. BitConverter.GetBytes(equal), .. not, 0x2A,
            ]);
            return true;

            void Described(int method, bool isStatic, IReadOnlyList<ProgramKind> parameters, string title, byte[] il)
            {
                var (body, code) = DescribedCode.Of(title, il);
                methods[method] = new ProgramMethod(method, 0, isStatic, false, parameters, ProgramKind.Bool, 0, [], body, code, title);
            }
        }
    }
}
