namespace Selvage.Backend.Lean;

/// <summary>A read of a field that the program may have read before in the same run: the method it stands in, and its offset there.</summary>
public sealed record SecondRead(int Method, int Offset, string Field);

/// <summary>
/// Whether a rule about a program holds although other threads write (ADR-47), with the same criterion as <c>independent</c> in <c>proofs/Selvage/Program/Threads.lean</c>: the program
/// touches no object and no static field, or names no field twice on any path. A yes only puts the theorem into the proof file, and Lean checks it there. It must not say yes
/// where Lean says no, because the rule would stay open then; the other way round costs no more than the verdict.
/// </summary>
/// <param name="Order">The methods for Lean, each before the ones it calls; null if the rule needs the assumption about other threads (A14).</param>
/// <param name="Second">The first second read, if nothing else stands in the way.</param>
public sealed record ThreadReads(IReadOnlyList<int>? Order, SecondRead? Second)
{
    public static ThreadReads Of(ProgramImage program)
    {
        ArgumentNullException.ThrowIfNull(program);
        // Lean keeps the test of the type at the start of a filter, which the code here is without.
        if (program.Methods.All(m => m.Code.Regions.All(r => r.Filter is null || r.Filter == r.Body) && Instructions(program, m.Code).All(i => IsFree(program, i))) && program.Externals.All(e => IsSettled(e) || e.Kind == ExternalKind.Exception))
        {
            return new ThreadReads([], null);
        }

        var walk = new Walk(program);
        return walk.Reads(program.Entry) is not null ? new ThreadReads(walk.Order, null) : new ThreadReads(null, walk.Second());
    }

    /// <summary>What Lean runs instead of the bytes: <c>throw new</c> of an exception of .NET is one instruction, from the first of the literals directly before it on.</summary>
    private static List<ProgramInstruction> Instructions(ProgramImage program, ProgramCode code)
        => [.. code.Instructions.Select((i, at) => Throws(program, code.Instructions, at) ? i with { Op = ProgramOp.Throw } : i)];

    private static bool Throws(ProgramImage program, IReadOnlyList<ProgramInstruction> code, int at)
    {
        var literals = 0;
        for (; at < code.Count && code[at].Op is ProgramOp.Ldstr or ProgramOp.Ldnull; at++)
        {
            literals++;
        }

        return at + 1 < code.Count && code[at].Op == ProgramOp.Newobj && code[at + 1].Op == ProgramOp.Throw
            && program.Externals.Any(e => e.Token == code[at].Operand && e.Kind == ExternalKind.Exception && literals <= e.Parameters.Count);
    }

    /// <summary>Whether the instruction does the same in every state of the memory.</summary>
    private static bool IsFree(ProgramImage program, ProgramInstruction i) => i.Op switch
    {
        ProgramOp.Call => program.Statics.All(s => s.Token != i.Operand),
        ProgramOp.Core or ProgramOp.Starg or ProgramOp.Ldloc or ProgramOp.Stloc or ProgramOp.LdcR4 or ProgramOp.LdcR8 or ProgramOp.Neg or ProgramOp.Not or ProgramOp.Num or ProgramOp.NumOvf
            or ProgramOp.Shift or ProgramOp.Conv or ProgramOp.ConvI4 or ProgramOp.ConvOvf or ProgramOp.CgtUn or ProgramOp.CltUn or ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn
            or ProgramOp.BltUn or ProgramOp.Switch or ProgramOp.Throw or ProgramOp.Leave or ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.Endfilter or ProgramOp.CaughtIs => true,
        _ => false,
    };

    /// <summary>Whether a member outside the assembly does the same in every state of the memory (<c>External.isFree</c> in the proof library, and the calculation with <c>BigInteger</c> and <c>decimal</c>).</summary>
    [Verify]
    internal static bool IsFree(ExternalKind kind)
    {
        Spec.Ensures((bool r) => r == (kind == ExternalKind.ObjectInit || kind == ExternalKind.DelegateNew || kind == ExternalKind.DelegateInvoke || kind == ExternalKind.Opaque || kind == ExternalKind.BigInteger || kind == ExternalKind.Decimal));

        return kind is ExternalKind.ObjectInit or ExternalKind.DelegateNew or ExternalKind.DelegateInvoke or ExternalKind.Opaque or ExternalKind.BigInteger or ExternalKind.Decimal;
    }

    /// <summary>What <see cref="IsFree(ExternalKind)"/> says, with the numbers of texts (ADR-71), in which the first character stands; any other character depends on what the model knows about texts.</summary>
    private static bool IsSettled(ProgramExternal external) => IsFree(external.Kind) || external is { Kind: ExternalKind.TextNumber } or { Kind: ExternalKind.Character, Index: 0 };

    private sealed class Walk(ProgramImage program)
    {
        private readonly Dictionary<int, IReadOnlySet<int>?> found = [];
        private readonly Dictionary<int, IReadOnlySet<int>?> named = [];
        private readonly List<int> order = [];
        private readonly ProgramMethod entry = program.Methods.First(m => m.Token == program.Entry);

        public IReadOnlyList<int> Order => [.. Enumerable.Reverse(order)];

