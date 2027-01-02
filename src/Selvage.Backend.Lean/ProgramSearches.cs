namespace Selvage.Backend.Lean;

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        private const int SearchMembers = 8;

        /// <summary>
        /// <c>Any()</c>, <c>Count()</c>, <c>Count(p)</c>, <c>First(p)</c> and <c>FirstOrDefault(p)</c> of <c>Enumerable</c> (ADR-74, assumption A49). Each of them is a method of the program that does what the
        /// source of .NET says (AnyAll.cs, Count.cs, First.cs): null is refused, first the sequence and then the function, and the loop goes from the front and ends at the first entry that decides.
        /// The instructions are trusted. That Lean recognises them (<c>scanOf</c> in <c>proofs/Selvage/Program/Scans.lean</c>) is not: what follows from them is proven there.
        /// </summary>
        private bool Search(GenericCall c)
        {
            // What First returns of structs would be a copy, and FirstOrDefault returns zeros and not null.
            if (OfEntries(c, out var signature) is not { } entry || kinds.IsNullableOrStruct(entry))
            {
                return false;
            }

            var name = md.GetString(c.Member.Name);
            byte[] returned = name switch { "Any" => [0x02], "Count" => [0x08], "First" or "FirstOrDefault" => [0x1e, 0], _ => [] };
            var parameters = signature.ReadCompressedInteger();
            if (returned.Length == 0 || parameters is not (1 or 2) || name == "Any" && parameters == 2 || name.StartsWith("First", StringComparison.Ordinal) && parameters == 1 || !ProgramKinds.Bytes(ref signature, returned)
                || !kinds.GenericClass(ref signature, "System.Collections.Generic.IEnumerable`1", 1, 0x1e, 0) || parameters == 2 && !kinds.GenericClass(ref signature, "System.Func`2", 2, 0x1e, 0, 0x02) || signature.RemainingBytes != 0)
            {
                return false;
            }

            var sequence = ProgramKind.Object with { Type = Types.Of(ProgramTypes.Sequence, entry.Type) };
            var own = SyntheticTokens.Searches + entry.Type * SearchMembers;
            var (length, item, invoke) = (own, own + 1, own + 2);
            tables.Set(new ProgramExternal(length, ExternalKind.SequenceLength, [sequence], ProgramKind.Int32, "System.Linq.Enumerable::the length of the sequence"));
            byte[] refuse = [0x2D, 6, .. Raise(DescribedExceptions.NullArgument)];
            // ldarg.0, callvirt: how many entries there are
            byte[] count = [0x02, 0x6F, .. BitConverter.GetBytes(length)];
            if (parameters == 1)
            {
                // For Any the question whether that is more than 0: ldc.i4.0, cgt.un. Then ret.
                Described([sequence], name == "Any" ? ProgramKind.Bool : ProgramKind.Int32, 0, [], [0x02, .. refuse, .. count, .. name == "Any" ? new byte[] { 0x16, 0xFE, 0x03 } : [], 0x2A]);
                return true;
            }

            var condition = ProgramKind.Object with { Delegate = kinds.Function([entry], ProgramKind.Bool), Type = Types.Of(ProgramTypes.Function + "2", entry.Type, Types.Of("System.Boolean", false)) };
            tables.Set(new ProgramExternal(item, ExternalKind.SequenceItem, [sequence, ProgramKind.Int32], entry, "System.Linq.Enumerable::an entry of the sequence"));
            tables.Set(new ProgramExternal(invoke, ExternalKind.DelegateInvoke, [entry], ProgramKind.Bool, "delegate Invoke") { Delegate = condition.Delegate, Type = condition.Type });
            byte[] begin =
            [
                // Neither the sequence nor the condition is null. Local variable 0 is the length, 1 the position.
                0x02, .. refuse, 0x03, .. refuse, .. count, 0x0A, 0x16, 0x0B,
            ];
            // ldarg.0, ldloc.1, callvirt
            byte[] read = [0x02, 0x07, 0x6F, .. BitConverter.GetBytes(item)];
            byte[] ask = [0x6F, .. BitConverter.GetBytes(invoke)];
            // ldloc.1, ldc.i4.1, add, stloc.1, br.s to the head, which is as far away in both loops
            byte[] next = [0x07, 0x17, 0x58, 0x0B, 0x2B, 0xE3];
            if (name == "Count")
            {
                Described([sequence, condition], ProgramKind.Int32, own + 3, [ProgramKind.Int32, ProgramKind.Int32, ProgramKind.Int32],
                [
                    // Local variable 2 is the number so far. The head: ldloc.1, ldloc.0, bge.s behind the loop.
                    .. begin, 0x16, 0x0C, 0x07, 0x06, 0x2F, 25,
                    // ldarg.1, the entry, Invoke, brfalse.s over (ldloc.2, ldc.i4.1, add, stloc.2); behind the loop ldloc.2, ret.
                    0x03, .. read, .. ask, 0x2C, 4, 0x08, 0x17, 0x58, 0x0C, .. next, 0x08, 0x2A,
                ]);
                return true;
            }

            var throws = name == "First";
            Described([sequence, condition], entry, own + (throws ? 4 : 5), throws ? [ProgramKind.Int32, ProgramKind.Int32, entry] : [ProgramKind.Int32, ProgramKind.Int32, entry, entry],
            [
                // Local variable 2 is the entry: stloc.2, ldarg.1, ldloc.2, Invoke, brfalse.s over (ldloc.2, ret).
                .. begin, 0x07, 0x06, 0x2F, 25, .. read, 0x0C, 0x03, 0x08, .. ask, 0x2C, 2, 0x08, 0x2A, .. next,
                // Behind the loop the exception, or ldloc.3, ret: nobody has set that variable, so it is the default value.
                .. throws ? Raise(DescribedExceptions.NoValue) : [0x09, 0x2A],
            ]);
            return true;

            void Described(IReadOnlyList<ProgramKind> parameters, ProgramKind returns, int localsToken, IReadOnlyList<ProgramKind> locals, byte[] il)
            {
                var title = "System.Linq.Enumerable::" + name;
                var (body, code) = DescribedCode.Of(title, il, localsToken);
                tables.Set(new ProgramMethod(c.Token, 0, true, false, parameters, returns, localsToken, locals, body, code, title) { IsSearch = locals.Count > 0 });
            }
        }
    }
}
