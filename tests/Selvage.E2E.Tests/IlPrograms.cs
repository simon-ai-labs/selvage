using System.Reflection.Emit;

namespace Selvage.E2E.Tests;

/// <summary>
/// Assemblies of legal IL about objects that Roslyn does not write (issue 150). Each has one method <c>M(int, int)</c> made of the shapes below, and a method <c>Poke</c> that
/// stores to its static fields. The same functions make the random programs and the fixed ones.
/// </summary>
internal sealed class IlPrograms
{
    public enum Shape { Dispatch, InstanceField, StaticField, Constant, Struct, Catch, Finally }

    /// <param name="Text">What the program was made of, for a message.</param>
    public sealed record IlProgram(string Name, byte[] Image, int Token, IReadOnlyCollection<Shape> Shapes, string Text);

    /// <summary>What a class of the chain does with the virtual method <c>V</c>.</summary>
    public enum Slot { None, Override, New, Final }

    /// <param name="Explicit">The class whose <c>V</c> another method of this class overrides by a row of <c>MethodImpl</c>; it can be this class.</param>
    public sealed record Layer(Slot Own, int? Explicit = null)
    {
        public override string ToString() => Own + (Explicit is { } e ? $"+.override C{e}::V" : "");
    }

    /// <summary>How <c>Poke</c> stores to the readonly field, if it does.</summary>
    public enum Writer { None, Stsfld, Ldsflda, Stfld, Ldflda }

    public enum Preset { None, Initobj, Constructor }

    private static readonly ConstructorInfo NewObject = typeof(object).GetConstructor(Type.EmptyTypes)!;
    private static readonly ConstructorInfo NewNullable = typeof(int?).GetConstructor([typeof(int)])!;
    private static readonly MethodInfo ValueOrDefault = typeof(int?).GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!;
    private static readonly Type[] Catchable = [typeof(OverflowException), typeof(NullReferenceException), typeof(ArithmeticException), typeof(Exception)];

    private readonly PersistedAssemblyBuilder _assembly;
    private readonly List<TypeBuilder> _chain = [];
    private readonly Dictionary<int, MethodBuilder> _virtual = [];
    private readonly List<ConstructorBuilder> _constructors = [];
    private readonly FieldBuilder _instance;
    private readonly FieldBuilder _instanceNullable;
    private readonly FieldBuilder _static;
    private readonly FieldBuilder _staticNullable;
    private readonly FieldBuilder _constant;
    private readonly TypeBuilder _value;
    private readonly FieldBuilder _first;
    private readonly ConstructorBuilder _make;
    private readonly TypeBuilder _home;
    private readonly MethodBuilder _method;
    private readonly ILGenerator _il;
    private readonly LocalBuilder _sum;
    private readonly HashSet<Shape> _shapes = [];
    private readonly List<string> _text = [];

