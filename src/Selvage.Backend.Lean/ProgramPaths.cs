namespace Selvage.Backend.Lean;

/// <summary>
/// What the paths through a program allow: <see cref="Invalid"/> is a reason why the program lies outside the
/// model, <see cref="Uncovered"/> one why the automation finds no proof although the model describes it.
/// Without either, <see cref="Fuel"/> bounds the instructions of a path through all methods.
/// </summary>
public sealed record ProgramAnalysis(string? Invalid, string? Uncovered, int Fuel)
{
    /// <summary>The token of the method that the reason is about.</summary>
    public int Method { get; init; }

    /// <summary>The IL offset in that method, 0 for the method as a whole.</summary>
    public int Offset { get; init; }
}

/// <summary>
/// Follows every path through every method of a program. The check of the stack is that of
/// <c>Selvage.Program.Program.valid</c> in <c>proofs/Selvage/Program/Paths.lean</c>. It is not trusted: Lean checks
/// the same as part of the obligation, and here the reason gets a name. A second pass asks more than Lean does and is trusted: which <c>Nullable</c> and which struct
/// a value is. Lean knows only that it is one, and the DLL copies as many bytes as the type of the place has (ADR-20, ADR-23). Where that is not enough for the delegates of the program, a third pass, trusted as well, tells their types apart.
/// A fourth one, trusted as well, follows the exact types. The model asks the object for its class, and the compiler of the runtime asks the DLL: for an object of another class than that says, it runs the methods of
/// the wrong class, answers a type test without a look at the object and reads fields that are not there. The type of the entries of a <c>SequenceEqual</c> is one of these types (ADR-14). The rest decides whether the symbolic
/// execution ends: a loop or a recursion would have no bound. Only a rule that compares two arrays or lists (ADR-10) or has
/// Spec.Invariant says what every pass of a loop keeps, and then the method itself may have one. For a comparison in any order the
/// methods it calls may have one as well, which counts equal entries (ADR-14).
/// </summary>
public static class ProgramPaths
{
    /// <summary>More paths than this are not tried; every one of them is a case of the proof.</summary>
    public const int MaxPaths = 512;

    /// <summary>What a pass tells apart. Each one refuses what the one before does, and more.</summary>
    private enum Detail
    {
        /// <summary>What Lean does.</summary>
        Shapes,

        /// <summary>Also one <c>Nullable</c> or struct from another.</summary>
        Values,

        /// <summary>Also one delegate type from another, and which method a delegate is made for.</summary>
        Delegates,

        /// <summary>Also the exact types of all objects, whose numbers then stand in the place of those of the delegates.</summary>
        Types,
    }

    private enum Slot
    {
        /// <summary>
        /// Null in the third pass and the fourth. This and the numbers below it are references: a delegate of a known type is as far below as <see cref="ProgramKind.Delegate"/> says, and in
        /// the fourth pass a value of a known type as far as <see cref="ProgramKind.Type"/> does.
        /// </summary>
        Null = -1,

        /// <summary>A number of 32 bits.</summary>
        I32,
        I64,
        Ref,

        /// <summary>The address of a method. From the third pass on its token stands here.</summary>
        Code,
        Size,

        /// <summary>
        /// A <c>Nullable</c> without a value, which goes into each one: <see cref="ProgramAddresses"/> puts it directly in front of the store, and the extractor has compared
        /// the type with that of the variable.
        /// </summary>
        NoValue,

        /// <summary>The address of a variable about to be set.</summary>
        Address,

        /// <summary>A string where the image describes them. It may be compared with null only; whether two equal ones are the same object is not known.</summary>
        Text,

        /// <summary>The null a string may be compared with.</summary>
        Nothing,

        /// <summary>A <c>BigInteger</c>: only its members compute with it.</summary>
        Big,

        /// <summary>A <c>decimal</c>, the same.</summary>
        Dec,
        Single,
        Double,

        /// <summary>An array of strings (ADR-29). What is read from it is a string and never a mere reference.</summary>
        Texts,

        /// <summary>What <c>Enumerable.Reverse</c> returns (ADR-13). .NET may return the same object twice and the model does not, so only the comparison of two of them takes it.</summary>
        Reversed,

        /// <summary>The address of a variable that builds a text (ADR-40). Only the members of the builder take it.</summary>
        Builder,

        /// <summary>A new builder of a text on the stack. It can be stored to its variable or dropped, but not copied: both would write to the same memory.</summary>
        Built,

        /// <summary>
        /// The address of a struct on which its methods run. It can be read, and only its constructor writes through it. This and
        /// the numbers behind it are the addresses of the variables, counted as in <see cref="ProgramAddresses.OfLocal"/> and <see cref="ProgramAddresses.OfParameter"/>.
        /// </summary>
        This,

        /// <summary>A struct of the assembly. It is a reference in the model as well. In the second pass the token of the struct stands here, a higher number.</summary>
        Value = 0x02000000,

        /// <summary>An <c>ImmutableArray</c> (ADR-77), from the second pass on, with the number of its type added. Only its described members take it, and nothing else goes into its place, null neither.</summary>
        Immutable = 0x60000000,

        /// <summary>
        /// A <c>Nullable</c>. The model knows it as a reference; code that uses it as one is no valid code. In the second pass the token of its class stands here (<see cref="ProgramOptional.Class"/>).
        /// </summary>
        Optional = 0x7E000000,
    }

    private const string OfReverse = "a result of Enumerable.Reverse; two of them can be one object on .NET, and the model does not know when, so pass both directly to Enumerable.SequenceEqual";

    /// <summary>A place that can hold a value: a variable, a parameter, a result or a field. In the fourth pass its type counts only if everything the program puts there is known to have it, and nothing else goes into one of a class of the assembly.</summary>
    /// <param name="Owner">The token of the method or the field, or one of the numbers below.</param>
    private readonly record struct Place(int Owner, int At)
    {
        /// <summary>A note that a query was put into the place (ADR-75), and none about its type.</summary>
        public bool HoldsQuery { get; init; }

        /// <summary>What a call gives to any delegate, and what any delegate returns.</summary>
        public const int Delegates = 0;

        /// <summary>What a call gives to a method of another assembly. Nothing is read from there.</summary>
        public const int Outside = -1;

        /// <summary>Behind the parameters, which count from 0, and in front of the local variables.</summary>
        public const int ResultAt = -1;

        [Verify]
        public static Place Parameter(int method, int at)
        {
            Spec.Requires(at >= 0);
            Spec.Ensures((Place r) => r.Owner == method && r.At == at);

            return new(method, at);
        }

        /// <param name="at">A variable has a number of 16 bits (ECMA-335 III.3.43).</param>
        [Verify]
        public static Place Local(int method, int at)
        {
            Spec.Requires(at >= 0 && at <= 65_535);
            Spec.Ensures((Place r) => r.Owner == method && r.At == -2 - at && r.At < ResultAt);

            return new(method, -2 - at);
        }

        [Verify]
        public static Place Result(int method)
        {
            Spec.Ensures((Place r) => r.Owner == method && r.At == -1);

            return new(method, ResultAt);
        }

        [Verify]
        public static Place Field(int field)
        {
            Spec.Ensures((Place r) => r.Owner == field && r.At == 0);

            return new(field, 0);
        }
    }

    private sealed record Flow(ProgramMethod Method, IReadOnlyDictionary<int, ProgramInstruction> Code, IReadOnlyDictionary<int, IReadOnlyList<int>> Successors);

    private sealed class Stop(ProgramMethod method, string? invalid, string? uncovered, int offset = 0) : Exception
    {
        public ProgramAnalysis Analysis { get; } = new(invalid, uncovered, 0) { Method = method.Token, Offset = offset };
    }

    /// <param name="loops">Whether the method itself may jump back.</param>
    /// <param name="counts">Whether the methods it calls may as well.</param>
    public static ProgramAnalysis Analyze(ProgramImage image, bool loops = false, bool counts = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        // As Program.valid does: where the image is not valid as it is, it may still be one that hands arrays of strings on.
        var analysis = Analyze(image, loops, counts, false);
        return analysis.Invalid is not null && image.HasTexts && Analyze(image, loops, counts, true) is { Invalid: null } handed ? handed : analysis;
    }

