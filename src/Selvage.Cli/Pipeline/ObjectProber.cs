namespace Selvage.Cli.Pipeline;

/// <summary>
/// Concrete executions of a method that works on objects. The objects are made without a constructor, because the rule admits every value
/// of the fields; the child process fills them by reflection, calls the method and reports the objects as they are afterwards. As with
/// <see cref="Prober"/>, an observation can refute a rule and proves nothing.
/// </summary>
public static class ObjectProber
{
    private const string Null = "null";

    /// <summary>More inputs than this are not looked at to find those the precondition admits.</summary>
    private const int MaxLooked = 100_000;

    /// <summary>An object with the fields that matter, or an array with its entries, each under its index. A reference is written <c>#n</c>, the position of its object, or <c>null</c>.</summary>
    public sealed record Cell(string Type, Dictionary<string, string> Fields);

    /// <summary>One input: all objects, and the arguments with <c>this</c> first.</summary>
    /// <remarks>The object of a string holds a number (ADR-21); <paramref name="Texts"/> says which text it stands for, for the numbers of this input only.</remarks>
    public sealed record Input(List<Cell> Objects, List<string> Arguments, List<string>? Asked = null, [property: JsonConverter(typeof(AnyTexts))] Dictionary<string, string>? Texts = null);

    /// <summary>One execution. Without <paramref name="Threw"/> the method returned; <paramref name="Built"/> is false if a class of the input has no objects or the invocation ran out of memory.</summary>
    public sealed record Output(bool Built, string? Threw, string Result, List<Cell> Objects, [property: JsonConverter(typeof(AnyTexts))] Dictionary<string, string>? Texts = null);

    /// <summary>Texts between the two processes. JSON has no unpaired surrogates and would replace them, so such a text goes as a list of its code units.</summary>
    internal sealed class AnyTexts : JsonConverter<Dictionary<string, string>>
    {
        public override Dictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => JsonNode.Parse(ref reader)!.AsObject().ToDictionary(t => t.Key, t => t.Value is JsonArray units ? string.Concat(units.Select(u => (char)u!.GetValue<int>())) : t.Value!.GetValue<string>(), StringComparer.Ordinal);

        public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (number, text) in value)
            {
                writer.WritePropertyName(number);
                if (System.Text.Encoding.Unicode.GetString(System.Text.Encoding.Unicode.GetBytes(text)) == text)
                {
                    writer.WriteStringValue(text);
                    continue;
                }

                writer.WriteStartArray();
                foreach (var unit in text)
                {
                    writer.WriteNumberValue(unit);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }
    }

    /* The child process */

