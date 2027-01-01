namespace Selvage.Cli.Pipeline;

/// <summary>
/// The proof that the precondition of a rule can be met: the first of the inputs the search would try, written as data. Lean computes
/// that it is one. Which input it is follows from the contract and the DLL alone, so that the proof file stays the same in every run.
/// </summary>
internal static class Witness
{
    /// <summary>The first admitted input of a rule about values, or null.</summary>
    public static IReadOnlyList<string>? Values(IrRule bound, IReadOnlyList<CatalogExample> examples, AssemblyImage image, int token, IReadOnlyDictionary<string, EnumFact> enums)
        => Prober.UnreadableExample(bound.Target, examples) is null
            ? Prober.Candidates(bound, examples, members: Prober.Members(bound.Target.Signature, enums), code: CodeConstants.Of(image, token, IrText.Written)).FirstOrDefault(c => Prober.InDomain(bound, c)) : null;

    /// <summary>For the model of a single method: <c>Selvage.Contract.Satisfiable</c>.</summary>
    public static string? Scalar(IrRule bound, IReadOnlyList<string>? input) => input is null ? null
        : $"⟨[{string.Join(", ", input.Select((v, i) => LeanEmitter.Value(bound.Target.Parameters[i], v)))}], by decide +kernel, by decide +kernel⟩";

    /// <summary>For the model of programs: <c>Selvage.Program.Contract.Satisfiable</c>.</summary>
    /// <param name="labels">The numbers of the tokens in the proof file.</param>
    public static string? Program(IrRule bound, IReadOnlyList<string>? values, ProgramImage program, AssemblyImage image, int token, TokenLabels labels)
    {
        var input = !bound.Target.IsScalar
            ? ObjectProber.Candidates(bound, program, bound.Target.Arguments.Select((_, i) => "a" + i.ToString(CultureInfo.InvariantCulture)).ToList(), limit: 1, code: CodeConstants.Of(image, token, IrText.Written)) is [var first, ..] ? first.Input : null
            : values is null ? null : new ObjectProber.Input([], [.. values]);
        return input is null ? null : $"Selvage.Program.Start.satisfies {Start(bound, program, input, labels)} (by decide +kernel)";
    }