    /// <param name="handed">
    /// Whether an array of strings may go on as a mere object, for example as <c>IReadOnlyList&lt;string&gt;</c>. Any object may then be one, so no entry is read
    /// from an array of other objects.
    /// </param>
    private static ProgramAnalysis Analyze(ProgramImage image, bool loops, bool counts, bool handed)
    {
        try
        {
            var flows = image.Methods.Where(m => m.Body.Length > 0).ToDictionary(m => m.Token, m => Follow(image, m, handed, Detail.Shapes));
            foreach (var flow in flows.Values)
            {
                Follow(image, flow.Method, handed, Detail.Values);
            }

            foreach (var flow in flows.Values)
            {
                EndsInThrow(image, flow);
                Assigned(image, flow);
            }

            var told = new Lazy<bool>(() => Told(image, flows.Values, handed));
            foreach (var flow in flows.Values)
            {
                Dispatched(image, flow);
                Handed(image, flow, told);
            }

            // Where a value of an unknown type is put, what is read there has one as well. That can be known only after the reading method was followed.
            var open = Initialized(image);
            int known;
            do
            {
                known = open.Count;
                foreach (var flow in flows.Values)
                {
                    Follow(image, flow.Method, handed, Detail.Types, open);
                }
            }
            while (open.Count > known);

            var (paths, apart) = Count(image, flows, image.Entry, [], [], loops, counts);
            return paths + apart > MaxPaths
                ? new ProgramAnalysis(null, $"the method has more than {Text(MaxPaths)} paths", 0) { Method = image.Entry }
                : new ProgramAnalysis(null, null, image.Methods.Sum(m => m.Code.Instructions.Count));
        }
        catch (Stop stop)
        {
            return stop.Analysis;
        }
    }

    /// <summary>The places into which an initializer puts something that is not known to have their type, also by way of another such place.</summary>
    private static HashSet<Place> Initialized(ProgramImage image)
    {
        var open = new HashSet<Place>();
        int known;
        do
        {
            known = open.Count;
            open.UnionWith(image.Puts.Where(p => !image.Types.Converts(p.Type, p.Into) || (p.From is { } from && open.Contains(new(from.Owner, from.At)))).Select(p => new Place(p.Owner, p.At)).ToList());
        }
        while (open.Count > known);

        return open;
    }

    /// <summary>What the stack is where two paths meet: a string, where one of them brings a string and the other null (ADR-25).</summary>
    /// <param name="types">The types, in the fourth pass. Two of them meet as one of both, and with an array of strings nothing is known any more where the other type is not.</param>
    private static Slot[]? Join(Slot[] one, Slot[] other, ProgramTypes? types)
    {
        static Slot? Meet(Slot a, Slot b) => a == b ? a : (Plain(a), Plain(b)) switch
        {
            (Slot.Ref, Slot.Ref) => a == Slot.Null ? b : b == Slot.Null ? a : Slot.Ref,
            (Slot.Ref, Slot.Text or Slot.Texts) => b,
            (Slot.Text or Slot.Texts, Slot.Ref) => a,
            _ => null,
        };
        Slot? Typed(Slot a, Slot b) => Meet(a, b) is var slot && (types is null || a == b || a == Slot.Null || b == Slot.Null || slot is null) ? slot
            : types.Meet(Exact(types, a), Exact(types, b)) is > 0 and var type ? Slot.Null - type
            // What is a query on one path must not be forgotten.
            : types.IsQuery(Exact(types, a)) || types.IsQuery(Exact(types, b)) ? null : Slot.Ref;
        var met = one.Zip(other, Typed).ToList();
        return one.Length != other.Length || met.Contains(null) ? null : [.. met.Select(s => s!.Value)];
    }

    /// <summary>The type of a value in the fourth pass, or 0.</summary>
    private static int Exact(ProgramTypes types, Slot slot) => slot < Slot.Null ? Slot.Null - slot : slot switch { Slot.Text => types.Text, Slot.Texts => types.Texts, _ => 0 };

    /// <summary>What the first two passes have in the place of a value of the other two.</summary>
    private static Slot Plain(Slot slot) => slot < 0 ? Slot.Ref : (int)slot >> 24 is (int)HandleKind.MethodDefinition or SyntheticTokens.Predicates >> 24 ? Slot.Code : slot;

    /// <summary>Visits every offset with the stack of the first path that reaches it, and again where another path makes it a wider one.</summary>
    /// <param name="open">For the fourth pass the places whose type does not count. It adds those it finds.</param>
    private static Flow Follow(ProgramImage image, ProgramMethod method, bool handed, Detail detail, HashSet<Place>? open = null)
    {
        var code = method.Code.Instructions.ToDictionary(i => i.Offset);
        var shapes = new Dictionary<int, Slot[]>();
        // The exception is one of the type the clause or the start of the filter names.
        Slot[] Caught(ProgramRegion region) => region.Catches is not { } type ? [] : [detail == Detail.Types ? Shape(image, ProgramKind.Object with { Type = image.CaughtTypes.GetValueOrDefault(type) }, detail)!.Value : Slot.Ref];
        var work = new Stack<(int Offset, Slot[] Stack)>([.. method.Code.Regions.Select(r => (r.Handler, Caught(r))),
            .. method.Code.Regions.Where(r => r.Filter is not null).Select(r => (r.Body, Caught(r))), (0, [])]);
        if (method.Code.MaxStack < 2 && method.Code.Regions.Any(r => r.Filter is { } filter && filter != r.Body))
        {
            throw new Stop(method, $"The method {method.Name} has an invalid path: the test of the type at the start of a filter needs two places on the stack.", null);
        }

        var empty = method.Code.Regions.Select(r => r.Start).ToHashSet();
        while (work.TryPop(out var at))
        {
            Stop Invalid(string what) => new(method, detail == Detail.Types ? $"The method {method.Name} uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset {Text(at.Offset)}); that is outside the profile."
                : detail > Detail.Shapes ? $"The method {method.Name} uses a Nullable, an ImmutableArray or a struct as one of another type (IL offset {Text(at.Offset)}); that is outside the profile."
                : $"The method {method.Name} has an invalid path: {what} (IL offset {Text(at.Offset)}).", null, at.Offset);
            if (shapes.TryGetValue(at.Offset, out var known))
            {
                if (Join(known, at.Stack, detail == Detail.Types ? image.Types : null) is not { } wider)
                {
                    throw Invalid("paths meet here with different values on the stack" + (known.Zip(at.Stack).Any(p => (p.First == Slot.Reversed) != (p.Second == Slot.Reversed)) ? $", on one of them {OfReverse}" : ""));
                }

                if (wider.AsSpan().SequenceEqual(known))
                {
                    continue;
                }

                at.Stack = wider;
            }

            if (at.Stack.Length > 0 && empty.Contains(at.Offset))
            {
                throw Invalid("a try starts with values on the stack");
            }

            if (!code.TryGetValue(at.Offset, out var instruction))
            {
                throw Invalid("no instruction starts here");
            }

            if (at.Stack.Length > method.Code.MaxStack + (method.Code.Between.Contains(at.Offset) ? 2 : 0))
            {
                throw Invalid("the stack is deeper than the method header allows");
            }

            shapes[at.Offset] = at.Stack;
            if (detail == Detail.Types && !method.TakesQuery && Escapes(image, method, instruction, at.Stack, open!))
            {
                throw new Stop(method, $"The method {method.Name} uses a query of Where or Select for something else than another Where or Select, ToArray or ToList (IL offset {Text(at.Offset)}). .NET reads the source only when somebody reads the query, and nobody else may have it "
                    + "until then; so end the query with ToArray() or ToList() here, or give the condition to Any, Count or First directly.", null, at.Offset);
            }

            if (After(image, method, instruction, at.Stack, handed, detail, open ?? []) is not { } after)
            {
                // C# compares a length with 0 as it is; only the conversion to int gives the model a number.
                var tests = instruction is { Op: ProgramOp.Core, Core: CilOp.Brfalse or CilOp.Brtrue } && at.Stack.AsSpan().EndsWith([Slot.Size]);
                var compares = instruction is { Op: ProgramOp.CgtUn } or { Op: ProgramOp.Core, Core: CilOp.Ceq } && at.Stack.AsSpan().EndsWith([Slot.Size, Slot.I32]);
                throw Invalid("the instruction finds other values than it needs, " + (tests || compares
                    ? "a length of an array that is not converted to int; C# compares it with 0 like that, so write a.Length < 1 or a.Length >= 1"
                    : at.Stack.TakeLast(Taken(image, instruction)).Contains(Slot.Reversed) ? OfReverse : "or one of a type outside the profile"));
            }

            foreach (var next in after)
            {
                work.Push(next);
            }
        }

        return new Flow(method, code, ProgramRegions.Runs(method.Code, shapes.Keys.ToHashSet()));
    }