    /// <summary>
    /// The first line lists the fields to read afterwards, every other one is an input. They are read one after the other, so that only one is in memory. False if a library is missing.
    /// </summary>
    public static bool RunChild(Assembly assembly, int token, IEnumerable<string> lines, TextWriter results, Func<Exception?, bool> lacks)
    {
        var method = assembly.ManifestModule.ResolveMethod(token)!;
        var returnType = (method as MethodInfo)?.ReturnType ?? typeof(void);
        using var line = lines.GetEnumerator();
        if (!line.MoveNext())
        {
            throw new FormatException("The list of the fields is missing.");
        }

        var types = method.GetParameters().Select(p => p.ParameterType).ToList();
        var declared = JsonSerializer.Deserialize<List<string>>(line.Current)!.Where(n => !IsValue(n) && !IsTuple(n)).Select(n => (Name: n, Field: FieldOf(assembly, n))).ToList();
        // The types of the tuples in the signature and the fields by their names. One that only the code uses never stands in an input or a result. All parts count, so that a result is shown as a whole.
        var tuples = types.Append(returnType).Concat(declared.Select(f => f.Field.FieldType)).SelectMany(Tuples).DistinctBy(NameOf).ToDictionary(NameOf, StringComparer.Ordinal);
        var fields = declared.Concat(tuples.SelectMany(t => t.Value.GetFields().Select(f => (Name: $"{t.Key}::{f.Name}", Field: f)))).ToDictionary(f => f.Name, f => f.Field);
        // An array in a field has the name of the field in place of that of its type.
        Type? Held(string cell) => fields.GetValueOrDefault(cell[..^2])?.FieldType;
        while (line.MoveNext())
        {
            var input = JsonSerializer.Deserialize<Input>(line.Current)!;
            var made = input.Objects.Select(o => IsArray(o.Type) || IsKeyed(o.Type) || IsValue(o.Type) ? null : o.Type == Plain ? typeof(object) : IsTuple(o.Type) ? tuples[o.Type] : Concrete(assembly, o.Type, input.Asked ?? [])).ToList();
            if (made.Zip(input.Objects).Any(m => m.First is null && !IsArray(m.Second.Type) && !IsKeyed(m.Second.Type) && !IsValue(m.Second.Type)))
            {
                results.WriteLine(JsonSerializer.Serialize(new Output(false, null, "", [])));
                continue;
            }

            // An array or a list is an argument or stands in a field, and that says of what type.
            object Create(int index)
            {
                if (made[index] is { } type)
                {
                    return RuntimeHelpers.GetUninitializedObject(type);
                }

                if (IsText(input.Objects[index].Type))
                {
                    return new string(input.Texts![input.Objects[index].Fields[ProgramStrings.Content.Name]].AsSpan());
                }

                // A Nullable is a value; only its place says of what type. Until then the cell stands for it.
                if (IsOptional(input.Objects[index].Type))
                {
                    return input.Objects[index];
                }

                var declared = Held(input.Objects[index].Type) ?? types[input.Arguments.IndexOf(Reference(index)) - (method.IsStatic ? 0 : 1)];
                if (IsKeyed(input.Objects[index].Type))
                {
                    return Filled(declared, input.Objects[index].Fields, input.Texts);
                }

                var array = Array.CreateInstance(declared.IsArray ? declared.GetElementType()! : declared.GetGenericArguments()[0], input.Objects[index].Fields.Count);
                return declared.IsArray || IsImmutable(declared) ? array : Activator.CreateInstance(typeof(List<>).MakeGenericType(declared.GetGenericArguments()), array)!;
            }

            var objects = made.Select((_, i) => Create(i)).ToList();
            object? Value(Type type, string text) => IsImmutable(type) ? ImmutableArrays(nameof(ImmutableCollectionsMarshal.AsImmutableArray), type).Invoke(null, [Plainly(type, text)]) : Plainly(type, text);
            object? Plainly(Type type, string text) => text == Null ? null : text[0] != '#' ? Prober.Parse(type, text)
                : objects[int.Parse(text.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)] is var at && at is Cell held ? Prober.Parse(Nullable.GetUnderlyingType(type)!, held.Fields.Values.Single()) : at;
            // From the last one on: what stands in a tuple or a list comes after it, and a value is copied there as it is then.
            foreach (var (at, cell) in objects.Zip(input.Objects).Where(o => o.First is not Cell and not string && !IsKeyed(o.Second.Type)).Reverse().ToList())
            {
                if (at is IList list)
                {
                    var entry = at is Array ? at.GetType().GetElementType()! : at.GetType().GetGenericArguments()[0];
                    foreach (var (index, text) in cell.Fields)
                    {
                        list[int.Parse(index, System.Globalization.CultureInfo.InvariantCulture)] = Value(entry, text);
                    }

                    continue;
                }

                foreach (var (name, text) in cell.Fields)
                {
                    var wanted = fields[name].FieldType;
                    // Of a plain object a rule can only ask whether it is there. The field says of what type it has to be. No other field refers to the one it replaces.
                    if (wanted != typeof(object) && text[0] == '#' && int.Parse(text.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture) is var index && input.Objects[index].Type == Plain)
                    {
                        objects[index] = Filled(wanted, [], null);
                    }

                    fields[name].SetValue(at, Value(wanted, text));
                }
            }

            var self = method.IsStatic ? null : Value(typeof(object), input.Arguments[0]);
            var arguments = input.Arguments.Skip(method.IsStatic ? 0 : 1).Zip(types, (a, t) => Value(t, a)).ToArray();
            string? threw = null;
            object? result = null;
            try
            {
                result = method.Invoke(self, arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException is OutOfMemoryException)
            {
                // Preserve the input position for the two JIT runs without traversing a partially built heap.
                results.WriteLine(JsonSerializer.Serialize(new Output(false, typeof(OutOfMemoryException).FullName, "", [])));
                continue;
            }
            catch (TargetInvocationException e)
            {
                if (lacks(e.InnerException))
                {
                    return false;
                }

                threw = e.InnerException?.GetType().FullName ?? "unknown";
            }

            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            string Text(object? value, Type? declared = null)
            {
                if (value is string text)
                {
                    var number = Number(text);
                    texts[number] = text;
                    objects.Add(OfText(number, text));
                    return Reference(objects.Count - 1);
                }

                if (value is not null && declared is not null && Nullable.GetUnderlyingType(declared) is { } content)
                {
                    var name = $"{ProgramOptional.Prefix}{(content.IsEnum ? Enum.GetUnderlyingType(content) : content).FullName}>";
                    objects.Add(new Cell(name, new() { [$"{name}::{ProgramOptional.ValueField}"] = Prober.Format(value) }));
                    return Reference(objects.Count - 1);
                }

                // A struct of the assembly and a tuple come in a box, and the box is its object.
                if (value is null || (value is ValueType && !IsStruct(value.GetType(), assembly)))
                {
                    return value is null ? Null : Prober.Format(value);
                }

                var index = objects.FindIndex(o => ReferenceEquals(o, value));
                if (index < 0)
                {
                    index = objects.Count;
                    objects.Add(value);
                }

                return Reference(index);
            }

            // A key and a value as numbers; what is none of them, such as an object, says nothing.
            string Key(object? value)
            {
                if (value is string text)
                {
                    var number = Number(text);
                    texts[number] = text;
                    return number;
                }

                return value is bool or char or Enum or sbyte or byte or short or ushort or int or uint or long
                    ? Convert.ToInt64(value is char character ? (int)character : value, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";
            }

            var returned = returnType == typeof(void) ? "void" : Text(result, returnType);
            var after = new List<Cell>();
            for (var i = 0; i < objects.Count; i++)
            {
                if (objects[i] is Cell or string)
                {
                    after.Add(objects[i] as Cell ?? input.Objects[i]);
                    continue;
                }

                if (objects[i] is IList list && HasEntries(list))
                {
                    after.Add(new Cell(i < made.Count ? input.Objects[i].Type : NameOf(list), Enumerable.Range(0, list.Count).ToDictionary(Index, at => Text(list[at]))));
                    continue;
                }

                if (Contents(objects[i]) is { } contents)
                {
                    after.Add(new Cell(i < made.Count ? input.Objects[i].Type : Contained, contents.ToDictionary(c => Key(c.Key), c => Key(c.Value), StringComparer.Ordinal)));
                    continue;
                }

                after.Add(new Cell(NameOf(objects[i].GetType()),
                    fields.Where(f => f.Value.DeclaringType!.IsInstanceOfType(objects[i])).ToDictionary(f => f.Key, f => Text(Inside(f.Value.GetValue(objects[i])), f.Value.FieldType))));
            }

            results.WriteLine(JsonSerializer.Serialize(new Output(true, threw, returned, after, texts.Count == 0 ? null : texts)));
        }

        return true;
    }

    /// <summary>The type of an object that no class of the assembly describes. A rule can only ask whether there is one.</summary>
    internal const string Plain = "System.Object";

    internal static bool IsArray(string type) => type.EndsWith("[]", StringComparison.Ordinal) || IrSlot.Lists.Any(l => type.StartsWith(l, StringComparison.Ordinal)) || IsImmutable(type);

    private static bool IsImmutable(string type) => type.StartsWith(IrSlot.ImmutablePrefix, StringComparison.Ordinal);

    /// <summary>The array in an <c>ImmutableArray</c>, which stands for it; any other value as it is.</summary>
    private static object? Inside(object? value) => value is not null && IsImmutable(value.GetType()) ? ImmutableArrays(nameof(ImmutableCollectionsMarshal.AsArray), value.GetType()).Invoke(null, [value]) : value;

    private static bool IsImmutable(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>);

    private static MethodInfo ImmutableArrays(string method, Type type) => typeof(ImmutableCollectionsMarshal).GetMethod(method)!.MakeGenericMethod(type.GetGenericArguments());

    /// <summary>An array, a <c>List</c>, or what C# makes for <c>[a, b]</c> behind an interface.</summary>
    private static bool HasEntries(IList made) => made is Array { Rank: 1 } || (made.GetType() is { IsGenericType: true } type && (type.GetGenericTypeDefinition() == typeof(List<>) || type.Name.StartsWith("<>z__ReadOnly", StringComparison.Ordinal)));

    private static string NameOf(IList made) => made is Array ? NameOf(made.GetType()) : $"{IrSlot.Lists[0]}{NameOf(made.GetType().GetGenericArguments()[0])}>";

    /// <summary>What stands behind the name of a field in place of the type of its set or dictionary.</summary>
    private const string Contained = "{}";

    internal static bool IsKeyed(string type) => type.EndsWith(Contained, StringComparison.Ordinal) || IrSlot.Keyed.Any(k => type.StartsWith(k, StringComparison.Ordinal));

    /// <summary>A set or a dictionary of the declared type with these keys and values.</summary>
    private static object Filled(Type declared, Dictionary<string, string> contents, Dictionary<string, string>? texts)
    {
        var arguments = declared.GetGenericArguments();
        var type = (arguments.Length == 2 ? typeof(Dictionary<,>) : typeof(HashSet<>)).MakeGenericType(arguments);
        var made = Activator.CreateInstance(type)!;
        var add = type.GetMethod("Add", arguments)!;
        object? Of(Type of, string number)
        {
            if (of == typeof(string))
            {
                return texts?.GetValueOrDefault(number);
            }

            var value = long.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
            return of.IsEnum ? Enum.ToObject(of, value) : of == typeof(char) ? (char)value : of.IsPrimitive ? Convert.ChangeType(value, of, System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        foreach (var (key, value) in contents)
        {
            add.Invoke(made, arguments.Length == 2 ? [Of(arguments[0], key), Of(arguments[1], value)] : [Of(arguments[0], key)]);
        }

        return made;
    }

    /// <summary>The keys of a set or a dictionary of .NET with their values, 0 for a set; null for any other object.</summary>
    private static List<(object? Key, object? Value)>? Contents(object from)
    {
        var generic = from.GetType() is { IsGenericType: true } type ? type.GetGenericTypeDefinition() : null;
        return generic == typeof(Dictionary<,>) ? [.. ((IDictionary)from).Keys.Cast<object>().Select(k => ((object?)k, ((IDictionary)from)[k]))]
            : generic == typeof(HashSet<>) ? [.. ((IEnumerable)from).Cast<object?>().Select(k => (k, (object?)0))] : null;
    }

    private static bool IsStruct(Type type, Assembly assembly) => type is { IsValueType: true, IsEnum: false } && (type.Assembly == assembly || IsTuple(NameOf(type)));

    /// <summary>A tuple, or a part of one (ADR-78).</summary>
    private static bool IsTuple(string name) => name.StartsWith(ProgramTuple.Generic, StringComparison.Ordinal);

    private static string ClassOf(string field) => field[..field.IndexOf("::", StringComparison.Ordinal)];

    /// <summary>The tuples in a type: itself, those in its parts and the entries of a list of them.</summary>
    private static IEnumerable<Type> Tuples(Type type)
        => !type.IsGenericType ? [] : type.GetGenericArguments().SelectMany(Tuples).Concat(IsTuple(NameOf(type)) ? [type] : []);

    /// <summary>The name of a type as the model has it: that of a generic one names its arguments.</summary>
    private static string NameOf(Type type)
        => type.IsArray ? NameOf(type.GetElementType()!) + "[]" : type.IsGenericType ? $"{type.GetGenericTypeDefinition().FullName}<{string.Join(',', type.GetGenericArguments().Select(NameOf))}>" : type.FullName!.Replace('+', '/');

    private static bool IsOptional(string name) => name.StartsWith(ProgramOptional.Prefix, StringComparison.Ordinal);

    private static bool IsText(string name) => name == ProgramStrings.Name || name.StartsWith(ProgramStrings.Name + "::", StringComparison.Ordinal);

    /// <summary>The object of a string.</summary>
    private static Cell OfText(string number, string text) => new(ProgramStrings.Name, new() { [ProgramStrings.Content.Name] = number, [ProgramStrings.Measure.Name] = Index(text.Length) });

    /// <summary>A type or a field that stands for a value without an identity.</summary>
    private static bool IsValue(string name) => IsOptional(name) || IsText(name);

    private static string Number(string text) => IrText.Number(text).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A text as C# writes it.</summary>
    private static string Quoted(string text) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(text, true);

    private static string Index(int at) => at.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Reference(int index) => "#" + Index(index);

    private static FieldInfo FieldOf(Assembly assembly, string name)
    {
        var separator = name.IndexOf("::", StringComparison.Ordinal);
        return assembly.GetType(name[..separator].Replace('/', '+'), throwOnError: true)!
            .GetField(name[(separator + 2)..], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            ?? throw new FormatException("Unknown field " + name);
    }

    /// <summary>
    /// The class itself, or for an abstract one the first class derived from it that has objects. One the code does not ask for
    /// (<paramref name="asked"/>) comes first: it is the case that a switch over the classes can have forgotten.
    /// </summary>
    private static Type? Concrete(Assembly assembly, string name, List<string> asked)
    {
        var type = assembly.GetType(name.Replace('/', '+'), throwOnError: true)!;
        return type.IsAbstract ? assembly.GetTypes().Where(t => t is { IsAbstract: false, ContainsGenericParameters: false } && t.IsSubclassOf(type))
            .MinBy(t => asked.Contains(t.FullName!.Replace('+', '/'))) : type;
    }

    /* The inputs */

    /// <summary>A place that an input fills: a number, or a reference with the fields of the object that can stand there.</summary>
    private sealed class Slot
    {
        public required string Path { get; init; }
        public required ProgramKind Kind { get; init; }
        public IrField? Field { get; init; }

        /// <summary>The class that declares the field; 0 for a parameter or an entry.</summary>
        public int Owner { get; init; }
        public List<Slot> Fields { get; } = [];

        /// <summary>For an array or a list its type as the signature names it; <see cref="Fields"/> are then the entries of the longest one.</summary>
        public string? Array { get; init; }
        public List<string> Choices { get; } = [];

        /// <summary>For a set or a dictionary what each choice has in it.</summary>
        public Dictionary<string, Dictionary<string, string>> Contents { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>More keys than this are not put into a set or a dictionary.</summary>
    private const int MaxKeys = 6;

    private const string New = "new";

    /// <summary>What C# writes for an <c>ImmutableArray</c> without an array.</summary>
    private const string Default = "default";

    /// <summary>An object of a class derived from the declared one, for code that asks for the class.</summary>
    private static string NewOf(ProgramClass type) => $"{New} {type.Name}";

    /// <summary>The longest array tried: long enough to leave out the first, the last or every second entry.</summary>
    private const int MaxLength = 3;

    /// <summary>The longest text tried only for its length or its characters.</summary>
    private const int MaxText = 256;

    private const int MostTexts = 200;

    /// <summary>The longest text of a rule that is taken apart for the texts it can be joined from.</summary>
    private const int MaxPieces = 32;

    private static string NewArray(int length) => $"new[{Index(length)}]";

    private static IrField FieldName(ProgramField field)
    {
        var separator = field.Name.IndexOf("::", StringComparison.Ordinal);
        return new IrField(field.Name[..separator], field.Name[(separator + 2)..]);
    }

    /// <summary>The name of a field for the reader; behind an automatic property that of the property.</summary>
    public static string Display(IrField field)
        => IsValue(field.DeclaringType) ? "Value" : field.Name.StartsWith('<') && field.Name.IndexOf('>') is var end and > 0 ? field.Name[1..end] : field.Name;

    public static string Display(IrPlace place, IReadOnlyList<string> names)
        => (place.Root == IrPlace.ResultRoot ? "result" : names[place.Root])
            + string.Concat(place.Fields.Where((f, i) => (i == 0 && place.Root == IrPlace.ResultRoot) || !IsValue(f.DeclaringType)).Select(f => IrArray.IsStep(f) && !f.Equals(IrArray.Length) ? $"[{f.Name}]" : "." + Display(f)));

    /// <summary>The places an input fills, objects before their fields. Below a parameter two objects deep, and as deep as the contract reads.</summary>
    private static (List<Slot> Roots, List<Slot> All) Slots(IrRule rule, ProgramImage image, IReadOnlyList<string> names, SortedSet<BigInteger> constants, IReadOnlyDictionary<string, string> texts)
    {
        var all = new List<Slot>();
        var classes = image.Classes.ToDictionary(c => c.Token);
        // A condition for entries reads the arguments of the call too.
        var read = rule.Observed.SelectMany(o => o.Places).Concat(rule.Observed.SelectMany(o => o.Entries).SelectMany(e => e.Places).Where(p => p.Root >= IrObservation.CallRoot)
            .Select(p => new IrPlace(p.Root - IrObservation.CallRoot, p.Fields, p.Old))).Where(p => p.Root != IrPlace.ResultRoot).ToList();
        Slot Add(string path, ProgramKind kind, IrField? field, int owner, int depth, List<IrPlace> below)
        {
            var slot = new Slot { Path = path, Kind = kind, Field = field, Owner = owner };
            all.Add(slot);
            switch (kind.Shape)
            {
                case ProgramShape.Bool:
                    slot.Choices.AddRange(["false", "true"]);
                    break;
                case var _ when owner == ProgramStrings.Class:
                    slot.Choices.AddRange(texts.Keys);
                    break;
                case var _ when kind.IsInteger:
                    var number = Enum.Parse<IrNumber>(kind.Shape.ToString());
                    var (min, max) = (number.Min(), number.Max());
                    slot.Choices.AddRange(constants.Concat([0, 1, 2, 3, 7, 100, -1, -2, min, min + 1, max / 2, max / 2 + 1, max - 1, max]).Where(v => v >= min && v <= max).Distinct()
                        .OrderBy(BigInteger.Abs).ThenBy(v => v.Sign < 0).Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    break;
                case ProgramShape.BigInteger:
                    slot.Choices.AddRange(Prober.Exact(constants));
                    break;
                case ProgramShape.Decimal:
                    slot.Choices.AddRange(Prober.Decimals(rule, constants));
                    break;
                case ProgramShape.Reference when classes.TryGetValue(kind.Class, out var type) && (type.IsStruct || depth < 2 || (field is null && kind.Class == ProgramStrings.Class) || below.Exists(p => p.Fields.Count > depth)):
                    var derived = image.Classes.Where(c => c != type && c.Bases.Contains(kind.Class)).ToList();
                    slot.Choices.Add(New);
                    slot.Choices.AddRange(derived.Select(NewOf));
                    // A struct is never null, and no other place holds the same one.
                    if (!type.IsStruct && !(rule.Target.IsInstance && all.Count == 1))
                    {
                        slot.Choices.Add(Null);
                        slot.Choices.AddRange(all.Where(s => !IsValue(type.Name) && s != slot && s.Choices.Contains(New) && s.Kind.Class != 0 && classes[s.Kind.Class].Bases.Contains(kind.Class)).Select(s => s.Path));
                    }

                    foreach (var f in image.Fields.Where(f => (type.Bases.Contains(f.Owner) || derived.Exists(d => d.Bases.Contains(f.Owner))) && f.Kind.Shape != ProgramShape.Other && (f.Owner != ProgramStrings.Class || f.Token == ProgramStrings.Field)).OrderBy(f => IsTuple(f.Name) ? f.Name : "", StringComparer.Ordinal))
                    {
                        var name = FieldName(f);
                        // The name means the field of the most derived class; one that it hides is named with its own class.
                        var at = path + "." + Display(name);
                        var hidden = slot.Fields.Exists(s => s.Path == at) || image.Fields.Any(o => o.Owner != f.Owner && classes.GetValueOrDefault(o.Owner)?.Bases.Contains(f.Owner) == true
                            && (type.Bases.Contains(o.Owner) || derived.Exists(d => d.Bases.Contains(o.Owner))) && Display(FieldName(o)) == Display(name));
                        slot.Fields.Add(Add(hidden ? $"{at} ({name.DeclaringType})" : at, f.Kind, name, f.Owner, depth + 1, below.Where(p => p.Fields.Count > depth && p.Fields[depth].Equals(name)).ToList()));
                    }

                    break;
                case ProgramShape.Array or ProgramShape.List when field is not null && below.Exists(p => p.Fields.Count > depth || (p.Fields.Count == depth && (kind.Shape == ProgramShape.List || IsImmutable(kind)))):
                    slot = new Slot { Path = path, Kind = kind, Field = field, Owner = owner, Array = field + "[]" };
                    all[^1] = slot;
                    slot.Choices.AddRange(Enumerable.Range(0, MaxLength + 1).Select(NewArray).Reverse());
                    slot.Choices.Add(IsImmutable(kind) ? Default : Null);
                    for (var i = 0; i < MaxLength; i++)
                    {
                        slot.Fields.Add(Add($"{path}[{Index(i)}]", kind.Element, null, 0, depth + 1, Under(below, IrArray.Entry(i), depth)));
                        if (kind.Shape == ProgramShape.Array)
                        {
                            // The kind does not say whether the entries have a sign.
                            slot.Fields[^1].Choices.RemoveAll(c => c.StartsWith('-'));
                        }
                    }

                    break;
                case ProgramShape.Reference when kind.Class == 0 && image.Fields.FirstOrDefault(f => f.Owner == owner && field is not null && FieldName(f).Equals(field)) is { } held && image.Keyed.TryGetValue(held.Token, out var type):
                    slot = Keyed(path, kind, type, field + Contained, field, owner);
                    all[^1] = slot;
                    break;
                case ProgramShape.Reference when kind.Class == 0 && below.Exists(p => p.Fields.Count == depth):
                    slot.Choices.AddRange([New, Null]);
                    break;
                default:
                    slot.Choices.Add(IsImmutable(kind) ? Default : Null);
                    break;
            }

            return slot;
        }

        // The array of an ImmutableArray can be missing, which a rule asks without reading it.
        bool IsImmutable(ProgramKind kind) => image.Types.ArgumentOf(kind.Type, ProgramTypes.Immutable) != 0;

        // All keys at first, so that a question for one of them is met; then none, one and all but one.
        Slot Keyed(string path, ProgramKind kind, string type, string cell, IrField? field = null, int owner = 0)
        {
            var arguments = Prober.TypeNames($"({type[(type.IndexOf('<', StringComparison.Ordinal) + 1)..^1]})");
            var slot = new Slot { Path = path, Kind = kind, Field = field, Owner = owner, Array = cell };
            List<string> Numbers(string of) => [.. of == ProgramStrings.Name ? texts.Keys : constants.Concat([0, 1, 2, 3, -1, 7]).Where(v => IrNumbers.Parse(of) is { } number ? v >= number.Min() && v <= number.Max() : v >= 0 && v <= (of == "System.Boolean" ? 1 : sbyte.MaxValue))
                .Where(v => v >= long.MinValue && v <= long.MaxValue).Distinct().Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))];
            var keys = Numbers(arguments[0]).Take(MaxKeys).ToList();
            var values = arguments.Count == 2 && IrNumbers.Parse(arguments[1]) is not null ? Numbers(arguments[1]) : ["0"];
            foreach (var kept in new[] { keys, [] }.Concat(keys.Select(k => new List<string> { k })).Concat(keys.Select(k => keys.Where(o => o != k).ToList())))
            {
                for (var first = 0; first < (kept.Count == 0 ? 1 : values.Count); first++)
                {
                    var contents = kept.Select((k, at) => (k, Value: values[(first + at) % values.Count])).ToDictionary(k => k.k, k => k.Value, StringComparer.Ordinal);
                    string Named(string key) => arguments[0] == ProgramStrings.Name ? Quoted(texts[key]) : key;
                    var shown = "{" + string.Join(", ", contents.Select(c => arguments.Count == 2 ? $"[{Named(c.Key)}] = {c.Value}" : Named(c.Key))) + "}";
                    if (slot.Contents.TryAdd(shown, contents))
                    {
                        slot.Choices.Add(shown);
                    }
                }
            }

            slot.Choices.Add(Null);
            return slot;
        }

        Slot Asked(string path, ProgramKind kind, string type)
        {
            var slot = Keyed(path, kind, type, type);
            all.Add(slot);
            return slot;
        }

        static List<IrPlace> Under(List<IrPlace> places, IrField step, int depth) => places.Where(p => p.Fields.Count > depth && p.Fields[depth].Equals(step)).ToList();

        // The entries of both arrays are filled as deep as their comparison reads.
        Slot Entries(string path, ProgramKind kind, string type, int root)
        {
            var slot = new Slot { Path = path, Kind = kind, Array = type };
            slot.Choices.AddRange(Enumerable.Range(0, MaxLength + 1).Select(NewArray).Reverse());
            slot.Choices.Add(ObjectProber.IsImmutable(type) ? Default : Null);
            slot.Choices.AddRange(all.Where(s => s.Array == type).Select(s => s.Path));
            all.Add(slot);
            var entry = kind.Shape == ProgramShape.Array && rule.Target.Arguments[root].Element?.Number is { } number ? ProgramKind.Integer(number.ClrName())!.Value : kind.Element;
            var below = rule.Observed.Where(o => o.Kind == IrObservationKind.Items)
                .SelectMany(o => o.Entries.SelectMany(e => e.Places).Where(p => p.Root is >= 0 and < IrObservation.CallRoot && o.Places.ElementAt(p.Root).Root == root)).ToList();
            var chosen = rule.Observed.Where(o => o.Kind == IrObservationKind.Entry && o.Place.Root == root && o.Place.Fields.Count == 0).Select(o => new IrPlace(root, o.Below, o.Place.Old)).ToList();
            for (var i = 0; i < MaxLength; i++)
            {
                // What a clause reads from the entry itself starts behind the step to it.
                var own = Under(read.Where(p => p.Root == root).ToList(), IrArray.Entry(i), 0).Select(p => new IrPlace(root, p.Fields.Skip(1).ToList(), p.Old));
                slot.Fields.Add(Add($"{path}[{Index(i)}]", entry, null, 0, 0, [.. below, .. chosen, .. own]));
            }

            return slot;
        }

        var parameters = image.Methods.First(m => m.Token == image.Entry).Parameters;
        return (parameters.Select((k, i) => k.Shape is ProgramShape.Array or ProgramShape.List ? Entries(names[i], k, rule.Target.Arguments[i].Name, i) : rule.Target.Arguments[i].IsKeyed ? Asked(names[i], k, rule.Target.Arguments[i].Name) : Add(names[i], k, null, 0, 0, read.Where(p => p.Root == i).ToList())).ToList(), all);
    }

    /// <summary>An input as objects of the contract and as the text for the child process, with the choices that made it.</summary>
    public sealed class Candidate
    {
        internal List<(string Path, string Value, IrField? Field, int Root)> Choices { get; } = [];
        public required Input Input { get; init; }

        /// <summary>The arguments with new objects on every call, so that a reader may change them.</summary>
        public List<object?> Arguments() => Heap(Input.Objects, Input.Arguments, Input.Texts);
    }

    /// <summary>The objects behind a list of cells. A number has the type its text and its field say; both are the same for the expressions.</summary>
    /// <param name="texts">The text of every number that stands for one.</param>
    internal static List<object?> Heap(List<Cell> cells, IEnumerable<string> values, IReadOnlyDictionary<string, string>? texts = null)
    {
        var objects = cells.Select((c, i) => new IrObject(i, c.Type) { Text = c.Type == ProgramStrings.Name ? texts?.GetValueOrDefault(c.Fields[ProgramStrings.Content.Name]) : null }).ToList();
        object? Value(string text) => text switch
        {
            Null => null,
            "true" or "false" => IrValue.Of(text == "true"),
            _ when text[0] == '#' => objects[int.Parse(text.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)],
            _ when IrDecimal.Parse(text) is { } units => IrValue.Of(IrType.Decimal, units),
            _ => IrValue.Of(IrType.Int64, BigInteger.Parse(text, System.Globalization.CultureInfo.InvariantCulture)),
        };
        foreach (var (at, cell) in objects.Zip(cells))
        {
            if (IsKeyed(cell.Type))
            {
                at.Keys = cell.Fields.ToDictionary(f => BigInteger.Parse(f.Key, System.Globalization.CultureInfo.InvariantCulture), f => long.Parse(f.Value, System.Globalization.CultureInfo.InvariantCulture));
                continue;
            }

            if (IsArray(cell.Type))
            {
                at.Items = Enumerable.Range(0, cell.Fields.Count).Select(i => Value(cell.Fields[Index(i)])).ToList();
                continue;
            }

            foreach (var (name, text) in cell.Fields)
            {
                var separator = name.IndexOf("::", StringComparison.Ordinal);
                at.Fields[new IrField(name[..separator], name[(separator + 2)..])] = name == ProgramStrings.Content.Name ? IrValue.Of(IrType.BigInteger, BigInteger.Parse(text, System.Globalization.CultureInfo.InvariantCulture)) : Value(text);
            }
        }

        return values.Select(Value).ToList();
    }

    /// <summary>
    /// Inputs that the precondition admits: small numbers first, all combinations or a selection spread over them, the same in every run.
    /// Then, in addition and up to the same limit, inputs with the constants of the code (<paramref name="code"/>) and the numbers that texts of the rule name.
    /// </summary>
    public static IReadOnlyList<Candidate> Candidates(IrRule rule, ProgramImage image, IReadOnlyList<string> names, int limit = 4096, IEnumerable<long>? code = null)
    {
        var result = Selection(rule, image, names, limit, []);
        if (code is not null)
        {
            var seen = result.Select(c => JsonSerializer.Serialize(c.Input)).ToHashSet(StringComparer.Ordinal);
            result.AddRange(Selection(rule, image, names, limit, code.Concat(IrText.In(rule).Select(IrText.Written).OfType<long>())).Where(c => seen.Add(JsonSerializer.Serialize(c.Input))));
        }

        return result;
    }

    /// <summary>
    /// The texts of the rule and the code, and some that neither of them names. Where the length counts, also texts about as long as the numbers there say, and where a character counts,
    /// also those made of a character named there. Where the code looks for a start or an end, also texts that have it and are longer.
    /// </summary>
    private static IEnumerable<string> Texts(IrRule rule, ProgramImage image, IReadOnlyCollection<System.Numerics.BigInteger> constants)
    {
        var searches = image.Methods.Where(m => m.Name is ProgramStrings.StartName or ProgramStrings.EndName).ToList();
        var ofCharacters = searches.Any(m => m.Parameters.Count == 2);
        var characters = ofCharacters || image.Methods.Any(m => m.Name == ProgramStrings.CharacterName) ? constants.Where(c => c > 0 && c <= char.MaxValue).Select(c => (char)(ushort)c).ToList() : [];
        var lengths = characters.Count > 0 || image.Methods.Any(m => m.Name == ProgramStrings.LengthName) || rule.Observed.SelectMany(o => o.Fields).Contains(IrText.Length) || rule.Observed.Any(o => o.Text is not null)
            ? constants.Where(c => c >= 0 && c <= MaxText).SelectMany(c => new[] { (int)c - 1, (int)c, (int)c + 1 }).Where(n => n > 0).Distinct().Order().ToList() : [];
        // At most eight, because each is also put together with each other one.
        var sought = (searches.Any(m => m.Parameters.Count == 3) ? image.Texts.Values.Order(StringComparer.Ordinal) : Enumerable.Empty<string>()).Concat(ofCharacters ? characters.Select(c => c.ToString()) : []).Take(8).ToList();
        var longer = sought.SelectMany(t => new[] { t, t + "a", "a" + t }).Concat(sought.SelectMany(start => sought.Select(end => start + "a" + end)));
        // A text the rule compares with joined ones is made of its beginnings and ends.
        var pieces = rule.Observed.Any(o => o.Text is not null) ? IrText.In(rule).Where(t => t.Length is > 1 and <= MaxPieces).SelectMany(t => Enumerable.Range(1, t.Length - 1).SelectMany(n => new[] { t[..n], t[n..] })) : [];
        return IrText.In(rule).Concat(image.Texts.OrderBy(t => t.Value, StringComparer.Ordinal).Select(t => t.Value)).Concat(["", "a", "b"]).Concat(longer).Concat(pieces)
            .Concat(characters.Prepend('a').SelectMany(c => lengths.Select(n => new string(c, n)))).Distinct(StringComparer.Ordinal).Take(MostTexts);
    }

    private static List<Candidate> Selection(IrRule rule, ProgramImage image, IReadOnlyList<string> names, int limit, IEnumerable<long> code)
    {
        var constants = Prober.Constants(rule, code);
        var texts = image.HasTexts ? Texts(rule, image, constants).ToDictionary(Number, t => t, StringComparer.Ordinal) : null;
        var (roots, all) = Slots(rule, image, names, constants, texts ?? []);
        var classes = image.Classes.ToDictionary(c => c.Token);
        var asked = all.Exists(s => s.Choices.Exists(c => classes.Values.Any(k => c == NewOf(k)))) ? classes.Values.Select(c => c.Name).ToList() : null;
        var found = new List<Candidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Try(Func<int, string> choice)
        {
            var values = all.Select((s, i) => (Slot: s, Value: choice(i))).ToDictionary(s => s.Slot, s => s.Value);
            var cells = new List<Cell>();
            var indices = new Dictionary<string, string>(StringComparer.Ordinal);
            // Only the texts of this input: every line for the child has its table with it, and two inputs are the same whatever texts the others have.
            var used = texts is null ? null : new Dictionary<string, string>(StringComparer.Ordinal);
            var candidate = new Candidate { Input = new Input(cells, [], asked, used) };
            void Use(string number)
            {
                // The key of a dictionary with numbers stands for itself.
                if (texts?.TryGetValue(number, out var text) == true)
                {
                    used![number] = text;
                }
            }

            string? Place(Slot slot, int root)
            {
                var value = values[slot];
                candidate.Choices.Add((slot.Path, value, slot.Field, root));
                if (value == Default)
                {
                    return Null;
                }

                if (slot.Contents.TryGetValue(value, out var contents))
                {
                    var at = Reference(cells.Count);
                    cells.Add(new Cell(slot.Array!, contents));
                    foreach (var key in contents.Keys)
                    {
                        Use(key);
                    }

                    return at;
                }

                var length = slot.Array is null ? -1 : Enumerable.Range(0, MaxLength + 1).FirstOrDefault(n => value == NewArray(n), -1);
                var plain = slot.Kind.Class == 0 && value == New;
                var made = slot.Kind.Shape != ProgramShape.Reference || plain ? null
                    : value == New ? classes[slot.Kind.Class] : classes.Values.FirstOrDefault(c => value == NewOf(c));
                if (made is null && length < 0 && !plain)
                {
                    // Another place: only if there is an object of its own.
                    return slot.Kind.Shape is not (ProgramShape.Reference or ProgramShape.Array or ProgramShape.List) || value == Null ? value : indices.GetValueOrDefault(value);
                }

                var index = Reference(cells.Count);
                indices[slot.Path] = index;
                var cell = new Cell(slot.Array ?? made?.Name ?? Plain, []);
                cells.Add(cell);
                foreach (var (field, at) in (made is null ? slot.Fields.Take(length) : slot.Fields.Where(f => made.Bases.Contains(f.Owner))).Select((f, i) => (f, i)))
                {
                    if (Place(field, root) is not { } content)
                    {
                        return null;
                    }

                    cell.Fields[field.Field?.ToString() ?? Index(at)] = content;
                    if (field.Owner == ProgramStrings.Class)
                    {
                        Use(content);
                        // The text says how long it is.
                        cell.Fields[ProgramStrings.Measure.Name] = Index(texts![content].Length);
                    }
                }

                return index;
            }

            for (var i = 0; i < roots.Count; i++)
            {
                if (Place(roots[i], i) is not { } argument)
                {
                    return;
                }

                candidate.Input.Arguments.Add(argument);
            }

            if (seen.Add(JsonSerializer.Serialize(candidate.Input))
                && (rule.Requires is null || IrEvaluator.Evaluate(rule.Requires, IrCall.Entered(candidate.Arguments()).Read(rule), null).IsTrue))
            {
                found.Add(candidate);
            }
        }

        var total = all.Aggregate(BigInteger.One, (product, s) => product * s.Choices.Count);
        var step = BigInteger.One;
        if (total > limit)
        {
            step = total * 618 / 1000;
            while (BigInteger.GreatestCommonDivisor(step, total) != 1)
            {
                step++;
            }

            // First the inputs with one value everywhere, once with an object at every reference and once with none.
            foreach (var value in all.SelectMany(s => s.Choices).Distinct(StringComparer.Ordinal).ToList())
            {
                Try(i => all[i].Choices.Contains(value) ? value : all[i].Choices[0]);
            }

            // Two long arrays hardly ever agree by chance: start with equal ones and change one place at a time.
            if (all.Exists(s => s.Array is not null))
            {
                for (var changed = 0; changed < all.Count; changed++)
                {
                    foreach (var value in all[changed].Choices.Skip(1))
                    {
                        var at = changed;
                        Try(i => i == at ? value : all[i].Choices[0]);
                    }
                }
            }
        }

        var position = BigInteger.Zero;
        for (var looked = 0; looked < total && looked < MaxLooked && found.Count < limit; looked++)
        {
            var chosen = new string[all.Count];
            var rest = position;
            for (var i = all.Count - 1; i >= 0; i--)
            {
                rest = BigInteger.DivRem(rest, all[i].Choices.Count, out var choice);
                chosen[i] = all[i].Choices[(int)choice];
            }

            Try(i => chosen[i]);
            position = (position + step) % total;
        }

        return found;
    }

    /* The comparison */

    /// <summary>Runs the inputs in a child process.</summary>
    public static async Task<(IReadOnlyList<Output>? Outputs, string? Error, int? EndedAt)> ExecuteAsync(string assemblyPath, int token, ProgramImage image,
        IReadOnlyList<Candidate> inputs, string workDirectory, TimeSpan timeout, CancellationToken ct, IReadOnlyDictionary<string, string?>? environment = null, string? beside = null, ProbeChildren? children = null)
    {
        // The DLL has no class for a query of Where or Select (ADR-75).
        var fields = JsonSerializer.Serialize(image.Fields.Where(f => f.Kind.Shape != ProgramShape.Other && !SyntheticTokens.IsOfQuery(f.Owner)).Select(f => f.Name));
        var (lines, error, endedAt) = await Prober.RunAsync([.. Prober.Beside(beside), Path.GetFullPath(assemblyPath), token.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            [fields, .. inputs.Select(i => JsonSerializer.Serialize(i.Input))], inputs.Count, workDirectory, timeout, ct, environment, children).ConfigureAwait(false);
        if (lines is null)
        {
            return (null, error, endedAt);
        }

        try
        {
            return (lines.Select(l => JsonSerializer.Deserialize<Output>(l) ?? throw new JsonException("Empty line.")).ToList(), null, null);
        }
        catch (JsonException e)
        {
            return (null, "The probe process returned an unreadable result: " + e.Message, null);
        }
    }

    /// <summary>The choices for the reader: a Nullable with a value is this value, a string its text.</summary>
    private static IEnumerable<(string Path, string Value, IrField? Field, int Root)> Read(Candidate input)
    {
        var held = input.Choices.Where(c => c.Field is { } f && IsValue(f.DeclaringType)).ToDictionary(c => c.Path[..c.Path.LastIndexOf('.')], c => IsText(c.Field!.DeclaringType) ? Quoted(input.Input.Texts![c.Value]) : c.Value, StringComparer.Ordinal);
        return input.Choices.Where(c => c.Field is null || !IsValue(c.Field.DeclaringType)).Select(c => held.TryGetValue(c.Path, out var value) ? c with { Value = value } : c);
    }

    /// <summary>An input as the reader sees it.</summary>
    internal static string Shown(Candidate input) => string.Join(", ", Read(input).Select(c => $"{c.Path} = {c.Value}"));

    /// <summary>How an execution ended, with everything the child process saw of it.</summary>
    internal static string Shown(Output output)
        => (output.Threw is { } threw ? "throw " + threw : output.Result) + string.Concat(output.Objects.SelectMany((o, i) => o.Fields.Select(f => $", #{i}.{f.Key} = {f.Value}")));

    /// <summary>Compares the executions with the contract. The first one that violates it is the counterexample.</summary>
    /// <param name="names">The names of the arguments, <c>this</c> first.</param>
    public static Observations Judge(IrRule rule, IReadOnlyList<string> names, IReadOnlyList<(IrExpr Condition, SourceTrace.Place Place)> postconditions,
        SourceTrace? trace, IReadOnlyList<Candidate> inputs, IReadOnlyList<Output> outputs, IReadOnlyList<SourceTrace.Place>? throws = null)
    {
        Counterexample? counterexample = null;
        foreach (var (input, output) in inputs.Zip(outputs).Where(p => p.Second.Built))
        {
            IrCall? call = null;
            IrValue? result = null;
            var asked = IrEvaluator.Outcome(rule, IrCall.Entered(input.Arguments()).Read(rule));
            if (output.Threw is null)
            {
                var texts = (input.Input.Texts ?? []).Concat(output.Texts ?? []).DistinctBy(t => t.Key).ToDictionary(StringComparer.Ordinal);
                var after = Heap(output.Objects, output.Result == "void" ? input.Input.Arguments : [.. input.Input.Arguments, output.Result], texts);
                var returned = output.Result == "void" ? null : after[^1];
                if (rule.Target.Result.Element is not null && returned is IrObject { Items: null })
                {
                    // Another class behind the interface, such as a HashSet: nothing was read of it.
                    continue;
                }

                call = IrCall.Returned(input.Arguments(), after, returned);
                result = returned as IrValue?;
            }

            if (Prober.Ends(asked, output.Threw is null ? null : Counterexample.Throw + output.Threw, () => IrEvaluator.Evaluate(rule.Ensures, call!.Read(rule), result).IsTrue))
            {
                continue;
            }

            var violated = call is null || asked.Clause >= 0 ? default : postconditions.Select(p => (p.Place, Value: IrEvaluator.Evaluate(p.Condition, call.Read(rule), result))).FirstOrDefault(p => !p.Value.IsTrue);
            counterexample = Prober.Blame(new Counterexample
            {
                Args = Read(input).Select(c => $"{c.Path} = {Shown(rule, trace, c.Field, c.Root, c.Value)}").ToList(),
                Actual = call is null ? "throw " + output.Threw : Actual(rule, names, trace, call, output),
                Source = "boundary-search",
                Leaves = Place(trace?.Leaves(input.Arguments(), call is not null && output.Result != "void")),
                Violated = Place(violated.Place),
                ClauseOverflows = violated.Value.IsOverflow ? true : null,
            }, asked, throws);
            break;
        }

        return new Observations { CandidatesTried = inputs.Count, InDomain = outputs.Count(o => o.Built), Counterexample = counterexample };
    }

    private static SourcePlace? Place(SourceTrace.Place? place) => place is null ? null : new SourcePlace(place.File, place.Line, place.Column, place.Text);

    private static string Shown(IrRule rule, SourceTrace? trace, IrField? field, int root, string value)
    {
        var parameter = root - (rule.Target.IsInstance ? 1 : 0);
        return trace is null ? value : field is not null ? trace.DisplayField(field, value) : parameter < 0 ? value : trace.DisplayArgument(parameter, value);
    }

    /// <summary>A returned tuple with its parts, as C# writes one.</summary>
    private static string Written(Cell tuple, SourceTrace? trace, Output output)
    {
        string Part(string field, string text)
        {
            if (text[0] != '#')
            {
                var name = ClassOf(field);
                return trace?.DisplayField(new IrField(name, field[(name.Length + 2)..]), text) ?? text;
            }

            var held = output.Objects[int.Parse(text.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)];
            return IsTuple(held.Type) ? Written(held, trace, output) : IsText(held.Type) ? Quoted(output.Texts![held.Fields[ProgramStrings.Content.Name]])
                : IsOptional(held.Type) ? held.Fields.Values.Single() : IsArray(held.Type) ? "an array" : "an object of " + held.Type;
        }

        return "(" + string.Join(", ", tuple.Fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => Part(f.Key, f.Value))) + ")";
    }

    /// <summary>More entries of a returned array or list than this are not shown; their number is.</summary>
    private const int MaxShown = 10;

    /// <summary>The returned value, the entries of a returned array or list, the fields of a returned object and the changed fields, as far as the contract reads them.</summary>
    private static string Actual(IrRule rule, IReadOnlyList<string> names, SourceTrace? trace, IrCall call, Output output)
    {
        var made = output.Result[0] == '#' ? ObjectAt(output, output.Result) : null;
        var value = made is null ? output.Result : IsText(made.Type) ? Quoted(output.Texts![made.Fields[ProgramStrings.Content.Name]]) : IsOptional(made.Type) ? made.Fields.Values.Single() : null;
        var isTuple = made is not null && IsTuple(made.Type);
        var entries = made is not null && IsArray(made.Type) ? made.Fields : null;
        var result = entries is not null ? Entries(rule, trace, output, entries) : isTuple ? Written(made!, trace, output) : value is null ? "an object of " + made!.Type : trace?.DisplayResult(value) ?? value;
        bool IsShown(IrPlace place) => entries is not null && place is { Root: IrPlace.ResultRoot, Fields: [var step, ..] } && (step.Equals(IrArray.Length) || int.Parse(step.Name, System.Globalization.CultureInfo.InvariantCulture) < Math.Min(entries.Count, MaxShown));
        var fields = rule.Observed.Where(o => o.Kind == IrObservationKind.Value && !o.Place.Old && !IsShown(o.Place) && o.Place.Fields.Count > (o.Place.Root == IrPlace.ResultRoot && o.Place.Fields is [var first, ..] && IsValue(first.DeclaringType) ? 1 : 0)).Distinct()
            .Where(o => !(isTuple && o.Place.Root == IrPlace.ResultRoot && o.Place.Fields.All(f => IsTuple(f.DeclaringType) || IsValue(f.DeclaringType))))
            .Where(o => o.Place.Fields is not [.., var last] || !IrText.Length.Equals(last)).Select(o => (o.Place, Value: call.Read(o))).Where(o => !o.Value.IsOverflow
                && (o.Place.Root == IrPlace.ResultRoot || !o.Value.Equals(call.Read(IrObservation.Value(new IrPlace(o.Place.Root, o.Place.Fields, true), o.Value.Type)))))
            .Select(o => $"{Display(o.Place, names)} = {(IsText(o.Place.Fields[^1].DeclaringType) ? Quoted((output.Texts ?? [])[o.Value.ToString()]) : Shown(rule, trace, o.Place.Fields[^1], 0, o.Value.ToString()))}").ToList();
        return fields.Count == 0 ? result : $"{result}, afterwards {string.Join(", ", fields)}";
    }

    private static Cell ObjectAt(Output output, string reference) => output.Objects[int.Parse(reference.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)];

    /// <summary>The first entries as C# writes them. Of an object its class and the fields the contract reads of an entry.</summary>
    private static string Entries(IrRule rule, SourceTrace? trace, Output output, Dictionary<string, string> entries)
    {
        var read = rule.Observed.Where(o => o.Place.Root == IrPlace.ResultRoot).SelectMany(o => o.Kind == IrObservationKind.Items
                ? o.Entries.SelectMany(e => e.Places).Where(p => p.Root is >= 0 and < IrObservation.CallRoot).Select(p => p.Fields is [var own, ..] ? own : null)
                : o.Places.Where(p => p.Root == IrPlace.ResultRoot).Select(p => p.Fields is [_, var own, ..] ? own : null))
            .OfType<IrField>().Where(f => !IrArray.IsStep(f) && !IsValue(f.DeclaringType)).Distinct().ToList();
        string Shown(string content, Func<string, string> number)
        {
            if (content[0] != '#')
            {
                return content == Null ? content : number(content);
            }

            var at = ObjectAt(output, content);
            return IsText(at.Type) ? Quoted(output.Texts![at.Fields[ProgramStrings.Content.Name]]) : IsOptional(at.Type) ? number(at.Fields.Values.Single())
                : IsArray(at.Type) ? $"{(at.Fields.Count == 1 ? "1 entry" : Index(at.Fields.Count) + " entries")}" : Simple(at.Type);
        }

        string Entry(string content)
        {
            if (content[0] == '#' && ObjectAt(output, content) is var tuple && IsTuple(tuple.Type))
            {
                return Written(tuple, trace, output);
            }

            var fields = content[0] == '#' && ObjectAt(output, content) is var at && !IsText(at.Type) ? read.Where(f => at.Fields.ContainsKey(f.ToString()))
                .Select(f => $"{Display(f)} = {Shown(at.Fields[f.ToString()], v => trace?.DisplayField(f, v) ?? v)}").ToList() : [];
            return Shown(content, v => trace?.DisplayEntry(v) ?? v) + (fields.Count == 0 ? "" : $" {{ {string.Join(", ", fields)} }}");
        }

        var shown = string.Join(", ", Enumerable.Range(0, Math.Min(entries.Count, MaxShown)).Select(i => Entry(entries[Index(i)])));
        return entries.Count > MaxShown ? $"[{shown}, ...] with {Index(entries.Count)} entries" : $"[{shown}]";
    }

    /// <summary>The name of a class without its namespace and the types around it.</summary>
    private static string Simple(string type) => type[(type.LastIndexOfAny(['.', '/']) + 1)..];
}
