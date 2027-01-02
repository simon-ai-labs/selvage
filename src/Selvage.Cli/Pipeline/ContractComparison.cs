namespace Selvage.Cli.Pipeline;

/// <summary>
/// Says how a changed contract relates to the approved one. An input and a result that only one of them admits show that it became
/// weaker; that it is at least as strong is proven by Lean for every method body (<c>Selvage.Program.Refines</c>). The answer only
/// completes the message about the change: the contract stays unapproved whatever it is.
/// </summary>
public static class ContractComparison
{
    public const string Undecided = "Whether it is stronger or weaker is not decided";
    private const string Space = "SelvageComparison";

    /// <summary>More observations than this give too many combinations of missing places.</summary>
    private const int MaxObservations = 6;

    /// <summary>The recorded contract. Null if the text does not have the recorded digest, so that a damaged record says nothing.</summary>
    public static IrRule? Recorded(JsonElement? contract, string digest)
    {
        try
        {
            return contract is { } recorded && JsonObject.Create(recorded) is { } read && Rule(read) is { } rule && ApprovedContracts.Digest(rule) == digest ? rule : null;
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException or OverflowException or KeyNotFoundException or JsonException)
        {
            return null;
        }
    }

    /// <summary>What the record needs, but a damaged one may lack.</summary>
    private static JsonNode Required(this JsonNode? node) => node ?? throw new FormatException("The recorded contract is not complete.");

    private static IrRule Rule(JsonObject o)
    {
        var target = o["target"].Required().AsObject();
        var signature = target["signature"].Required().GetValue<string>();
        var kinds = target["parameters"].Required().AsArray().Select(p => p.Required().GetValue<string>());
        var slots = kinds.Zip(Prober.TypeNames(signature), Slot).ToList();
        var assembled = new IrTarget(target["assembly"].Required().GetValue<string>(), target["type"].Required().GetValue<string>(), target["method"].Required().GetValue<string>(),
            target["instance"]?.GetValue<bool>() ?? false, slots, Slot(target["returns"].Required().GetValue<string>(), signature[..signature.IndexOf(' ', StringComparison.Ordinal)]));
        var observed = o["observe"]?.AsArray().Select(Required).Select(Observation).ToList();
        return new IrRule("APPROVED", assembled, o["requires"] is { } requires ? Expr(requires, observed) : null, Expr(o["ensures"].Required(), observed), observed,
            o["throws"]?.AsArray().Select(Required).Select(t => new IrThrow(t["exception"].Required().GetValue<string>(), Expr(t["when"].Required(), observed))).ToList(),
            o["storage"]?.AsArray().Select(Required).Select(t => new IrStorage(t["owner"].Required().GetValue<string>(), t["fields"].Required().AsObject().ToDictionary(f => f.Key, f => f.Value.Required().GetValue<string>(), StringComparer.Ordinal))).ToList());
    }

    private const string ListKind = "List<";

    private static IrSlot Slot(string kind, string name)
    {
        if (kind.EndsWith("[]", StringComparison.Ordinal))
        {
            return IrSlot.Array(Slot(kind[..^2], name[..^2]));
        }

        if (kind.StartsWith(ListKind, StringComparison.Ordinal))
        {
            var entry = name.IndexOf('<', StringComparison.Ordinal) + 1;
            return IrSlot.List(Slot(kind[ListKind.Length..^1], name[entry..^1]), name[..entry]);
        }

        return kind switch
        {
            "Void" => IrSlot.Void,
            "Ref" => IrSlot.Class(name),
            _ => IrNumbers.Parse("System." + kind) is { } number ? IrSlot.Of(number, name) : IrSlot.Of(Enum.Parse<IrType>(kind), name),
        };
    }

    private static IrField Field(JsonNode? field)
        => field.Required().GetValue<string>().Split("::", 2) is [var type, var name] ? new IrField(type, name) : throw new FormatException("A recorded field does not name its type.");