    /// <summary>
    /// Whether the instruction gives a query away: it returns it, stores it anywhere but in a local variable of its type, compares it, or calls something else with it than what a query goes into. The model knows a query
    /// only by what the described methods do with it, and .NET has other objects there than the model. It notes the local variables that hold one.
    /// </summary>
    private static bool Escapes(ProgramImage image, ProgramMethod method, ProgramInstruction i, Slot[] stack, HashSet<Place> open)
    {
        bool IsQuery(Slot value) => image.Types.IsQuery(Exact(image.Types, value));
        var taken = i.Op switch
        {
            ProgramOp.Core when i.Core is CilOp.Nop or CilOp.Br or CilOp.Dup or CilOp.Pop or CilOp.LdcI4 or CilOp.LdcI8 => 0,
            ProgramOp.Ldnull or ProgramOp.Ldstr or ProgramOp.Ldsfld or ProgramOp.Ldftn or ProgramOp.LdcR4 or ProgramOp.LdcR8 or ProgramOp.Place or ProgramOp.Unset or ProgramOp.Leave => 0,
            _ => Taken(image, i),
        };
        var at = stack.TakeLast(taken).Select(IsQuery).ToList();
        if (i.Op == ProgramOp.Stloc && at is [true] && image.Types.WithQuery(Known(image, method.Locals[(int)i.Operand])) > 0)
        {
            open.Add(Place.Local(method.Token, (int)i.Operand) with { HoldsQuery = true });
            return false;
        }

        return i.Op == ProgramOp.Call && image.Methods.Any(m => m.Token == i.Operand && m.TakesQuery) ? at.Skip(1).Contains(true) : at.Contains(true);
    }

    private static Slot? Shape(ProgramImage image, ProgramKind kind, Detail detail) => kind.Shape switch
    {
        ProgramShape.Bool => Slot.I32,
        ProgramShape.Array when detail > Detail.Shapes && image.Types.ArgumentOf(kind.Type, ProgramTypes.Immutable) != 0 => Slot.Immutable + kind.Type,
        ProgramShape.Reference when detail == Detail.Delegates && kind.Delegate > 0 => Slot.Null - kind.Delegate,
        ProgramShape.Reference when image.Structs.Contains(kind.Class) => detail > Detail.Shapes ? (Slot)kind.Class : Slot.Value,
        ProgramShape.Reference when ProgramOptional.IsClass(kind.Class) => detail > Detail.Shapes ? (Slot)kind.Class : Slot.Optional,
        ProgramShape.Reference when kind.Class == ProgramStrings.Class => Slot.Text,
        ProgramShape.Array when kind.Class == ProgramStrings.Class => Slot.Texts,
        ProgramShape.Reference or ProgramShape.Array or ProgramShape.List when detail == Detail.Types && Known(image, kind) is > 0 and var type => Slot.Null - type,
        ProgramShape.Reference or ProgramShape.Array or ProgramShape.List => Slot.Ref,
        ProgramShape.Single => Slot.Single,
        ProgramShape.Double => Slot.Double,
        ProgramShape.BigInteger => Slot.Big,
        ProgramShape.Decimal => Slot.Dec,
        _ => kind.IsInteger ? kind.IsWide ? Slot.I64 : Slot.I32 : null,
    };

    /// <summary>The exact type of a value, or 0. An object of a class of the assembly has the type of the class.</summary>
    private static int Known(ProgramImage image, ProgramKind kind) => kind.Type > 0 ? kind.Type : image.Types.OfClass(kind.Class);