        /// <summary>The fields the method reads with those of the methods it calls, or null if it may read one of them twice or does something the criterion does not know.</summary>
        public IReadOnlySet<int>? Reads(int token)
        {
            if (found.TryGetValue(token, out var known))
            {
                return known;
            }

            // A method that calls itself finds this.
            found[token] = null;
            var method = program.Methods.First(m => m.Token == token);
            if (method.Code.Regions.Count > 0 || method.Code.Instructions.Count == 0)
            {
                return null;
            }

            var later = new Dictionary<int, HashSet<int>>();
            foreach (var i in Enumerable.Reverse(Instructions(program, method.Code)))
            {
                if (Own(i, Reads) is { } own && ProgramRegions.Successors(i) is var next && next.All(n => later.TryGetValue(n, out var after) && !own.Any(after.Contains)))
                {
                    later[i.Offset] = [.. own, .. next.SelectMany(n => later[n])];
                }
            }

            if (later.TryGetValue(0, out var reads))
            {
                order.Add(token);
                found[token] = reads;
            }

            return found[token];
        }

        /// <summary>The fields the instruction reads, or null if it is none the criterion knows. For a call <paramref name="callee"/> answers.</summary>
        private IReadOnlySet<int>? Own(ProgramInstruction i, Func<int, IReadOnlySet<int>?> callee)
        {
            var token = (int)i.Operand;
            var target = i.Op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Ldsfld or ProgramOp.Ldstr ? program.Methods.FirstOrDefault(m => m.Token == token) : null;
            return i.Op switch
            {
                ProgramOp.Callvirt => target is { IsVirtual: false } ? callee(token) : null,
                _ when target is not null => callee(token),
                ProgramOp.Ldfld or ProgramOp.Ldsfld => Read(token),
                ProgramOp.Call when program.Statics.Any(s => s.Token == token) => Read(token),
                ProgramOp.Call => program.Externals.Any(e => e.Token == token && IsSettled(e)) ? None : null,
                ProgramOp.Ldstr or ProgramOp.Ldnull or ProgramOp.Isinst or ProgramOp.Castclass or ProgramOp.Ldlen or ProgramOp.AsThis => None,
                ProgramOp.Leave or ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.Endfilter or ProgramOp.CaughtIs => null,
                _ => IsFree(program, i) ? None : null,
            };
        }

        private static readonly IReadOnlySet<int> None = new HashSet<int>();

        /// <summary>A field counts if other threads can change it, and it is read in one step. One that takes several can be half of one value and half of another.</summary>
        private IReadOnlySet<int>? Read(int token)
        {
            if (program.Statics.FirstOrDefault(s => s.Token == token) is { } at)
            {
                return at.Method == 0 || at.Empty is not null ? None : new HashSet<int> { token };
            }

            // Every variable has a value of a struct for itself, but for the method of the rule the address of one can come from an object.
            return program.Fields.FirstOrDefault(f => f.Token == token) is not { } field ? null
                : (program.Structs.Contains(field.Owner) && (entry.IsStatic || entry.Owner != field.Owner)) || program.Optionals.Contains(field.Owner) || field.Owner == ProgramStrings.Class ? None
                : InOneStep(field.Kind) ? new HashSet<int> { token } : null;
        }

        private bool InOneStep(ProgramKind kind) => kind.Shape switch
        {
            ProgramShape.Reference => !program.Structs.Contains(kind.Class) && !program.Optionals.Contains(kind.Class),
            ProgramShape.Other or ProgramShape.BigInteger or ProgramShape.Decimal or ProgramShape.Builder => false,
            _ => true,
        };

        /// <summary>
        /// The first read of a field that the run may have read before: in the method of the rule, and otherwise in one that it calls. A read in a loop is a second one of itself.
        /// Null if the criterion fails for another reason, for example because the program writes: then one read less would not change the verdict.
        /// </summary>
        public SecondRead? Second()
        {
            if (Named(program.Entry) is null)
            {
                return null;
            }

            foreach (var method in named.Keys.OrderBy(t => t != program.Entry).ThenBy(t => t).Select(t => program.Methods.First(m => m.Token == t)))
            {
                var instructions = Instructions(program, method.Code).ToDictionary(i => i.Offset);
                HashSet<int> Own(ProgramInstruction i) => [.. this.Own(i, Named)!];
                foreach (var i in instructions.Values.Where(i => Own(i).Count > 0))
                {
                    var own = Own(i);
                    if (Behind(instructions, i).Where(o => Own(instructions[o]).Overlaps(own)).Order().Take(1).ToList() is [var offset])
                    {
                        var field = Own(instructions[offset]).First(own.Contains);
                        return new SecondRead(method.Token, offset, program.Fields.FirstOrDefault(f => f.Token == field)?.Name ?? program.Statics.First(s => s.Token == field).Name);
                    }
                }
            }

            return null;
        }

        private static HashSet<int> Behind(Dictionary<int, ProgramInstruction> instructions, ProgramInstruction start)
        {
            var seen = new HashSet<int>();
            var work = new Stack<int>(ProgramRegions.Successors(start));
            while (work.TryPop(out var at))
            {
                if (seen.Add(at))
                {
                    foreach (var next in ProgramRegions.Successors(instructions[at]))
                    {
                        work.Push(next);
                    }
                }
            }

            return seen;
        }

        /// <summary>The fields that stand in the method and in those it calls, however often. Null if one of them does something the criterion does not know.</summary>
        private IReadOnlySet<int>? Named(int token)
        {
            if (named.TryGetValue(token, out var known))
            {
                return known;
            }

            named[token] = null;
            var code = program.Methods.First(m => m.Token == token).Code;
            var own = Instructions(program, code).Select(i => Own(i, Named)).ToList();
            return named[token] = code.Regions.Count > 0 || own.Count == 0 || own.Contains(null) ? null : own.SelectMany(o => o!).ToHashSet();
        }
    }
}