    private static IrObservation Observation(JsonNode o)
    {
        var places = o["p"].Required().AsArray().Select(Required).Select(p => new IrPlace(p["root"].Required().GetValueKind() == JsonValueKind.String ? IrPlace.ResultRoot : p["root"].Required().GetValue<int>(),
            p["fields"].Required().AsArray().Select(Field).ToList(), p["old"].Required().GetValue<bool>())).ToList();
        IrJoined Text(JsonNode? text) => text is JsonObject number ? IrJoined.Decimal(places[number["decimal"].Required().GetValue<int>()])
            : text is JsonArray parts ? IrJoined.Join(Text(parts[0]), Text(parts[1]))
            : text?.GetValueKind() == JsonValueKind.Number ? IrJoined.At(places[text.GetValue<int>()]) : IrJoined.Of(text?.GetValue<string>());
        IrObservation Items()
        {
            var entries = o["observe"].Required().AsArray().Select(Required).Select(Observation).ToList();
            return IrObservation.Items(places[0], places[1], entries, Expr(o["equal"].Required(), entries), o["anyOrder"]?.GetValue<bool>() ?? false, places.ElementAtOrDefault(2), o["t"].Required().GetValue<string>() == nameof(IrType.Int32));
        }

        var kind = o["o"].Required().GetValue<string>();
        return kind switch
        {
            "joined" => IrObservation.Joined(Text(o["joined"]), o["t"].Required().GetValue<string>() == nameof(IrType.Int32)),
            "value" => IrObservation.Value(places[0], places[0].Fields is [.., var last] && last.Equals(IrText.Field) ? IrType.BigInteger : Enum.Parse<IrType>(o["t"].Required().GetValue<string>())),
            "isnull" => IrObservation.IsNull(places[0]),
            "asked" => IrObservation.Asked(places[0], o["key"] is not { } key ? IrKey.At(places[1], o["text"].Required().GetValue<bool>())
                : Expr(key, null) is { Text: { } text } ? IrKey.Of(text) : IrKey.Of(long.Parse(Expr(key, null).Value!, CultureInfo.InvariantCulture)), Enum.Parse<IrType>(o["t"].Required().GetValue<string>())),
            "items" => Items(),
            "entry" => IrObservation.Entry(places[0], places[1], o["below"].Required().AsArray().Select(Field).ToList(), o["null"].Required().GetValue<bool>() ? null : Enum.Parse<IrType>(o["t"].Required().GetValue<string>())),
            "same" => IrObservation.Same(places[0], places[1]),
            _ => throw new FormatException($"Unknown observation '{kind}' in the recorded contract."),
        };
    }

    /// <param name="observed">What the arguments stand for. The record calls the number of a text an Int64 (<see cref="IrJsonWriter"/>).</param>
    private static IrExpr Expr(JsonNode e, List<IrObservation>? observed)
    {
        var type = Enum.Parse<IrType>(e["t"].Required().GetValue<string>());
        var children = e["a"]?.AsArray().Select(Required).Select(c => Expr(c, observed)).ToList() ?? [];
        IrOp Op() => Enum.Parse<IrOp>(e["op"].Required().GetValue<string>(), ignoreCase: true);
        var isChecked = e["checked"]?.GetValue<bool>() ?? false;
        IrExpr Param(int index) => IrExpr.Param(index, observed is not null && observed[index].IsTextNumber ? IrType.BigInteger : type);
        IrExpr Binary((IrExpr Left, IrExpr Right) sides) => IrExpr.Binary(Op(), type, isChecked, sides.Left, sides.Right);
        IrExpr Cond((IrExpr First, IrExpr Second) values) => IrExpr.Cond(values.First.Type, children[0], values.First, values.Second);
        var kind = Enum.Parse<IrKind>(e["k"].Required().GetValue<string>(), ignoreCase: true);
        return kind switch
        {
            IrKind.Const => e["text"] is { } text ? IrExpr.Literal(text.GetValue<string>()) : IrExpr.Const(type, e["v"].Required().GetValue<string>()),
            IrKind.Param => Param(e["i"].Required().GetValue<int>()),
            IrKind.Result => IrExpr.Result(type),
            IrKind.Unary => IrExpr.Unary(Op(), type, isChecked, children[0]),
            IrKind.Binary => Binary(AsTexts(children[0], children[1])),
            IrKind.Cond => Cond(AsTexts(children[1], children[2])),
            IrKind.WidenUn => IrExpr.WidenUn(children[0]),
            IrKind.WidenBig => IrExpr.WidenBig(children[0]),
            IrKind.WidenDec => IrExpr.WidenDec(children[0]),
            IrKind.Widen => IrExpr.Widen(children[0]),
            _ => throw new FormatException($"Unknown expression '{kind}' in the recorded contract."),
        };
    }

    /// <summary>Both expressions, as the numbers of texts if one of them is: then the other is one too, or the 0 of a text that is null.</summary>
    private static (IrExpr One, IrExpr Other) AsTexts(IrExpr one, IrExpr other)
    {
        static IrExpr Text(IrExpr e) => Map(e, n => n is { Kind: IrKind.Const, Type: IrType.Int64 } ? IrExpr.Const(IrType.BigInteger, n.Value!) : n);
        return one.Type == other.Type || (one.Type != IrType.BigInteger && other.Type != IrType.BigInteger) ? (one, other) : (Text(one), Text(other));
    }