    /// <summary>Where the instruction continues and with which stack (the last value is on top); <c>null</c> if it is invalid here.</summary>
    private static List<(int Offset, Slot[] Stack)>? After(ProgramImage image, ProgramMethod method, ProgramInstruction i, Slot[] stack, bool handed, Detail detail, HashSet<Place> open)
    {
        var told = detail >= Detail.Delegates;
        var typed = detail == Detail.Types;
        var types = image.Types;
        // Only the described methods of Nullable and string themselves look into the object that stands for the value.
        var inside = ProgramOptional.IsClass(method.Owner) || method.Owner == ProgramStrings.Class;
        ProgramKind Inner(ProgramKind kind) => method.ReadsImmutable && types.ArgumentOf(kind.Type, ProgramTypes.Immutable) is not 0 and var entry ? kind with { Type = types.ArrayOf(entry) } : kind;
        Slot? Shape(ProgramKind kind) => ProgramPaths.Shape(image, Inner(kind), detail) is var slot && slot is Slot.Text or >= Slot.Optional && inside ? Slot.Ref : slot;
        // Null is a string as well, and an array of strings. For a method outside the assembly both are objects.
        bool FitsPlain(Slot? want, Slot value, bool outside) => want == value || (value == Slot.NoValue && want >= Slot.Optional) || (want is Slot.Text or Slot.Texts && value == Slot.Ref) || (want == Slot.Ref && ((outside && value == Slot.Text) || ((outside || handed) && value == Slot.Texts)));
        // A method that a virtual call runs gets what the call gives to the method it names, and that call returns what it returns.
        bool IsOpen(Place place) => open.Contains(place) || image.Overrides.Any(o => (place.At >= 0 && o.Target == place.Owner && open.Contains(place with { Owner = o.Method }))
            || (place.At == Place.ResultAt && o.Method == place.Owner && open.Contains(place with { Owner = o.Target })));
        // What stands in a place, for a reader and for what is put there. One of a class of the assembly holds nothing else.
        Slot? In(Place place, ProgramKind kind) => Shape(kind) is var slot && typed && slot < Slot.Null && !types.IsClass(Exact(types, slot.Value)) && IsOpen(place) ? Slot.Ref : slot;
        // Where a delegate type is asked for, only null and a delegate that is known to have it will do. As an object nothing is known about, a delegate goes anywhere.
        bool Fits(Slot? want, Slot value, bool outside = false, Place? into = null) => want == value || (typed ? want is { } slot && FitsPlain(Plain(slot), Plain(value), outside) && (FitsExactly(slot, value) || Opens(slot, value, into))
            : want < 0 ? value == Slot.Null : FitsPlain(want, Plain(value), outside));
        // Where a type is asked for, only null and what is known to be one of it.
        bool FitsExactly(Slot want, Slot value) => value == Slot.Null || Exact(types, want) is var type && (type == 0 || types.Converts(Exact(types, value), type));
        // C# puts a class of another assembly into a place for one of its interfaces, which the DLL does not say. A type that is known to be another one stays refused.
        bool Opens(Slot want, Slot value, Place? into)
        {
            if (into is not { } place || want >= Slot.Null || types.IsClass(Exact(types, want)) || !types.MayConvert(Exact(types, value), Exact(types, want)))
            {
                return false;
            }

            open.Add(place);
            return true;
        }

        bool NoText(IEnumerable<ProgramKind> kinds) => kinds.All(k => Shape(k) is var slot && slot != Slot.Text && (handed || slot != Slot.Texts));
        Slot? Parameter(long index) => index < method.Parameters.Count ? In(Place.Parameter(method.Token, (int)index), method.Parameters[(int)index]) : null;
        Slot? Local(long index) => index < method.Locals.Count ? In(Place.Local(method.Token, (int)index), method.Locals[(int)index]) : null;
        List<(int, Slot[])> Next(int taken, params Slot[] results) => [(i.Next, [.. stack[..^taken], .. results])];
        List<(int, Slot[])>? Push(Slot? slot) => slot is { } s ? Next(0, s) : null;
        List<(int, Slot[])> Branch(int taken) => [((int)i.Operand, stack[..^taken]), (i.Next, stack[..^taken])];
        var plain = Array.ConvertAll(stack, Plain);
        bool Top(params Slot[] slots) => plain.AsSpan().EndsWith(slots);
        bool Store(Slot? slot, Place into) => stack.Length > 0 && Fits(slot, stack[^1], into: into);
        var isNull = Top(Slot.Ref, Slot.Nothing) || Top(Slot.Text, Slot.Nothing) || Top(Slot.Texts, Slot.Nothing);
        // An address on the stack would show what is stored to its variable.
        bool Set(Slot? slot, long variable, Place into) => Store(slot, into) && !stack.Contains(Slot.This + (int)variable);
        var self = Slot.This + (int)ProgramAddresses.OfParameter(0);
        var structs = image.Structs;
        bool OnStruct(ProgramMethod m) => !m.IsStatic && structs.Contains(m.Owner);
        // The struct itself, or the one in the variable with the address.
        Slot? Held(Slot of) => of is >= Slot.This and < Slot.Value ? Shape(((of - Slot.This) % 2 == 1 ? method.Parameters : method.Locals)[(of - Slot.This) / 2]) : of;
        bool Holds(ProgramField f, Slot of) => Held(Plain(of)) == (structs.Contains(f.Owner) ? Shape(ProgramKind.Of(f.Owner)) : Slot.Ref) && (!typed || FitsExactly(Shape(ProgramKind.Of(f.Owner))!.Value, of));
        var onThis = OnStruct(method) && i.Operand == 0;
        var pair = plain.Length >= 2 && plain[^1] == plain[^2] ? plain[^1] : (Slot?)null;
        var numbers = pair is Slot.I32 or Slot.I64;
        var comparable = numbers || pair is Slot.Single or Slot.Double;
        // Whether two arrays of strings are one object says nothing about the strings in them.
        var objects = pair is Slot.Ref or Slot.Texts || Top(Slot.Ref, Slot.Texts) || Top(Slot.Texts, Slot.Ref);
        // Without a callee the arguments go into the runtime, which has to find in them what their types say.
        List<(int, Slot[])>? Call(IReadOnlyList<ProgramKind> parameters, ProgramKind? returns, bool outside = true, int? callee = null, int first = 0)
        {
            Place? Into(int p) => callee is { } to && first + p >= 0 ? Place.Parameter(to, first + p) : null;
            for (var p = 0; p < parameters.Count; p++)
            {
                var below = parameters.Count - p;
                if (stack.Length < below || !Fits(Into(p) is { } into ? In(into, parameters[p]) : Shape(parameters[p]), stack[^below], outside, Into(p)))
                {
                    return null;
                }
            }

            return returns is null ? Next(parameters.Count) : (callee is { } from ? In(Place.Result(from), returns.Value) : Shape(returns.Value)) is { } result ? Next(parameters.Count, result) : null;
        }

        // The delegate a constructor makes and Invoke is called on.
        ProgramKind Made(ProgramExternal type) => ProgramKind.Object with { Delegate = type.Delegate, Type = type.Type };

        // ProgramAddresses has made every other call of a constructor a newobj.
        List<(int, Slot[])>? CallOnStruct(ProgramMethod m)
            => m.Returns is not null && stack.Length >= m.Parameters.Count && stack[^m.Parameters.Count] is >= Slot.This and < Slot.Value && Held(stack[^m.Parameters.Count]) == Shape(m.Parameters[0]) && Call([.. m.Parameters.Skip(1)], m.Returns, false, m.Token, 1) is [var (next, after)]
                ? [(next, [.. after[..^2], after[^1]])] : null;

        // Whether a delegate of the type gives the method values of the types it takes, and gets back one of the type it says.
        bool Runs(ProgramExternal type, int token) => type.Delegate > 0 && image.Methods.FirstOrDefault(m => m.Token == token) is { } method
            && (type.Returns is null ? method.Returns is null : method.Returns is { } made && In(Place.Result(token), made) is { } result
                && Fits(In(Place.Result(Place.Delegates), type.Returns.Value), result, into: Place.Result(Place.Delegates)))
            && (method.IsStatic ? 0 : 1) is var first && method.Parameters.Count - first == type.Parameters.Count && Enumerable.Range(0, type.Parameters.Count).All(p => (Takes: method.Parameters[first + p], Gives: type.Parameters[p]) is var at
                && In(Place.Parameter(Place.Delegates, p), at.Gives) is { } given && Place.Parameter(token, first + p) is var into && Fits(In(into, at.Takes), given, into: into));

        // The object a delegate is made on is the first argument of its method, and nothing at the call compares its type.
        bool Binds(int token, Slot target) => image.Methods.FirstOrDefault(m => m.Token == token) is { IsStatic: true }
            || (image.Methods.FirstOrDefault(m => m.Token == token) is { } method && Place.Parameter(token, 0) is var into && Fits(In(into, method.Parameters[0]), target, into: into));

        var called = image.Methods.FirstOrDefault(m => m.Token == i.Operand);
        var external = image.Externals.FirstOrDefault(e => e.Token == i.Operand);
        var opaque = external is { OnlyBeforeThrow: true };
        switch (i.Op)
        {
            case ProgramOp.Core:
                return i.Core switch
                {
                    CilOp.Nop => Next(0),
                    CilOp.Ldarg => onThis ? Next(0, self) : Push(Parameter(i.Operand)),
                    CilOp.LdcI4 => Next(0, Slot.I32),
                    CilOp.LdcI8 => Next(0, Slot.I64),
                    CilOp.Dup => stack.Length > 0 && !Top(Slot.Address) && !Top(Slot.Built) ? Next(0, stack[^1]) : null,
                    CilOp.Pop => stack.Length > 0 && Top(Slot.Address) == (i.Operand == ProgramAddresses.Target) ? Next(1) : null,
                    CilOp.ConvI8 => Top(Slot.I32) || Top(Slot.I64) ? Next(1, Slot.I64) : null,
                    CilOp.Br => [((int)i.Operand, stack)],
                    CilOp.Brfalse or CilOp.Brtrue => Top(Slot.I32) || Top(Slot.I64) || Top(Slot.Ref) || Top(Slot.Text) || Top(Slot.Texts) ? Branch(1) : null,
                    CilOp.Beq or CilOp.Bne => comparable || objects ? Branch(2) : null,
                    CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt => comparable ? Branch(2) : null,
                    CilOp.Ret => method.Returns is null ? (stack.Length == 0 ? [] : null) : stack.Length == 1 && Store(In(Place.Result(method.Token), method.Returns.Value), Place.Result(method.Token)) ? [] : null,
                    CilOp.Ceq => comparable || objects || isNull ? Next(2, Slot.I32) : null,
                    CilOp.Cgt or CilOp.Clt => comparable ? Next(2, Slot.I32) : null,
                    _ => numbers ? Next(2, pair!.Value) : null,
                };
            case ProgramOp.Starg:
                return !onThis && Set(Parameter(i.Operand), ProgramAddresses.OfParameter(i.Operand), Place.Parameter(method.Token, (int)i.Operand)) ? Next(1) : null;
            case ProgramOp.Ldloc when typed && open.Contains(Place.Local(method.Token, (int)i.Operand) with { HoldsQuery = true }):
                // With a value of an unknown type it is not known any more whether it is a query.
                return Local(i.Operand) is < Slot.Null and var held ? Push(Slot.Null - types.WithQuery(Exact(types, held))) : null;
            case ProgramOp.Ldloc:
                return Push(Local(i.Operand));
            case ProgramOp.Stloc when i.Operand < method.Locals.Count && method.Locals[(int)i.Operand] == ProgramBuilder.Kind:
                return Top(Slot.Built) ? Next(1) : null;
            case ProgramOp.Stloc:
                return Set(Local(i.Operand), ProgramAddresses.OfLocal(i.Operand), Place.Local(method.Token, (int)i.Operand)) ? Next(1) : null;
            case ProgramOp.LdcR4:
                return Next(0, Slot.Single);
            case ProgramOp.LdcR8:
                return Next(0, Slot.Double);
            case ProgramOp.Neg when Top(Slot.Single) || Top(Slot.Double):
                return Next(0);
            case ProgramOp.Ldnull:
                return Next(0, i.Operand switch { ProgramAddresses.NoValue => Slot.NoValue, ProgramAddresses.Target => Slot.Address, ProgramStrings.Compared => Slot.Nothing, _ => told ? Slot.Null : Slot.Ref });
            case ProgramOp.Ldstr:
                return Next(0, typed ? Slot.Null - types.Text : Slot.Ref);
            case ProgramOp.Neg or ProgramOp.Not:
                return Top(Slot.I32) || Top(Slot.I64) ? Next(0) : null;
            case ProgramOp.Num or ProgramOp.NumOvf:
                return numbers ? Next(2, pair!.Value) : null;
            case ProgramOp.Shift:
                return Top(Slot.I32, Slot.I32) || Top(Slot.I64, Slot.I32) ? Next(1) : null;
            case ProgramOp.ConvI4 when Top(Slot.Size):
                return Next(1, Slot.I32);
            case ProgramOp.Conv or ProgramOp.ConvI4 or ProgramOp.ConvOvf:
                return Top(Slot.I32) || Top(Slot.I64) ? Next(1, i.Operand == 1 ? Slot.I64 : Slot.I32) : null;
            case ProgramOp.CgtUn or ProgramOp.CltUn:
                return comparable || ((pair == Slot.Ref || isNull) && i.Op == ProgramOp.CgtUn) ? Next(2, Slot.I32) : null;
            case ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn:
                return comparable ? Branch(2) : null;
            case ProgramOp.Switch:
                return Top(Slot.I32) ? i.Targets.Append(i.Next).Select(t => (t, stack[..^1])).ToList() : null;
            case ProgramOp.Ldfld:
                return Field(image, i) is { } read && stack.Length > 0 && Holds(read, stack[^1]) && In(Place.Field(read.Token), read.Kind) is { } value ? Next(1, value) : null;
            case ProgramOp.Stfld:
                // Only the constructor of a struct writes to it, and only to the one it makes.
                return Field(image, i) is { } written && stack.Length > 1 && Store(In(Place.Field(written.Token), written.Kind), Place.Field(written.Token)) && Holds(written, stack[^2])
                    && (!structs.Contains(written.Owner) || (stack[^2] == self && OnStruct(method) && method.Returns is null && written.Owner == method.Owner)) ? Next(2) : null;
            case ProgramOp.Ldsfld when told && image.Statics.FirstOrDefault(s => s.Token == i.Operand) is { Method: not 0 } cached:
                return image.Externals.Any(e => e.Kind == ExternalKind.DelegateNew && e.Delegate == cached.Delegate && e.Type == cached.Type && Runs(e, cached.Method)) ? Push(Shape(ProgramKind.Object with { Delegate = cached.Delegate, Type = cached.Type })) : null;
            case ProgramOp.Ldsfld when typed && image.Statics.First(s => s.Token == i.Operand) is var constant:
                return Push(In(Place.Field(constant.Token), ProgramKind.Object with { Type = constant.Type }));
            case ProgramOp.Ldsfld:
                return Next(0, Slot.Ref);
            case ProgramOp.Stsfld:
                return Top(Slot.Ref) ? Next(1) : null;
            case ProgramOp.Ldlen:
                return Top(Slot.Ref) || Top(Slot.Texts) ? Next(1, Slot.Size) : null;
            case ProgramOp.LdelemRef when Top(Slot.Texts, Slot.I32):
                return Next(2, Slot.Text);
            case ProgramOp.Ldelem:
                return Top(Slot.Ref, Slot.I32) ? Next(2, Slot.I32) : null;
            case ProgramOp.Newarr:
                return Top(Slot.I32) && image.Entries.TryGetValue((int)i.Operand, out var entry) && Shape(ProgramKind.ArrayOf(entry) with { Type = types.ArrayOf(entry.Type) }) is { } array ? Next(1, array) : null;
            case ProgramOp.Stelem:
                return Top(Slot.Ref, Slot.I32, i.Operand == 1 ? Slot.I64 : Slot.I32) ? Next(3) : null;
            // A string goes only into an array of strings, so that no other load brings it back as a reference.
            case ProgramOp.StelemRef:
                return Top(Slot.Ref, Slot.I32, Slot.Ref) || Top(Slot.Texts, Slot.I32, Slot.Ref) || Top(Slot.Texts, Slot.I32, Slot.Text) ? Next(3) : null;
            case ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef:
                return Top(Slot.Ref, Slot.I32) && !(handed && i.Op == ProgramOp.LdelemRef) ? Next(2, i.Op switch { ProgramOp.LdelemI4 => Slot.I32, ProgramOp.LdelemI8 => Slot.I64, _ => typed ? Shape(ProgramKind.Object with { Type = types.EntryOf(Exact(types, stack[^2])) })!.Value : Slot.Ref }) : null;
            // The runtime may answer for the type of the place, so what is known about that has to be true.
            case ProgramOp.Isinst or ProgramOp.Castclass:
                return Top(Slot.Ref) && !(typed && stack[^1] == Slot.Ref) ? Next(1, typed && Shape(ProgramKind.Of((int)i.Operand)) is < Slot.Null and var asked ? asked : stack[^1]) : null;
            case ProgramOp.Ldftn:
                return called is null || NoText(called.Returns is { } made ? [.. called.Parameters, made] : called.Parameters) ? Next(0, told ? (Slot)i.Operand : Slot.Code) : null;
            case ProgramOp.CaughtIs:
                return Top(Slot.Ref) ? Next(1, Slot.I32) : null;
            case ProgramOp.Endfilter:
                // Its handler starts with the exception on the stack, whatever leads to it.
                return stack is [Slot.I32] ? [] : null;
            case ProgramOp.Leave:
                return [((int)i.Operand, [])];
            case ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.ThrowNull:
                return [];
            case ProgramOp.Throw:
                return Top(Slot.Ref) ? [] : null;
            case ProgramOp.Unset:
                return Next(0);
            case ProgramOp.Place:
                return Next(0, Slot.Builder);
            case ProgramOp.TryGet:
                return Call(image.Externals.First(e => e.Token == i.Called).Parameters, ProgramKind.Int32);
            case ProgramOp.AsThis:
                return stack.Length > 0 && stack[^1] is >= Slot.Value and < Slot.Optional ? Next(1, Slot.This + (int)i.Operand) : null;
            case ProgramOp.Newobj:
                return called is not null ? Call(called.Parameters.Skip(1).ToList(), ProgramKind.Of(called.Owner), false, called.Token, 1)
                    : opaque ? Call(external!.Parameters, ProgramKind.Object with { Type = external.Type }, callee: Place.Outside)
                    : external is { Kind: ExternalKind.Builder } ? image.HasTexts && external.Operation == ProgramBuilder.Start && Top(Slot.I32, Slot.I32) ? Next(2, Slot.Built) : null
                    : external is { Kind: ExternalKind.Decimal } ? Call(external.Parameters, external.Returns, false)
                    : external is { Kind: ExternalKind.DelegateNew } && Top(Slot.Ref, Slot.Code) && (!told || Runs(external, (int)stack[^1])) && (!typed || Binds((int)stack[^1], stack[^2])) ? Next(2, Shape(Made(external))!.Value) : null;
            default:
                // Dispose runs the method of the class as well.
                return typed && called is { Owner: 0 } && stack[^1] == Slot.Ref ? null
                    : called is not null && OnStruct(called) ? i.Op == ProgramOp.Call ? CallOnStruct(called) : null
                    : called is not null ? Call(called.Parameters, called.Returns, false, called.Token)
                    : opaque ? Call(external!.Parameters, external.Returns, callee: Place.Outside)
                    : external?.Kind switch
                    {
                        ExternalKind.ObjectInit => Call([ProgramKind.Object], null),
                        ExternalKind.DelegateInvoke when i.Op == ProgramOp.Callvirt && !(told && external.Delegate == 0) && !(typed && external.Type == 0) && NoText(external.Returns is { } answer ? [.. external.Parameters, answer] : external.Parameters)
                            => Call([Made(external), .. external.Parameters], external.Returns, false, Place.Delegates, -1),
                        ExternalKind.Join or ExternalKind.JoinAll or ExternalKind.Character or ExternalKind.IntText or ExternalKind.TextNumber when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns, false),
                        // A list of strings is an array of them for the check, and nothing here reads its entries.
                        ExternalKind.Ask when i.Op == ProgramOp.Call => Top(Slot.Ref, Slot.I64) || Top(Slot.Texts, Slot.I64) || Top(Slot.Ref, Slot.Big) || Top(Slot.Texts, Slot.Big) ? Next(2, Slot.I64) : null,
                        ExternalKind.ListCount or ExternalKind.ListItem or ExternalKind.ReadOnlyItem or ExternalKind.SequenceLength or ExternalKind.SequenceItem when i.Op == ProgramOp.Callvirt => Call(external.Parameters, external.Returns),
                        ExternalKind.ComparerNew or ExternalKind.SequenceEqual or ExternalKind.SequenceNew or ExternalKind.SequenceAdd when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns),
                        ExternalKind.ReverseInts when i.Op == ProgramOp.Call => Top(Slot.Ref) && Call(external.Parameters, external.Returns) is not null ? Next(1, Slot.Reversed) : null,
                        ExternalKind.IteratorEqual when i.Op == ProgramOp.Call => pair == Slot.Reversed ? Next(2, Slot.I32) : null,
                        ExternalKind.BigInteger or ExternalKind.Decimal when i.Op == ProgramOp.Call => Call(external.Parameters, external.Returns, false),
                        ExternalKind.Builder when i.Op == ProgramOp.Call && image.HasTexts && stack.Length >= external.Parameters.Count && stack[^external.Parameters.Count] == Slot.Builder
                            && Call([.. external.Parameters.Skip(1)], external.Returns, false) is [var (after, left)] => [(after, external.Returns is null ? left[..^1] : [.. left[..^2], left[^1]])],
                        _ => null,
                    };
        }
    }

    /// <summary>How many values from the top of the stack the instruction takes. This only finds the reason why it is refused, so that a value further below is not blamed.</summary>
    private static int Taken(ProgramImage image, ProgramInstruction i)
    {
        var called = image.Methods.FirstOrDefault(m => m.Token == i.Operand);
        var external = image.Externals.FirstOrDefault(e => e.Token == i.Operand);
        return i.Op switch
        {
            ProgramOp.Ldloc => 0,
            ProgramOp.Core when i.Core == CilOp.Ldarg => 0,
            // The address of the method and the object it runs on.
            ProgramOp.Newobj when external is { Kind: ExternalKind.DelegateNew } => 2,
            ProgramOp.Newobj when external is { Kind: ExternalKind.Builder } => 2,
            ProgramOp.Newobj => called is not null ? called.Parameters.Count - 1 : external?.Parameters.Count ?? 0,
            // The delegate itself is none of its parameters.
            ProgramOp.Callvirt when external is { Kind: ExternalKind.DelegateInvoke } => external.Parameters.Count + 1,
            ProgramOp.Call or ProgramOp.Callvirt => called?.Parameters.Count ?? external?.Parameters.Count ?? 0,
            ProgramOp.Stelem or ProgramOp.StelemRef => 3,
            ProgramOp.TryGet => 2,
            ProgramOp.Num or ProgramOp.NumOvf or ProgramOp.Shift or ProgramOp.CgtUn or ProgramOp.CltUn or ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn
                or ProgramOp.Stfld or ProgramOp.Ldelem or ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef => 2,
            ProgramOp.Core when i.Core is not (CilOp.Dup or CilOp.Pop or CilOp.ConvI8 or CilOp.Brfalse or CilOp.Brtrue or CilOp.Ret) => 2,
            _ => 1,
        };
    }

    private static ProgramField? Field(ProgramImage image, ProgramInstruction i) => image.Fields.FirstOrDefault(f => f.Token == i.Operand);

    /// <summary>
    /// A local variable that holds a struct starts with zeros, which the model does not say: there it has no value, and a run that uses it gets stuck (<c>Image.unset</c> in
    /// <c>Model.lean</c>). So this check is not trusted; it gives the reason. C# sets every variable before it reads it, except one without any number or reference in it; code that does not is refused. The same holds for any variable whose new value a constructor writes in place: if it throws, a part of the
    /// new value stands there, and the model does not say which. C# writes in place inside a <c>try</c> only where nobody can read that.
    /// </summary>
    private static void Assigned(ProgramImage image, Flow flow)
    {
        IEnumerable<long> Structs(IReadOnlyList<ProgramKind> kinds, Func<long, long> number) => kinds.Select((k, i) => (Kind: k, Index: (long)i)).Where(v => Shape(image, v.Kind, Detail.Shapes) == Slot.Value).Select(v => number(v.Index));
        var parameters = Structs(flow.Method.Parameters, ProgramAddresses.OfParameter).ToHashSet();
        var structs = Structs(flow.Method.Locals, ProgramAddresses.OfLocal).Concat(parameters).ToHashSet();
        var known = new Dictionary<int, HashSet<long>>();
        var work = new Stack<(int Offset, HashSet<long> Set)>(structs.Count == 0 ? [] : [(0, parameters)]);
        while (work.TryPop(out var at))
        {
            // Only what every path to the instruction has set counts.
            if (known.TryGetValue(at.Offset, out var before))
            {
                if (before.IsSubsetOf(at.Set))
                {
                    continue;
                }

                at.Set.IntersectWith(before);
            }

            known[at.Offset] = at.Set;
            var i = flow.Code[at.Offset];
            var variable = i.Op switch
            {
                ProgramOp.Unset => i.Operand,
                ProgramOp.Ldloc or ProgramOp.Stloc => ProgramAddresses.OfLocal(i.Operand),
                ProgramOp.Starg => ProgramAddresses.OfParameter(i.Operand),
                ProgramOp.Core when i.Core == CilOp.Ldarg => ProgramAddresses.OfParameter(i.Operand),
                _ => -1,
            };
            if (i.Op is ProgramOp.Ldloc or ProgramOp.Core && structs.Contains(variable) && !at.Set.Contains(variable))
            {
                throw new Stop(flow.Method, $"The method {flow.Method.Name} reads a struct in {(i.Op == ProgramOp.Ldloc ? "a local variable that it has not set on every path" : "a parameter that a constructor may have left half written")} (IL offset {Text(at.Offset)}).", null, at.Offset);
            }

            HashSet<long> after = [.. at.Set];
            if (i.Op is ProgramOp.Stloc or ProgramOp.Starg)
            {
                after.Add(variable);
            }
            else if (i.Op == ProgramOp.Unset)
            {
                after.Remove(variable);
            }

            foreach (var next in flow.Successors[at.Offset])
            {
                work.Push((next, [.. after]));
            }

            // An exception comes before the instruction has stored anything.
            foreach (var handler in ProgramRegions.Handlers(flow.Method.Code, at.Offset))
            {
                work.Push((handler, [.. at.Set]));
            }
        }
    }

    /// <summary>
    /// A string and a call out of the assembly have a type but no meaning in the model. They are admitted where only an
    /// exception can follow, so that <c>throw new ArgumentException("...")</c> on an excluded path does not matter.
    /// </summary>
    private static void EndsInThrow(ProgramImage image, Flow flow)
    {
        var returning = new HashSet<int>();
        var before = flow.Successors.SelectMany(s => s.Value.Select(t => (From: s.Key, To: t))).ToLookup(e => e.To, e => e.From);
        var work = new Stack<int>(flow.Successors.Keys.Where(o => flow.Code[o] is { Op: ProgramOp.Core, Core: CilOp.Ret }));
        while (work.TryPop(out var at))
        {
            if (returning.Add(at))
            {
                foreach (var from in before[at])
                {
                    work.Push(from);
                }
            }
        }

        foreach (var offset in returning.Order())
        {
            var i = flow.Code[offset];
            var external = i.Op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj
                // The constructor of an exception can be known as the call from a derived class and still not as the maker of an object.
                && (i.Op == ProgramOp.Newobj || image.Methods.All(m => m.Token != i.Operand))
                ? image.Externals.FirstOrDefault(e => e.Token == i.Operand && e.OnlyBeforeThrow)
                : null;
            if (external is not null || i.Op == ProgramOp.Ldstr)
            {
                throw new Stop(flow.Method, $"The method {flow.Method.Name} uses {(external is null ? "a string" : external.Name + ", which is not part of the assembly")} (IL offset {Text(offset)}).", null, offset);
            }
        }
    }

    /// <summary>A virtual call needs a target: an object of a sealed class, or of one that the program creates.</summary>
    private static void Dispatched(ProgramImage image, Flow flow)
    {
        foreach (var offset in flow.Successors.Keys.Order())
        {
            var i = flow.Code[offset];
            if (i.Op == ProgramOp.Callvirt && image.Methods.FirstOrDefault(m => m.Token == i.Operand) is { IsVirtual: true } called && !image.Overrides.Any(o => o.Method == called.Token))
            {
                throw new Stop(flow.Method, $"The method {flow.Method.Name} calls {called.Name}, which a derived class can override (IL offset {Text(offset)}).", null, offset);
            }
        }
    }

    /// <summary>
    /// A delegate the program makes can come to every call of one, because the model does not know the type of a delegate. The runtime asks no such question either: it
    /// takes the arguments from where the method expects them. A <c>Nullable</c> or a struct has to be of the same type on both sides, unless the third pass finds that each delegate
    /// comes only to calls of its type.
    /// </summary>
    private static void Handed(ProgramImage image, Flow flow, Lazy<bool> told)
    {
        var made = image.Methods.SelectMany(m => m.Code.Instructions).Where(i => i.Op == ProgramOp.Ldftn).Select(i => (int)i.Operand).Concat(image.Statics.Select(s => s.Method)).ToHashSet();
        foreach (var offset in flow.Successors.Keys.Order())
        {
            var (op, token) = (flow.Code[offset].Op, flow.Code[offset].Operand);
            if (op is ProgramOp.Callvirt or ProgramOp.Call && image.Externals.FirstOrDefault(e => e.Token == token) is { } call && Given(call) is { } given
                && image.Methods.FirstOrDefault(m => made.Contains(m.Token) && Mistakes(image, given, call.Returns, m)) is { } other && !told.Value)
            {
                throw new Stop(flow.Method, $"The method {flow.Method.Name} calls a delegate, and the program makes one of {other.Name}, which takes another Nullable or struct (IL offset {Text(offset)}); the model does not tell the two apart.", null, offset);
            }
        }
    }

    /// <summary>What the call gives to a delegate. <c>SequenceEqual</c> gives it two entries, and an array or a list the model describes has no <c>Nullable</c> and no struct in it.</summary>
    private static IReadOnlyList<ProgramKind>? Given(ProgramExternal call) => call.Kind switch
    {
        ExternalKind.DelegateInvoke => call.Parameters,
        ExternalKind.SequenceEqual => [ProgramKind.Object, ProgramKind.Object],
        _ => null,
    };

    /// <summary>
    /// Whether the call could run the method with a <c>Nullable</c> or a struct in the place of something else that is a reference in the model. With a number there, another count
    /// or another result the model stops.
    /// </summary>
    private static bool Mistakes(ProgramImage image, IReadOnlyList<ProgramKind> given, ProgramKind? returns, ProgramMethod method)
    {
        var parameters = method.IsStatic ? method.Parameters : [.. method.Parameters.Skip(1)];
        return parameters.Count == given.Count && method.Returns == returns
            && parameters.Zip(given).Any(p => p.First != p.Second && new[] { p.First, p.Second } is var both
                && both.All(k => k.Shape is ProgramShape.Reference or ProgramShape.Array or ProgramShape.List) && both.Any(k => Shape(image, k, Detail.Shapes) >= Slot.Value));
    }

    /// <summary>
    /// Whether every delegate goes only where its type is asked for, in all methods, and is made for a method that takes and returns the same <c>Nullable</c> and struct types as its type.
    /// A delegate that becomes a comparer is one of these uses. There is no comparer for a <c>Nullable</c> or a struct in the program.
    /// </summary>
    private static bool Told(ProgramImage image, IEnumerable<Flow> flows, bool handed)
    {
        try
        {
            foreach (var flow in flows)
            {
                Follow(image, flow.Method, handed, Detail.Delegates);
            }

            return true;
        }
        catch (Stop)
        {
            // It is not known where they go. The caller then takes every delegate for every call.
            return false;
        }
    }

    /// <summary>
    /// The number of paths through a method and everything it calls, and beside them those through the comparers of its comparisons. Each number is at most one more than the limit.
    /// What a comparer does for two entries is shown once, in a goal of its own, and the run goes on with the answer (ADR-73): its paths add to the others and do not multiply them.
    /// </summary>
    private static (long Paths, long Apart) Count(ProgramImage image, Dictionary<int, Flow> flows, int method, Dictionary<int, (long Paths, long Apart)> known, HashSet<int> running, bool loops, bool counts)
    {
        if (known.TryGetValue(method, out var count))
        {
            return count;
        }

        var flow = flows[method];
        if (flow.Method.PathsOfACall is { } described)
        {
            return known[method] = (described, 0);
        }

        running.Add(method);
        if (flow.Method is { IsSearch: true, TakesQuery: true })
        {
            // The theorem replaces the loop, and what the functions of the queries do is shown once, in a goal of its own.
            var functions = image.Methods.Where(m => SyntheticTokens.IsOfQuery(m.Owner)).SelectMany(m => m.Code.Instructions).Where(i => image.Externals.Any(e => e.Token == (int)i.Operand && e.Kind == ExternalKind.DelegateInvoke))
                .SelectMany(i => Called(image, i)).Select(c => c.Method).Distinct().Where(m => !running.Contains(m)).ToList();
            var asides = functions.Select(m => Count(image, flows, m, known, running, counts, counts)).Sum(c => c.Paths + c.Apart);
            running.Remove(method);
            return known[method] = (1, Math.Min(MaxPaths + 1, asides));
        }

        // The theorem about a search replaces its loop, or the run follows an array of known length.
        loops |= flow.Method.IsSearch;
        var paths = new Dictionary<int, (long Paths, long Apart)>();
        foreach (var offset in InOrder(flow, loops))
        {
            var i = flow.Code[offset];
            if (!loops && Behind(flow, i) is { } meeting)
            {
                paths[offset] = paths[meeting];
                continue;
            }

            // After a jump back the next pass starts; the proof looks at one.
            var behind = After(flow, i).Select(o => paths.GetValueOrDefault(o, (1, 0))).ToList();
            var after = Math.Max(behind.Sum(b => b.Paths), 1);
            var aside = behind.Sum(b => b.Apart);
            var calls = Called(image, i).Select(c =>
                !running.Contains(c.Method) ? Count(image, flows, c.Method, known, running, counts, counts)
                    : c.Open ? (Paths: 1, Apart: 0)
                    : throw new Stop(flow.Method, null, $"{flow.Method.Name} calls {flows[c.Method].Method.Name} again before that ends; recursion is not covered")).DefaultIfEmpty((Paths: 1, Apart: 0)).ToList();
            var (called, compared) = (calls.Sum(c => c.Paths), calls.Sum(c => c.Apart));
            if (i.Op is ProgramOp.Call or ProgramOp.Callvirt && Joined(image, (int)i.Operand))
            {
                // One path goes on after a joined call. The others end inside it, or in the exception it ends in, which each of them can take to a handler.
                var handled = after - flow.Successors[offset].Sum(o => paths.GetValueOrDefault(o, (1, 0)).Paths);
                paths[offset] = Bounded(after - handled + Math.Max(called * handled, called - 1), aside + compared);
                continue;
            }

            var apart = i.Op == ProgramOp.Call && image.Externals.Any(e => e.Token == (int)i.Operand && e.Kind == ExternalKind.SequenceEqual);
            paths[offset] = apart ? Bounded(after, aside + called + compared) : Bounded(after * called, (aside * called) + compared);
        }

        running.Remove(method);
        return known[method] = paths[0];

        static (long Paths, long Apart) Bounded(long paths, long apart) => (Math.Min(MaxPaths + 1, paths), Math.Min(MaxPaths + 1, apart));
    }

    /// <summary>How many instructions a side of a branch may have, <c>sideLength</c> in <c>proofs/Selvage/Program/Symbolic.lean</c>.</summary>
    private const int SideLength = 16;

    /// <summary>
    /// Where the proof goes on once behind this branch: its two sides only move and compute numbers and meet there again (ADR-59). <c>fuse</c> in <c>proofs/Selvage/Program/Symbolic.lean</c> joins them in each
    /// such case, and in more: it also knows the values.
    /// </summary>
    private static int? Behind(Flow flow, ProgramInstruction i)
    {
        if (flow.Method.Code.Regions.Count > 0 || !IsQuestion(i))
        {
            return null;
        }

        var other = Side(flow, i.Next).ToHashSet();
        return Side(flow, (int)i.Operand).Select(o => (int?)o).FirstOrDefault(o => other.Contains(o!.Value));
    }

    [Verify]
    private static bool IsQuestion(ProgramInstruction i)
    {
        Spec.Requires(i != null);
        // The enum lists together: Brfalse, Brtrue and the six comparisons up to Blt.
        Spec.Ensures((bool r) => r == (i.Op == ProgramOp.BgeUn || i.Op == ProgramOp.BgtUn || i.Op == ProgramOp.BleUn || i.Op == ProgramOp.BltUn
            || (i.Op == ProgramOp.Core && i.Core >= CilOp.Brfalse && i.Core <= CilOp.Blt)));

        return i is { Op: ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn }
            or { Op: ProgramOp.Core, Core: CilOp.Brfalse or CilOp.Brtrue or CilOp.Beq or CilOp.Bne or CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt };
    }

    /// <summary>The offsets on this side, up to the first instruction that does something else than to move or compute numbers.</summary>
    private static IEnumerable<int> Side(Flow flow, int offset)
    {
        for (var left = SideLength; ; left--)
        {
            yield return offset;
            var i = flow.Code[offset];
            if (left == 0 || !OnlyComputes(flow.Method, i))
            {
                yield break;
            }

            offset = i is { Op: ProgramOp.Core, Core: CilOp.Br } ? (int)i.Operand : i.Next;
        }
    }

    private static bool OnlyComputes(ProgramMethod method, ProgramInstruction i)
    {
        bool IsNumber(IReadOnlyList<ProgramKind> kinds) => kinds[(int)i.Operand].Shape is ProgramShape.Int32 or ProgramShape.Int64 or ProgramShape.UInt32 or ProgramShape.UInt64;
        return i.Op switch
        {
            ProgramOp.Core => i.Core is CilOp.Nop or CilOp.LdcI4 or CilOp.LdcI8 or CilOp.Dup or CilOp.Pop or CilOp.ConvI8 or CilOp.Add or CilOp.Sub or CilOp.Mul or CilOp.Br || (i.Core == CilOp.Ldarg && IsNumber(method.Parameters)),
            ProgramOp.Ldloc or ProgramOp.Stloc => IsNumber(method.Locals),
            ProgramOp.Starg => IsNumber(method.Parameters),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the proof goes on once after this call: the method answers yes or no and only reads (ADR-38). <c>SFrame.joins</c> in
    /// <c>proofs/Selvage/Program/Symbolic.lean</c> holds for each such call.
    /// </summary>
    private static bool Joined(ProgramImage image, int token)
        => image.Methods.FirstOrDefault(m => m.Token == token) is { IsVirtual: false, Returns: { Shape: ProgramShape.Bool } } called
            && called.Code.Instructions.Any(i => i.Op == ProgramOp.Switch || IsQuestion(i))
            && Quiet(image, token, 3);

    /// <summary>
    /// The method, and what it calls up to this depth, makes and changes no object, handles no exception, and none of its instructions can throw because of a
    /// number, an index or a cast. It can still meet a null reference: that is one more thing to show where the call is, not one more way to go on.
    /// </summary>
    private static bool Quiet(ProgramImage image, int token, int depth)
        => depth > 0 && image.Methods.FirstOrDefault(m => m.Token == token) is { IsVirtual: false } method && method.Code.Regions.Count == 0 && method.Code.Instructions.All(i => i.Op switch
        {
            ProgramOp.Call when image.Externals.Any(e => e.Token == (int)i.Operand && (e.Kind is ExternalKind.Character or ExternalKind.Ask || e.Operation?.Split(' ')[0] is ".const" or ".compare")) => true,
            ProgramOp.Call or ProgramOp.Callvirt => Quiet(image, (int)i.Operand, depth - 1),
            ProgramOp.Core => i.Core is not (CilOp.AddOvf or CilOp.SubOvf or CilOp.MulOvf),
            ProgramOp.Num or ProgramOp.NumOvf or ProgramOp.ConvOvf or ProgramOp.Stfld or ProgramOp.Stsfld or ProgramOp.Newobj or ProgramOp.Castclass
                or ProgramOp.Ldlen or ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef
                or ProgramOp.Newarr or ProgramOp.Ldelem or ProgramOp.Stelem or ProgramOp.StelemRef => false,
            _ => true,
        });

    /// <summary>
    /// The methods an instruction can run. A delegate can hold every method the program makes a delegate of. With several candidates
    /// (<c>Open</c>) one that is already running need not be the one that is called: the symbolic execution knows the object.
    /// </summary>
    private static IEnumerable<(int Method, bool Open)> Called(ProgramImage image, ProgramInstruction i)
    {
        if (i.Op is not (ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj))
        {
            return [];
        }

        var token = (int)i.Operand;
        if (image.Methods.Any(m => m.Token == token))
        {
            var overriding = i.Op == ProgramOp.Callvirt ? image.Overrides.Where(o => o.Method == token).Select(o => o.Target).Distinct().ToList() : [];
            return (overriding.Count > 0 ? overriding : [token]).Select(m => (m, overriding.Count > 1));
        }

        return image.Externals.Any(e => e.Token == token && e.Kind is (ExternalKind.DelegateInvoke or ExternalKind.SequenceEqual))
            ? image.Methods.SelectMany(m => m.Code.Instructions).Where(c => c.Op == ProgramOp.Ldftn).Select(c => (int)c.Operand).Distinct().Select(m => (m, true))
            : [];
    }

    /// <summary>What can follow an instruction, with the handlers an exception it raises can come to.</summary>
    private static IEnumerable<int> After(Flow flow, ProgramInstruction i)
        => CanRaise(i) ? flow.Successors[i.Offset].Concat(ProgramRegions.Handlers(flow.Method.Code, i.Offset)).Distinct() : flow.Successors[i.Offset];

    [Verify]
    private static bool CanRaise(ProgramInstruction i)
    {
        Spec.Requires(i != null);
        Spec.Ensures((bool r) => i.Op != ProgramOp.Core || r == (i.Core == CilOp.AddOvf || i.Core == CilOp.SubOvf || i.Core == CilOp.MulOvf));
        // The enum lists together: Newobj, Call and Callvirt; Throw, Ldlen and the three LdelemI4, LdelemI8, LdelemRef; Rethrow, ThrowNull and Endfilter; Newarr, Ldelem, Stelem and StelemRef.
        Spec.Ensures((bool r) => i.Op == ProgramOp.Core || r == (i.Op == ProgramOp.Num || i.Op == ProgramOp.NumOvf || i.Op == ProgramOp.ConvOvf || i.Op == ProgramOp.Ldfld || i.Op == ProgramOp.Stfld
            || (i.Op >= ProgramOp.Newobj && i.Op <= ProgramOp.Callvirt) || (i.Op >= ProgramOp.Throw && i.Op <= ProgramOp.LdelemRef) || i.Op == ProgramOp.Castclass || i.Op == ProgramOp.Endfinally
            || (i.Op >= ProgramOp.Rethrow && i.Op <= ProgramOp.Endfilter) || (i.Op >= ProgramOp.Newarr && i.Op <= ProgramOp.StelemRef)));

        return i.Op switch
        {
            ProgramOp.Core => i.Core is CilOp.AddOvf or CilOp.SubOvf or CilOp.MulOvf,
            ProgramOp.Num or ProgramOp.NumOvf or ProgramOp.ConvOvf or ProgramOp.Ldfld or ProgramOp.Stfld or ProgramOp.Newobj or ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Throw or ProgramOp.ThrowNull
                or ProgramOp.Rethrow or ProgramOp.Endfinally or ProgramOp.Endfilter or ProgramOp.Ldlen or ProgramOp.LdelemI4 or ProgramOp.LdelemI8 or ProgramOp.LdelemRef or ProgramOp.Castclass
                or ProgramOp.Newarr or ProgramOp.Ldelem or ProgramOp.Stelem or ProgramOp.StelemRef => true,
            _ => false,
        };
    }

    /// <summary>The reachable offsets, every one after all that can follow it. A branch back to an offset on the way is a loop.</summary>
    private static List<int> InOrder(Flow flow, bool loops)
    {
        var order = new List<int>();
        var done = new Dictionary<int, bool>();
        var work = new Stack<(int Offset, bool Leaving)>([(0, false)]);
        while (work.TryPop(out var at))
        {
            if (at.Leaving)
            {
                done[at.Offset] = true;
                order.Add(at.Offset);
                continue;
            }

            if (done.TryGetValue(at.Offset, out var finished))
            {
                if (!finished && !loops)
                {
                    throw new Stop(flow.Method, null, $"{flow.Method.Name} contains a loop; loops are not covered without Spec.Decreases and Spec.Invariant in them");
                }

                continue;
            }

            done[at.Offset] = false;
            work.Push((at.Offset, true));
            foreach (var next in After(flow, flow.Code[at.Offset]))
            {
                work.Push((next, false));
            }
        }

        return order;
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
