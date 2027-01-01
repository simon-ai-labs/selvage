namespace Selvage.Backend.Lean;

/// <summary>
/// The tuples of C# (ADR-78): <c>System.ValueTuple</c> with two to seven parts. In the model a tuple is what a struct of the assembly is (ADR-23): a reference to an object that only its constructor writes to.
/// </summary>
/// <param name="Token">What stands for the type. It is a constructed type and has no row of its own.</param>
/// <param name="Name">The name as a signature writes it. The names of the parts are none of it.</param>
/// <param name="Parts">What the parts hold, in their order.</param>
public sealed record ProgramTuple(int Token, string Name, IReadOnlyList<ProgramKind> Parts)
{
    /// <summary>The name of the generic type without the number of its parts.</summary>
    public const string Generic = "System.ValueTuple`";

    /// <summary>The fewest and the most parts a described one has. With eight C# nests another tuple in the last one.</summary>
    public const int Fewest = 2;
    public const int Most = 7;

    /// <summary>The name of a part without its number, from 1 on.</summary>
    public const string Part = "Item";

    /// <summary>The marker of the open type in <see cref="ProgramKind.Class"/>, minus the number of its parts.</summary>
    private const int Marker = -10;

    /// <summary>The table of the pointers to parameters, which no instruction and no signature names (ECMA-335 II.22).</summary>
    private const int Classes = 0x07000000;

    /// <summary>The token of the tuple with this number among the exact types.</summary>
    [Verify]
    public static int Class(int type)
    {
        Spec.Requires(type >= 0 && type <= 0x00FFFFFF);
        Spec.Ensures((int r) => r == type + 0x07000000);

        return Classes + type;
    }

    /// <summary>The generic type with this name before its type arguments, or null. No slot has this kind.</summary>
    public static ProgramKind? Open(string name) => name.StartsWith(Generic, StringComparison.Ordinal) && int.TryParse(name.AsSpan(Generic.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var parts)
        && parts is >= Fewest and <= Most ? new ProgramKind(ProgramShape.Other, Marker - parts) : null;

    /// <summary>Whether it is the open type with this number of parts.</summary>
    [Verify]
    public static bool IsOpen(ProgramKind kind, int parts)
    {
        Spec.Ensures((bool r) => r == (parts >= 2 && parts <= 7 && kind.Shape == ProgramShape.Other && kind.Class == -10 - parts));

        return parts is >= Fewest and <= Most && kind.Shape == ProgramShape.Other && kind.Class == Marker - parts;
    }

    /// <summary>The token of a part that no instruction names, from 0 on.</summary>
    [Verify]
    public int Unnamed(int part)
    {
        Spec.Requires(Token >= 0x07000000 && Token < 0x07200000 && part >= 0 && part < 7);
        Spec.Ensures((int r) => r == (Token * 8) + part + 0x3A000000 && r >= 0x72000000 && r < 0x73000000);

        return SyntheticTokens.Parts + ((Token - Classes) * (Most + 1)) + part;
    }

    /// <summary>The constructor of the zeros for a tuple that is a part of another one.</summary>
    public int Zero
    {
        [Verify]
        get
        {
            Spec.Requires(Token >= 0x07000000 && Token <= 0x07FFFFFF);
            Spec.Ensures((int r) => r == Token + 0x6C000000);

            return SyntheticTokens.EmptyTuples - Classes + Token;
        }
    }

    /// <summary>The instruction <c>initobj</c> names a tuple by a specification, and Lean adds the same as for a struct of the assembly (<c>zeroOf</c>).</summary>
    [Verify]
    public static int ZeroOf(int specification)
    {
        Spec.Requires(specification >= 0x1B000000 && specification <= 0x1BFFFFFF);
        Spec.Ensures((int r) => r == specification - 0x1B000000 - 0x6D000000);

        return unchecked(specification + ProgramStruct.Zeros);
    }
}

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary>The parts that an instruction names, with its token.</summary>
        private readonly Dictionary<(int Tuple, int Part), int> parts = [];

        /// <summary>The constructors the program calls, with their tuples.</summary>
        private readonly Dictionary<int, ProgramTuple> made = [];