    private static IrExpr Map(IrExpr e, Func<IrExpr, IrExpr> leaf)
    {
        var c = e.Children.Select(x => Map(x, leaf)).ToList();
        return e.Kind switch
        {
            IrKind.Unary => IrExpr.Unary(e.Op, e.Type, e.Checked, c[0]),
            IrKind.Binary => IrExpr.Binary(e.Op, e.Type, e.Checked, c[0], c[1]),
            IrKind.Cond => IrExpr.Cond(e.Type, c[0], c[1], c[2]),
            IrKind.Widen => IrExpr.Widen(c[0]),
            IrKind.WidenUn => IrExpr.WidenUn(c[0]),
            IrKind.WidenBig => IrExpr.WidenBig(c[0]),
            IrKind.WidenDec => IrExpr.WidenDec(c[0]),
            _ => leaf(e),
        };
    }

    /// <summary>Both rules with one common list of observations. Null if they are not about the same types.</summary>
    public static (IrRule Old, IrRule New)? Aligned(IrRule old, IrRule current)
    {
        static string Types(IrTarget t) => t.IsInstance + string.Join(",", t.Declared.Append(t.Result).Select(s => s.Kind + " " + s.Name));
        if (Types(old.Target) != Types(current.Target))
        {
            return null;
        }

        var common = old.Observed.Union(current.Observed).ToList();
        IrRule With(IrRule rule)
        {
            IrExpr Moved(IrExpr e) => Map(e, n => n.Kind == IrKind.Param ? IrExpr.Param(common.IndexOf(rule.Observed[n.Index]), n.Type) : n);
            return new IrRule(rule.Id, rule.Target, rule.Requires is null ? null : Moved(rule.Requires), Moved(rule.Ensures), common);
        }

        return (With(old), With(current));
    }

    /// <summary>An input, or an input with a result, that shows the new contract to be weaker. Objects are taken as different and not null.</summary>
    public static string? Weaker(IrRule old, IrRule current, IReadOnlyList<string> names)
    {
        var observed = old.Observed;
        IrType? result = old.Target.Result.Scalar;
        IrExpr Closed(IrExpr e) => Map(e, n => n.Kind == IrKind.Result ? IrExpr.Param(observed.Count, n.Type) : n);
        var clauses = new[] { old.Requires ?? IrExpr.Bool(true), current.Requires ?? IrExpr.Bool(true), current.Ensures, old.Ensures }.Select(Closed).ToList();
        var types = observed.Select(o => o.Type).Concat(result is { } r ? [r] : Array.Empty<IrType>()).ToList();
        // A parameter and the result have the range of their own type, a field that of the type it is read in.
        IrSlot Slot(IrObservation o) => o.Kind != IrObservationKind.Value || o.Place.Fields.Count > 0 ? IrSlot.Of(o.Type)
            : o.Place.Root == IrPlace.ResultRoot ? old.Target.Result : old.Target.Arguments[o.Place.Root];
        var slots = observed.Select(Slot).Concat(result is null ? [] : new[] { old.Target.Result }).ToList();
        var all = clauses.Aggregate((a, b) => IrExpr.Binary(IrOp.And, IrType.Bool, false, a, b));
        var rule = new IrRule("COMPARED", new IrTarget("", "", "", false, slots, IrSlot.Of(IrType.Bool)), null, all);
        var objects = observed.Any(o => o.Kind != IrObservationKind.Value) ? " All objects the rule names exist and are different ones." : "";
        string? promised = null;
        foreach (var candidate in Prober.Candidates(rule, [], limit: 20_000).Where(c => observed.Select((o, i) => o.Kind == IrObservationKind.Value || (o.Kind != IrObservationKind.Entry && c[i] == "false")).All(x => x)))
        {
            var values = candidate.Select((v, i) => Prober.ToValue(types[i], v)).ToList();
            bool Holds(int clause) => IrEvaluator.Evaluate(clauses[clause], values, null).IsTrue;
            string Shown(bool before) => string.Join(", ", observed.Select((o, i) => (o, i)).Where(o => o.o.Kind == IrObservationKind.Value && IsBefore(o.o) == before)
                .Select(o => $"{ObjectProber.Display(o.o.Place, names)}{(before ? "" : " afterwards")} = {candidate[o.i]}").Concat(!before && result is not null ? [$"result = {candidate[^1]}"] : []));
            if (!Holds(0))
            {
                continue;
            }

            if (!Holds(1))
            {
                return $"It is weaker: the approved contract admits the input ({Shown(true)}), the new one does not.{objects}";
            }

            if (promised is null && Holds(2) && !Holds(3))
            {
                promised = $"It is weaker: for the input ({Shown(true)}) it admits {(Shown(false) is { Length: > 0 } outcome ? outcome : "a behaviour")}, which the approved contract does not.{objects}";
            }
        }

        return promised;
    }