    private IlPrograms(string name, IReadOnlyList<Layer> chain, Writer writer)
    {
        _assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = _assembly.DefineDynamicModule(name);
        _text.Add($"chain [{string.Join(", ", chain)}]");
        for (var i = 0; i < chain.Count; i++)
        {
            var type = module.DefineType("C" + i, TypeAttributes.Public | TypeAttributes.BeforeFieldInit, i == 0 ? typeof(object) : _chain[i - 1]);
            _chain.Add(type);
            var constructor = type.DefineConstructor(MethodAttributes.Public | MethodAttributes.HideBySig, CallingConventions.Standard, Type.EmptyTypes);
            var code = constructor.GetILGenerator();
            code.Emit(OpCodes.Ldarg_0);
            code.Emit(OpCodes.Call, i == 0 ? NewObject : _constructors[i - 1]);
            code.Emit(OpCodes.Ret);
            _constructors.Add(constructor);
            if (chain[i].Own != Slot.None)
            {
                _virtual[i] = Virtual(type, "V", chain[i].Own == Slot.New, chain[i].Own == Slot.Final, 10 * (i + 1));
            }

            if (chain[i].Explicit is { } slot)
            {
                type.DefineMethodOverride(Virtual(type, "X" + i, true, false, 10 * (i + 1) + 5), _virtual[slot]);
            }
        }

        _instance = _chain[0].DefineField("I", typeof(int), FieldAttributes.Public);
        _instanceNullable = _chain[0].DefineField("N", typeof(int?), FieldAttributes.Public);
        _static = _chain[0].DefineField("S", typeof(int), FieldAttributes.Public | FieldAttributes.Static);
        _staticNullable = _chain[0].DefineField("SN", typeof(int?), FieldAttributes.Public | FieldAttributes.Static);

        _value = module.DefineType("Pair", TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, typeof(ValueType));
        _first = _value.DefineField("A", typeof(int), FieldAttributes.Public);
        var second = _value.DefineField("B", typeof(int), FieldAttributes.Public);
        _make = _value.DefineConstructor(MethodAttributes.Public | MethodAttributes.HideBySig, CallingConventions.Standard, [typeof(int), typeof(int)]);
        var make = _make.GetILGenerator();
        make.Emit(OpCodes.Ldarg_0);
        make.Emit(OpCodes.Ldarg_1);
        make.Emit(OpCodes.Stfld, _first);
        make.Emit(OpCodes.Ldarg_0);
        make.Emit(OpCodes.Ldarg_1);
        make.Emit(OpCodes.Ldarg_2);
        make.Emit(OpCodes.Add_Ovf);
        make.Emit(OpCodes.Stfld, second);
        make.Emit(OpCodes.Ret);

        _home = module.DefineType("T", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, typeof(object));
        _constant = _home.DefineField("R", typeof(int), FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly);
        var initializer = _home.DefineTypeInitializer().GetILGenerator();
        initializer.Emit(OpCodes.Ldc_I4_7);
        initializer.Emit(OpCodes.Stsfld, _constant);
        initializer.Emit(OpCodes.Ret);

        var poke = _home.DefineMethod("Poke", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, typeof(void), Type.EmptyTypes).GetILGenerator();
        Store(poke, _static, Writer.Stsfld, 5);
        poke.Emit(OpCodes.Ldc_I4_6);
        poke.Emit(OpCodes.Newobj, NewNullable);
        poke.Emit(OpCodes.Stsfld, _staticNullable);
        Store(poke, _constant, writer, 9);
        poke.Emit(OpCodes.Ret);
        _text.Add("R written by " + writer);

        _method = _home.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, typeof(int), [typeof(int), typeof(int)]);
        _il = _method.GetILGenerator();
        _sum = _il.DeclareLocal(typeof(int));
    }

    private static MethodBuilder Virtual(TypeBuilder type, string name, bool newSlot, bool final, int result)
    {
        var method = type.DefineMethod(name, MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual | (newSlot ? MethodAttributes.NewSlot : 0) | (final ? MethodAttributes.Final : 0), typeof(int), Type.EmptyTypes);
        method.GetILGenerator().Emit(OpCodes.Ldc_I4, result);
        method.GetILGenerator().Emit(OpCodes.Ret);
        return method;
    }

    private static void Store(ILGenerator il, FieldInfo field, Writer writer, int value)
    {
        if (writer == Writer.None)
        {
            return;
        }

        if (writer is Writer.Stfld or Writer.Ldflda)
        {
            il.Emit(OpCodes.Ldnull);
        }

        if (writer is Writer.Ldsflda or Writer.Ldflda)
        {
            il.Emit(writer == Writer.Ldsflda ? OpCodes.Ldsflda : OpCodes.Ldflda, field);
            il.Emit(OpCodes.Ldc_I4, value);
            il.Emit(OpCodes.Stind_I4);
            return;
        }

        il.Emit(OpCodes.Ldc_I4, value);
        il.Emit(writer == Writer.Stsfld ? OpCodes.Stsfld : OpCodes.Stfld, field);
    }

    /* The shapes. Each starts and ends with an empty stack, so that any of them can stand in a protected region. */

    private void Note(Shape shape, string text)
    {
        _shapes.Add(shape);
        _text.Add(text);
    }

    /// <summary><c>sum = 3 * sum + (the number on the stack)</c>.</summary>
    private void Add()
    {
        _il.Emit(OpCodes.Ldloc, _sum);
        _il.Emit(OpCodes.Ldc_I4_3);
        _il.Emit(OpCodes.Mul);
        _il.Emit(OpCodes.Add);
        _il.Emit(OpCodes.Stloc, _sum);
    }

    /// <summary>The object, or null for <c>a &gt; 3</c>.</summary>
    private void Target(LocalBuilder target, bool nullable)
    {
        if (!nullable)
        {
            _il.Emit(OpCodes.Ldloc, target);
            return;
        }

        var (none, end) = (_il.DefineLabel(), _il.DefineLabel());
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I4_3);
        _il.Emit(OpCodes.Bgt, none);
        _il.Emit(OpCodes.Ldloc, target);
        _il.Emit(OpCodes.Br, end);
        _il.MarkLabel(none);
        _il.Emit(OpCodes.Ldnull);
        _il.MarkLabel(end);
    }

    private LocalBuilder New(int type)
    {
        var local = _il.DeclareLocal(_chain[type]);
        _il.Emit(OpCodes.Newobj, _constructors[type]);
        _il.Emit(OpCodes.Stloc, local);
        return local;
    }

    /// <summary>Calls the <c>V</c> that <paramref name="declared"/> has on an object of <paramref name="type"/>.</summary>
    public IlPrograms Dispatch(int type, int declared, bool isVirtual, bool nullable)
    {
        Note(Shape.Dispatch, $"{(isVirtual ? "callvirt" : "call")} C{declared}::V on C{type}{(nullable ? " or null" : "")}");
        var target = New(type);
        Target(target, nullable);
        _il.Emit(isVirtual ? OpCodes.Callvirt : OpCodes.Call, _virtual[declared]);
        Add();
        return this;
    }

    /// <summary>
    /// Stores to a field and reads it, or only reads it. With an object on the stack also a static one, which ignores the object (ECMA-335 III.4.10).
    /// By its address a field of type <c>int?</c> is read, because no other use of the address belongs to the profile.
    /// </summary>
    public IlPrograms Field(bool isStatic, bool withObject, bool byAddress, bool stores, bool nullable)
    {
        FieldInfo field = (isStatic, byAddress) switch { (true, true) => _staticNullable, (true, _) => _static, (_, true) => _instanceNullable, _ => _instance };
        var load = (withObject, byAddress) switch { (true, true) => OpCodes.Ldflda, (true, _) => OpCodes.Ldfld, (_, true) => OpCodes.Ldsflda, _ => OpCodes.Ldsfld };
        var store = withObject ? OpCodes.Stfld : OpCodes.Stsfld;
        Note(isStatic ? Shape.StaticField : Shape.InstanceField, $"{(stores ? store + " and " : "")}{load} of {field.Name}{(withObject ? " on an object" : "")}{(nullable ? " or null" : "")}");
        var target = withObject ? New(_chain.Count - 1) : null;
        void Before()
        {
            if (target != null)
            {
                Target(target, nullable);
            }
        }

        if (stores)
        {
            Before();
            _il.Emit(OpCodes.Ldarg_1);
            if (byAddress)
            {
                _il.Emit(OpCodes.Newobj, NewNullable);
            }

            _il.Emit(store, field);
        }

        Before();
        _il.Emit(load, field);
        if (byAddress)
        {
            _il.Emit(OpCodes.Call, ValueOrDefault);
        }

        Add();
        return this;
    }

    public IlPrograms Constant()
    {
        Note(Shape.Constant, "ldsfld R");
        _il.Emit(OpCodes.Ldsfld, _constant);
        Add();
        return this;
    }

    /// <summary>
    /// Makes a <c>Pair</c> of the arguments, whose constructor stores its first field and can throw then. In a <c>try</c> an <c>OverflowException</c> is caught, and the variable is read in
    /// the handler or after it.
    /// </summary>
    /// <param name="depth">How many regions stand around the constructor.</param>
    public IlPrograms Struct(Preset preset, bool inPlace, int depth, bool inHandler)
    {
        Note(Shape.Struct, $"Pair {(inPlace ? "in place" : "by newobj")}, before it {preset}, in {depth} try{(inHandler ? ", read in the handler" : "")}");
        var local = _il.DeclareLocal(_value);
        void Read()
        {
            _il.Emit(OpCodes.Ldloc, local);
            _il.Emit(OpCodes.Ldfld, _first);
            Add();
        }

        void Make(bool here, Action arguments)
        {
            if (here)
            {
                _il.Emit(OpCodes.Ldloca, local);
            }

            arguments();
            _il.Emit(here ? OpCodes.Call : OpCodes.Newobj, _make);
            if (!here)
            {
                _il.Emit(OpCodes.Stloc, local);
            }
        }

        if (preset == Preset.Initobj)
        {
            _il.Emit(OpCodes.Ldloca, local);
            _il.Emit(OpCodes.Initobj, _value);
        }
        else if (preset == Preset.Constructor)
        {
            Make(false, () =>
            {
                _il.Emit(OpCodes.Ldc_I4_8);
                _il.Emit(OpCodes.Ldc_I4_1);
            });
        }

        for (var i = 0; i < depth; i++)
        {
            _il.BeginExceptionBlock();
        }

        Make(inPlace, () =>
        {
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldarg_1);
        });
        for (var i = 0; i < depth; i++)
        {
            _il.BeginCatchBlock(i == 0 ? typeof(OverflowException) : typeof(NullReferenceException));
            _il.Emit(OpCodes.Pop);
            if (inHandler && i == 0)
            {
                Read();
            }

            _il.EndExceptionBlock();
        }

        Read();
        return this;
    }

    public IlPrograms Catch(int type, Action body)
    {
        Note(Shape.Catch, $"try {{ catch {Catchable[type].Name}");
        _il.BeginExceptionBlock();
        body();
        _il.BeginCatchBlock(Catchable[type]);
        _il.Emit(OpCodes.Pop);
        _il.Emit(OpCodes.Ldc_I4, 1000);
        Add();
        _il.EndExceptionBlock();
        _text.Add("}");
        return this;
    }

    public IlPrograms Finally(Action body)
    {
        Note(Shape.Finally, "try { finally");
        _il.BeginExceptionBlock();
        body();
        _il.BeginFinallyBlock();
        _il.Emit(OpCodes.Ldc_I4, 100);
        Add();
        _il.EndExceptionBlock();
        _text.Add("}");
        return this;
    }

    private IlProgram Finish(string name)
    {
        _il.Emit(OpCodes.Ldloc, _sum);
        _il.Emit(OpCodes.Ret);
        foreach (var type in _chain.Append(_value).Append(_home))
        {
            type.CreateType();
        }

        using var stream = new MemoryStream();
        _assembly.Save(stream);
        var image = WithToken(stream.ToArray());
        using var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image));
        var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        var token = metadata.MethodDefinitions.Single(h => metadata.GetString(metadata.GetMethodDefinition(h).Name) == "M");
        return new IlProgram(name, image, System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(token), _shapes, string.Join("; ", _text));
    }

    /// <summary>
    /// Reflection.Emit names the assembly of .NET by its whole key. Every compiler writes the token of it, and the extractor accepts nothing else, so the reference is rewritten in place.
    /// </summary>
    private static byte[] WithToken(byte[] image)
    {
        var name = typeof(object).Assembly.GetName();
        var (key, token) = (name.GetPublicKey()!, name.GetPublicKeyToken()!);
        // The row starts with the four parts of the version, then the flag for a whole key.
        byte[] row = [.. new[] { name.Version!.Major, name.Version.Minor, name.Version.Build, name.Version.Revision }.SelectMany(n => BitConverter.GetBytes((ushort)n)), 1, 0, 0, 0];
        var (at, blob) = (image.AsSpan().IndexOf(row), image.AsSpan().IndexOf(key));
        image[at + 8] = 0;
        // The length of the blob is two bytes for the key and one for the token.
        image[blob - 2] = (byte)token.Length;
        token.CopyTo(image, blob - 1);
        return image;
    }

    /// <summary>The four errors of issues 138 to 141, and what stands next to them.</summary>
    public static IEnumerable<IlProgram> Fixed()
    {
        static IlProgram Of(string name, IReadOnlyList<Layer> chain, Writer writer, Func<IlPrograms, IlPrograms> body) => body(new IlPrograms(name, chain, writer)).Finish(name);
        Layer[] one = [new(Slot.New)];
        foreach (var isStatic in new[] { true, false })
        {
            foreach (var byAddress in new[] { false, true })
            {
                var name = (isStatic ? "Static" : "Instance") + (byAddress ? "ByAddress" : "");
                yield return Of(name + "Read", one, Writer.None, p => p.Field(isStatic, true, byAddress, false, false));
                yield return Of(name + "ReadOnNull", one, Writer.None, p => p.Field(isStatic, true, byAddress, false, true));
                yield return Of(name + "Stored", one, Writer.None, p => p.Field(isStatic, true, byAddress, true, true));
            }
        }

        foreach (var writer in Enum.GetValues<Writer>())
        {
            yield return Of("ConstantWrittenBy" + writer, one, writer, p => p.Constant());
        }

        foreach (var (inPlace, depth) in new[] { (true, 0), (true, 1), (true, 2), (false, 0), (false, 1), (false, 2) })
        {
            yield return Of($"Struct{(inPlace ? "InPlace" : "ByNewobj")}{depth}", one, Writer.None, p => p.Struct(Preset.Constructor, inPlace, depth, depth == 2));
        }

        Layer[] below = [new(Slot.New), new(Slot.New), new(Slot.None, 0)];
        yield return Of("ExplicitBelowNewSlot", below, Writer.None, p => p.Dispatch(2, 0, true, false));
        yield return Of("OtherSlotBelowNewSlot", below, Writer.None, p => p.Dispatch(2, 1, true, false));
        yield return Of("ExplicitNotReached", below, Writer.None, p => p.Dispatch(1, 0, true, false));
        yield return Of("ExplicitInTheClassOfTheSlot", [new(Slot.New, 0)], Writer.None, p => p.Dispatch(0, 0, true, false));
        yield return Of("CallOfTheSlotItself", below, Writer.None, p => p.Dispatch(2, 0, false, false));
        yield return Of("NewSlotAndOverride", [new(Slot.New), new(Slot.Override), new(Slot.New), new(Slot.Final)], Writer.None, p => p.Dispatch(3, 0, true, false).Dispatch(3, 2, true, true));
    }

    /// <summary>The program of this number; the same one in every run.</summary>
    public static IlProgram Generated(int seed, int number)
    {
        var random = new Random(unchecked(seed * 1000003 + number));
        T Of<T>(params T[] choices) => choices[random.Next(choices.Length)];
        bool Rarely() => random.Next(4) == 0;

        // The class whose V owns the slot that is open now, and those of all slots that no class has closed with "final".
        var chain = new List<Layer> { new(Slot.New, Rarely() ? 0 : null) };
        var open = new List<int> { 0 };
        for (var i = 1; i < random.Next(2, 5); i++)
        {
            var own = Of(Slot.None, Slot.Override, Slot.New, Slot.Final);
            if (own is Slot.Override or Slot.Final && open.LastOrDefault(-1) != chain.FindLastIndex(l => l.Own == Slot.New))
            {
                own = Slot.New;
            }

            if (own == Slot.New)
            {
                open.Add(i);
            }
            else if (own == Slot.Final)
            {
                open.RemoveAt(open.Count - 1);
            }

            chain.Add(new Layer(own, open.Count > 0 && Rarely() ? Of([.. open]) : null));
        }

        var name = "P" + number.ToString(CultureInfo.InvariantCulture);
        var program = new IlPrograms(name, chain, Of(Writer.None, Writer.None, Writer.Stsfld, Writer.Ldsflda, Writer.Stfld, Writer.Ldflda));
        void Statement(int depth)
        {
            switch (random.Next(depth > 0 ? 8 : 6))
            {
                case 0 or 1:
                    var type = random.Next(chain.Count);
                    program.Dispatch(type, Of([.. program._virtual.Keys.Where(k => k <= type)]), !Rarely(), Rarely());
                    break;
                case 2:
                    program.Field(false, true, Of(true, false), Of(true, false), Rarely());
                    break;
                case 3:
                    var withObject = Of(true, false);
                    program.Field(true, withObject, Of(true, false), Of(true, false), withObject && Rarely());
                    break;
                case 4:
                    program.Constant();
                    break;
                case 5:
                    var regions = random.Next(3);
                    program.Struct(Of(Preset.None, Preset.Initobj, Preset.Constructor), Of(true, false), regions, regions > 0 && Of(true, false));
                    break;
                case 6:
                    program.Catch(random.Next(Catchable.Length), () => Statement(depth - 1));
                    break;
                default:
                    program.Finally(() => Statement(depth - 1));
                    break;
            }
        }

        for (var i = random.Next(1, 3); i > 0; i--)
        {
            Statement(2);
        }

        return program.Finish(name);
    }
}