        /// <summary>The specifications that an <c>initobj</c> names.</summary>
        private readonly Dictionary<int, ProgramTuple> cleared = [];

        /// <summary>The tuple a member belongs to, or null.</summary>
        private ProgramTuple? TupleOf(EntityHandle parent) => parent.Kind == HandleKind.TypeSpecification && kinds.TypeOf(parent) is { Shape: ProgramShape.Reference } type ? kinds.Tuples.GetValueOrDefault(type.Class) : null;

        private ProgramClass Class(ProgramTuple tuple)
        {
            var type = classes[tuple.Token] = new ProgramClass(tuple.Token, [tuple.Token], true, tuple.Name) { IsStruct = true };
            // What a string in it is compared with is known only where strings are described.
            AsksForTexts |= texts is null && tuple.Parts.Any(p => p.Type == Types.Text || p.Type == Types.Texts);
            foreach (var part in tuple.Parts.Where(p => p.Class != 0 && p.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List))
            {
                Class(part.Class);
            }

            return type;
        }

        /// <summary>
        /// The constructor of a tuple, whose meaning is that of the sources of .NET (ValueTuple.cs): it stores every argument into the part with its number. Every other member stays undescribed.
        /// </summary>
        private bool MakesTuple(CallSite c)
        {
            if (TupleOf(c.Member.Parent) is not { } tuple)
            {
                return false;
            }

            if (c.Name != ".ctor" || !IsOpenConstructor(md.GetBlobReader(c.Member.Signature), tuple.Parts.Count))
            {
                throw new Refused($"{c.From} calls {tuple.Name}::{c.Name} (IL offset {c.Call.Offset}); of a tuple only its parts, == and != are described.");
            }

            Class(tuple.Token);
            made[c.Token] = tuple;
            methods[c.Token] = Constructor(c.Token, tuple);
            return true;
        }

        /// <summary><c>instance void (!0, !1, ...)</c>, as the generic type declares it (ECMA-335 II.23.2.2).</summary>
        private static bool IsOpenConstructor(BlobReader signature, int count)
            => Bytes(ref signature, 0x20, (byte)count, 0x01) && Enumerable.Range(0, count).All(p => Bytes(ref signature, 0x13, (byte)p)) && signature.RemainingBytes == 0;

        /// <summary>A part of a tuple that an instruction reads. Its name in the source text is none of the program: the compiler writes the number of the part.</summary>
        private bool PartOfTuple(int token, EntityHandle handle, ProgramOp op, string from)
        {
            if (handle.Kind != HandleKind.MemberReference || md.GetMemberReference((MemberReferenceHandle)handle) is var member && TupleOf(member.Parent) is not { } tuple)
            {
                return false;
            }

            var name = md.GetString(member.Name);
            var at = Enumerable.Range(0, tuple.Parts.Count).Where(p => PartName(p) == name).DefaultIfEmpty(-1).First();
            var signature = md.GetBlobReader(member.Signature);
            if (at < 0 || !Bytes(ref signature, 0x06, 0x13, (byte)at) || signature.RemainingBytes != 0)
            {
                throw new Refused($"{from} uses {tuple.Name}::{name}, which is no part of the tuple.");
            }

            if (op == ProgramOp.Stfld)
            {
                throw new Refused($"{from} writes to {name} of a tuple (IL offset {At.Offset}); a described tuple does not change after it was made, so make a new one.");
            }

            if (parts.TryGetValue((tuple.Token, at), out var known) && known != token)
            {
                throw new Refused($"{from} uses two tokens for {tuple.Name}::{name}; that is outside the profile.");
            }

            Class(tuple.Token);
            parts[(tuple.Token, at)] = token;
            return true;
        }

        /// <summary>A member of a struct in a tuple runs on the address of the part, which is none of a variable.</summary>
        private void RequireNoMemberOfAPart(ProgramCode code, string from)
        {
            if (code.Instructions.FirstOrDefault(i => i.Op == ProgramOp.Ldflda && parts.ContainsValue((int)i.Operand)) is { } through)
            {
                throw new Refused($"{from} calls a member of a part of a tuple on its address (IL offset {through.Offset}); put the part into a variable of its own first, as in var part = t.Item2.");
            }
        }