    /// <summary>An input as data of the type <c>Selvage.Program.Start</c>.</summary>
    /// <param name="labels">The numbers of the tokens in the proof file.</param>
    public static string Start(IrRule bound, ProgramImage program, ObjectProber.Input input, TokenLabels labels)
    {
        var fields = program.Fields.GroupBy(f => f.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var classes = program.Classes.GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Token, StringComparer.Ordinal);
        // No class has this number: an object about which nothing else is known.
        classes[ObjectProber.Plain] = 0;
        // Lean keeps the arrays and lists behind the objects.
        var held = program.Statics.Where(s => s.Method == 0 && s.Empty is null).ToList();
        var arrays = input.Objects.Where(o => ObjectProber.IsArray(o.Type)).ToList();
        var others = input.Objects.Except(arrays).ToList();
        string Place(string text) => text[0] != '#' ? text : "#" + At(input.Objects[int.Parse(text.AsSpan(1), CultureInfo.InvariantCulture)]).ToString(CultureInfo.InvariantCulture);
        int At(ObjectProber.Cell cell) => ObjectProber.IsArray(cell.Type) ? others.Count + held.Count + arrays.IndexOf(cell) : others.IndexOf(cell);
        // Of a set or a dictionary Lean knows only what it answers.
        var objects = others.Select(o => ObjectProber.IsKeyed(o.Type) ? $"({ProgramText.Token(0)}, [])" : $"({labels.Text(classes[o.Type])}, [{string.Join(", ", o.Fields.Select(f => $"({labels.Text(fields[f.Key].Token)}, {Value(fields[f.Key].Kind, Place(f.Value))})"))}])").ToList();

        // The object of a readonly field and the one on which the compiler calls the methods of lambdas exist; a delegate the compiler keeps may not be there yet.
        var statics = new List<string>();
        foreach (var kept in held)
        {
            statics.Add($"({labels.Text(kept.Token)}, .ref (some {objects.Count.ToString(CultureInfo.InvariantCulture)}))");
            objects.Add($"({labels.Text(kept.Class)}, [])");
        }

        var parameters = program.Methods.First(m => m.Token == program.Entry).Parameters;
        ProgramKind Declared(ObjectProber.Cell array) => fields.TryGetValue(array.Type[..^2], out var field) ? field.Kind : parameters[bound.Target.Arguments.ToList().FindIndex(a => a.Name == array.Type)];
        var entries = arrays.Select(a => $"({(Declared(a).Shape == ProgramShape.List ? "true" : "false")}, {ProgramText.Kind(Declared(a).Element, labels.Text)}, [{string.Join(", ", a.Fields.Values.Select(v => Value(Declared(a).Element, Place(v))))}])");
        // Array.Empty returns an array that exists before the call as well.
        var empty = program.Statics.Where(s => s.Empty is not null).ToList();
        statics.AddRange(empty.Select((s, i) => $"({labels.Text(s.Token)}, .ref (some {(objects.Count + arrays.Count + i).ToString(CultureInfo.InvariantCulture)}))"));
        entries = entries.Concat(empty.Select(s => $"(false, {ProgramText.Kind(s.Empty!.Value, labels.Text)}, [])"));
        var arguments = input.Arguments.Zip(parameters, (a, k) => Value(k, Place(a)));
        // The texts that occur: those of the objects, those the program and the rule name, and those the rule joins.
        var call = IrCall.Entered(bound.Target.IsScalar
            ? input.Arguments.Select((a, i) => (object?)Prober.ToValue(bound.Target.Parameters[i], a)).ToList()
            : ObjectProber.Heap(input.Objects, input.Arguments, input.Texts));
        IEnumerable<string> texts = !program.HasTexts ? [] : input.Objects.Where(o => o.Type == ProgramStrings.Name).Select(o => input.Texts![o.Fields[ProgramStrings.Content.Name]]).Concat(program.Texts.Values).Concat(program.RuleTexts.Values)
            .Concat(bound.Observed.SelectMany(o => o.Text?.All ?? []).Where(t => t.Left is not null || t.IsNumber).Select(t => call.TryJoin(t, out var joined) ? joined : "").Where(t => t.Length > 0));
        string Answer(int question, int at, BigInteger key, long value) => $"({question}, {at}, {key.ToString(CultureInfo.InvariantCulture)}, {value.ToString(CultureInfo.InvariantCulture)})";
        // A list answers by its entries, and only a question of the rule needs that answer.
        var asks = input.Objects.Where(o => ObjectProber.IsKeyed(o.Type)).SelectMany(o => o.Fields.SelectMany(f => new[] { Answer(0, At(o), Key(f.Key), 1), Answer(1, At(o), Key(f.Key), long.Parse(f.Value, CultureInfo.InvariantCulture)) }))
            .Concat(bound.Observed.Where(o => o.Kind == IrObservationKind.Asked && call.TryAsk(o, out var list, out _) && list.Items is not null).Select(o =>
            {
                call.TryAsk(o, out var list, out var key);
                return Answer(0, At(input.Objects[list.Id]), key, call.Read(IrObservation.Asked(o.Place, o.Key!, IrType.Bool)).IsTrue ? 1 : 0);
            })).Distinct(StringComparer.Ordinal).ToList();
        return $"⟨[{string.Join(", ", arguments)}],\n    [{string.Join(",\n      ", objects)}], [{string.Join(", ", statics)}], [{string.Join(", ", entries)}],\n    {ProgramText.Texts(texts.Select(t => KeyValuePair.Create(IrText.Number(t), t)))}, [{string.Join(", ", asks)}]⟩";
    }

    private static BigInteger Key(string text) => BigInteger.Parse(text, CultureInfo.InvariantCulture);

    private static string Value(ProgramKind kind, string text) => kind.Shape switch
    {
        ProgramShape.Bool => text == "true" ? ".num (.i32 1)" : ".num (.i32 0)",
        ProgramShape.Single => $".single {Prober.ToValue(IrType.Single, text).Number.ToString(CultureInfo.InvariantCulture)}",
        ProgramShape.Double => $".double {Prober.ToValue(IrType.Double, text).Number.ToString(CultureInfo.InvariantCulture)}",
        ProgramShape.BigInteger => $".big ({text})",
        ProgramShape.Decimal => $".big ({Prober.ToValue(IrType.Decimal, text).Number.ToString(CultureInfo.InvariantCulture)})",
        _ when kind.IsInteger => $".num (.{(kind.IsWide ? "i64" : "i32")} ({text}))",
        _ => text[0] == '#' ? $".ref (some {text[1..]})" : ".ref none",
    };
}