    private static HashSet<string> Layouts(IrRule rule)
        => rule.Storage.Select(t => t.Owner + "|" + string.Join("|", t.Fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + " " + f.Value))).ToHashSet(StringComparer.Ordinal);

    private static bool IsBefore(IrObservation o) => o.Places.All(p => p is { Old: true, Root: not IrPlace.ResultRoot });

    /// <summary>The theorem that <paramref name="stronger"/> refines <paramref name="weaker"/>. Names of classes and fields do not matter for it; they are numbered.</summary>
    public static string Theorem(IrRule stronger, IrRule weaker)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        string Number(string name) => (numbers.TryGetValue(name, out var n) ? n : numbers[name] = numbers.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string Contract(IrRule rule, string name) => LeanEmitter.ProgramContract(rule, c => Number("class " + c), f => Number(f.ToString())).Replace("def contract ", $"def {name} ", StringComparison.Ordinal);
        return new StringBuilder("-- Generated by Selvage. Do not edit and do not check in.\nimport Selvage.Program\n\nnamespace ").Append(Space).Append("\n\n")
            .Append(Contract(stronger, "stronger")).Append('\n').Append(Contract(weaker, "weaker")).Append("\ntheorem refines : Selvage.Program.Refines stronger weaker := by\n  sel_refines\nend ").Append(Space)
            .Append("\n\n").Append(LeanRunner.Asking(Refines, Statement)).ToString();
    }

    private const string Refines = Space + ".refines";
    private const string Statement = $"Selvage.Program.Refines {Space}.stronger {Space}.weaker";

    /// <summary>One sentence for the message about a changed contract.</summary>
    /// <param name="approval">The entry of the approval.</param>
    /// <param name="lean">Runs Lean, or null where it is not available.</param>
    public static async Task<string> VerdictAsync(RequiredRule approval, IrRule current, IReadOnlyList<string> names, LeanRunner? lean, string proofRoot, string workDirectory, IReadOnlyList<string> allowedAxioms, CancellationToken ct)
    {
        if (approval.Contract is not { } contract)
        {
            return Undecided + ": the approval does not record the contract itself; the next 'selvage approve' does.";
        }

        if (Recorded(contract, approval.ContractSha256 ?? "") is not { } approved)
        {
            return Undecided + ": the contract in the approval cannot be read. It was changed by hand, or another version of Selvage wrote it.";
        }

        if (Aligned(approved, current) is not { } aligned)
        {
            return Undecided + ": the types of the method changed as well.";
        }

        // The expressions can be the same while a field was added to a class they compare: then they say something else.
        if (!Layouts(approved).SetEquals(Layouts(current)))
        {
            return Undecided + ": the classes it compares, or their stored fields, changed.";
        }

        var (old, now) = aligned;

        // Neither the search nor the theorem looks into the entries.
        if (old.Observed.Any(o => o.Kind == IrObservationKind.Items))
        {
            return Undecided + ": it compares the entries of arrays or lists.";
        }

        if (approved.Throws.Count + current.Throws.Count > 0)
        {
            return Undecided + ": it names exceptions.";
        }

        if (Weaker(old, now, names) is { } weaker)
        {
            return weaker;
        }

        // The tactic refuses these types (symbolicType in Refines.lean).
        if (old.Observed.Select(o => (IrType?)o.Type).Append(old.Target.Result.Scalar).Any(t => t is IrType.Single or IrType.Double))
        {
            return Undecided + ": Lean does not compare contracts about float or double.";
        }

        if (lean is null || old.Observed.Count > MaxObservations)
        {
            return Undecided + (lean is null ? ": Lean is not available." : ".");
        }

        var directory = Directory.CreateDirectory(workDirectory).FullName;
        async Task<bool> ProvenAsync(IrRule stronger, IrRule than)
        {
            var file = Path.Combine(directory, JobFile.Comparison);
            await File.WriteAllTextAsync(file, Theorem(stronger, than), ct).ConfigureAwait(false);
            try
            {
                return (await lean.ProvenAsync(proofRoot, file, [(Refines, Statement)], allowedAxioms, ct).ConfigureAwait(false))[0];
            }
            finally
            {
                File.Delete(file);
            }
        }

        return !await ProvenAsync(now, old).ConfigureAwait(false) ? Undecided + "."
            : await ProvenAsync(old, now).ConfigureAwait(false) ? "It is equivalent: Lean proved that each of the two implies the other."
            : "It is at least as strong: Lean proved that every method that satisfies it also satisfies the approved one.";
    }
}