        private static string PartName(int part) => ProgramTuple.Part + (part + 1).ToString(CultureInfo.InvariantCulture);

        private int TokenOf(ProgramTuple tuple, int part) => parts.GetValueOrDefault((tuple.Token, part), tuple.Unnamed(part));

        /// <summary>The part that the contract names, when it is known which ones the code does.</summary>
        private int Field(FieldName name, IReadOnlyList<ProgramTuple> tuples) => tuples.Where(t => t.Name == name.Class).ToList() is [var tuple]
            && Enumerable.Range(0, tuple.Parts.Count).FirstOrDefault(p => PartName(p) == name.Name, -1) is >= 0 and var part
                ? TokenOf(tuple, part) : throw new Refused($"The program has no tuple or more than one with the name {name.Class} and the part {name.Name}, which the contract names.");

        /// <summary>Writes the bodies of the described methods: only now it is known by which token the code names a part.</summary>
        private void DescribeTuples()
        {
            foreach (var tuple in classes.Keys.Where(kinds.Tuples.ContainsKey).Select(t => kinds.Tuples[t]).ToList())
            {
                for (var part = 0; part < tuple.Parts.Count; part++)
                {
                    var token = TokenOf(tuple, part);
                    fields[token] = new ProgramField(token, tuple.Token, tuple.Parts[part], $"{tuple.Name}::{PartName(part)}");
                }
            }

            foreach (var (token, tuple) in made)
            {
                methods[token] = Constructor(token, tuple);
            }

            foreach (var (token, tuple) in cleared)
            {
                methods[ProgramTuple.ZeroOf(token)] = Zeros(ProgramTuple.ZeroOf(token), tuple);
            }
        }

        private ProgramMethod Constructor(int token, ProgramTuple tuple)
        {
            // ldarg.0, ldarg.s n, stfld for each part; ret.
            byte[] il = [.. tuple.Parts.SelectMany((_, p) => (byte[])[0x02, 0x0E, (byte)(p + 1), 0x7D, .. BitConverter.GetBytes(TokenOf(tuple, p))]), 0x2A];
            return MemberOf(token, tuple, tuple.Parts, il, ".ctor");
        }

        /// <summary>What <c>initobj</c> leaves in a tuple. A number is 0 and a reference null, as in every new object; a part that is a tuple or a struct is one of zeros.</summary>
        private ProgramMethod Zeros(int token, ProgramTuple tuple)
        {
            var il = new List<byte>();
            foreach (var (kind, part) in tuple.Parts.Select((k, p) => (k, p)).Where(p => kinds.IsStruct(p.k.Class)))
            {
                int zero;
                if (kinds.Tuples.TryGetValue(kind.Class, out var nested))
                {
                    zero = nested.Zero;
                    methods.TryAdd(zero, Zeros(zero, nested));
                }
                else
                {
                    zero = ProgramStruct.Zero(kind.Class);
                    methods[zero] = ProgramStruct.ZeroMethod(kind.Class, Class(kind.Class).Name);
                }

                // ldarg.0, newobj, stfld
                il.AddRange([0x02, 0x73, .. BitConverter.GetBytes(zero), 0x7D, .. BitConverter.GetBytes(TokenOf(tuple, part))]);
            }

            return MemberOf(token, tuple, [], [.. il, 0x2A], "initobj");
        }

        /// <summary>A body with a header of twelve bytes (ECMA-335 II.25.4.3): with seven parts it is longer than a short header can say.</summary>
        private static ProgramMethod MemberOf(int token, ProgramTuple tuple, IReadOnlyList<ProgramKind> parameters, byte[] il, string name)
        {
            byte[] body = [0x03, 0x30, 2, 0, .. BitConverter.GetBytes(il.Length), 0, 0, 0, 0, .. il];
            return new(token, tuple.Token, false, false, [ProgramKind.Of(tuple.Token), .. parameters], null, 0, [], body, ProgramDecoder.Decode(body, false).Code!, $"{tuple.Name}::{name}");
        }
    }
}
