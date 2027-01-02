namespace Selvage.Tests;

/// <summary>What is said about a changed contract without the prover: the record of the approved one, the shown weakening, and everything that stays undecided.</summary>
[TestClass]
public sealed class ContractComparisonTests
{
    private const IrType Long = IrType.Int64;
    private static readonly string[] Names = ["n"];
    private static readonly IrTarget Target = new("A", "N.T", "M", [Long], Long);

    private static IrExpr Compare(IrOp op, IrExpr left, long right) => IrExpr.Binary(op, IrType.Bool, false, left, IrExpr.Int64(right));
    private static IrExpr N => IrExpr.Param(0, Long);
    private static IrExpr Result => IrExpr.Result(Long);
    private static IrRule Rule(long above, IrExpr ensures) => new("R", Target, Compare(IrOp.Gt, N, above), ensures);

    private static IrRule Counter(IrExpr ensures, params IrObservation[] observations)
        => new("R", new IrTarget("A", "N.Counter", "Add", true, [IrSlot.Of(Long)], IrSlot.Void), null, ensures, observations);

    private static IrObservation Total(bool old) => IrObservation.Value(new IrPlace(0, [new IrField("N.Counter", "_total")], old), Long);

    /// <summary>The entry that <c>selvage approve</c> writes for the rule.</summary>
    internal static RequiredRule Approval(IrRule rule) => new() { Contract = JsonElement.Parse(ApprovedContracts.Text(rule)), ContractSha256 = ApprovedContracts.Digest(rule) };

    private static Task<string> Verdict(IrRule approved, IrRule current) => Verdict(Approval(approved), current);

    private static Task<string> Verdict(RequiredRule approval, IrRule current) => ContractComparison.VerdictAsync(approval, current, Names, null, "", "", [], CancellationToken.None);

    [TestMethod]
    public void RecordedContractIsReadBackWithEveryKindOfExpression()
    {
        var sum = IrExpr.Binary(IrOp.Add, Long, true, N, IrExpr.Unary(IrOp.Neg, Long, true, IrExpr.Widen(IrExpr.Int32(-3))));
        var scalar = Rule(5, IrExpr.Cond(IrType.Bool, IrExpr.Unary(IrOp.Not, IrType.Bool, false, IrExpr.Bool(false)), IrExpr.Binary(IrOp.Eq, IrType.Bool, false, Result, sum), IrExpr.Bool(true)));
        var next = new IrPlace(0, [new IrField("N.Counter", "_next")], false);
        var objects = Counter(Compare(IrOp.Ge, N, 0), Total(false), IrObservation.IsNull(next), IrObservation.Same(next, new IrPlace(IrPlace.ResultRoot, [], false)));
        var link = new IrRule("R", new IrTarget("A", "N.T", "Link", false, [IrSlot.Class("N.Node")], IrSlot.Class("N.Node")), null, IrExpr.Bool(true), []);
        // issue 574: the number of a text is an Int64 in the record, also the 0 of one that is null, and a BigInteger in the rule.
        var nothing = IrExpr.Const(IrType.BigInteger, "0");
        var chosen = IrExpr.Cond(IrType.BigInteger, IrExpr.Param(0, IrType.Bool), nothing, IrExpr.Param(1, IrType.BigInteger));
        var text = new IrPlace(0, [], true);
        var texts = new IrRule("R", new IrTarget("A", "N.T", "M", false, [IrSlot.Class("System.String")], IrSlot.Of(IrType.Bool)), null,
            IrExpr.Binary(IrOp.And, IrType.Bool, false, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, chosen, IrExpr.Literal("-7")), IrExpr.Binary(IrOp.Ne, IrType.Bool, false, nothing, chosen)),
            [IrObservation.IsNull(text), IrObservation.Value(text.Then(IrText.Field), IrType.BigInteger)]);
        Assert.DoesNotContain("BigInteger", ApprovedContracts.Text(texts));
        static string Shape(IrExpr e) => $"{e.Kind} {e.Type} {e.Value} {e.Text} ({string.Join(", ", e.Children.Select(Shape))})";
        foreach (var rule in new[] { scalar, objects, link, texts, Arrays(IrExpr.Param(0, IrType.Bool)) })
        {
            var written = ApprovedContracts.Text(rule);
            var read = ContractComparison.Recorded(JsonElement.Parse(written), ApprovedContracts.Digest(rule));
            Assert.AreEqual(written, ApprovedContracts.Text(read!));
            CollectionAssert.AreEqual(rule.Observed.ToArray(), read!.Observed.ToArray());
            Assert.AreEqual(Shape(rule.Ensures), Shape(read.Ensures));
        }
    }

    [TestMethod]
    [DataRow("null", DisplayName = "absent")]
    [DataRow("[]", DisplayName = "not an object")]
    [DataRow("""{"target":{"signature":"System.Int64 N.T::M()","parameters":[],"assembly":"A","type":"N.T","method":"M","returns":"Int128"}}""", DisplayName = "unknown type")]
    public void UnusableRecordSaysNothing(string json) => Assert.IsNull(ContractComparison.Recorded(JsonElement.Parse(json), "ab"));

    /// <summary>The record is a file of the user. Whatever part of it is missing or of another kind, it never ends in an exception.</summary>
    [TestMethod]
    public void RecordDamagedInAnyPlaceSaysNothingOrTheSame()
    {
        var text = IrSlot.Class("System.String");
        var joined = new IrRule("R", new IrTarget("A", "N.T", "M", false, [text], IrSlot.Of(IrType.Bool)), IrExpr.Bool(true), IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.BigInteger), IrExpr.Literal("x")),
            [IrObservation.Joined(IrJoined.Join(IrJoined.At(new IrPlace(0, [], true)), IrJoined.Of("\"x\"")), false), IrObservation.IsNull(new IrPlace(0, [new IrField("N.T", "_f")], false))],
            [new IrThrow("System.OverflowException", Compare(IrOp.Lt, N, 0))]);
        var refused = 0;
        foreach (var rule in new[] { joined, Rule(5, Compare(IrOp.Gt, Result, 5)), Arrays(IrExpr.Param(0, IrType.Bool)), Lists(true, new IrStorage("N.Line", new Dictionary<string, string> { ["_a"] = "System.Int32" })) })
        {
            var written = ApprovedContracts.Text(rule);
            var digest = ApprovedContracts.Digest(rule);
            for (var place = 0; ; place++)
            {
                var (damaged, found) = (0, false);
                for (; damaged < Damages.Length; damaged++)
                {
                    var record = JsonNode.Parse(written)!;
                    var rest = place;
                    found = Damage(record, ref rest, Damages[damaged]);
                    if (!found)
                    {
                        break;
                    }

                    var read = ContractComparison.Recorded(JsonElement.Parse(record.ToJsonString()), digest);
                    refused += read is null ? 1 : 0;
                    Assert.AreEqual(written, read is null ? written : ApprovedContracts.Text(read));
                }

                if (!found)
                {
                    Assert.AreNotEqual(0, place);
                    break;
                }
            }
        }

        Assert.AreNotEqual(0, refused);
    }

    /// <summary>What is put in the place of a part; null takes the part away.</summary>
    private static readonly string?[] Damages = [null, "null", "7", "-1", "\"x\"", "\"\"", "true", "[]", "{}"];

    /// <summary>Damages the part with this number, counted in the order of the text. False if there is no such part.</summary>
    private static bool Damage(JsonNode node, ref int number, string? by)
    {
        var children = node switch
        {
            JsonObject o => o.Select(c => (Key: (object)c.Key, c.Value)).ToList(),
            JsonArray a => a.Select((c, i) => (Key: (object)i, Value: c)).ToList(),
            _ => [],
        };
        foreach (var (key, value) in children)
        {
            if (number-- == 0)
            {
                switch (node, by)
                {
                    case (JsonObject o, null): o.Remove((string)key); break;
                    case (JsonArray a, null): a.RemoveAt((int)key); break;
                    case (JsonObject o, _): o[(string)key] = JsonNode.Parse(by); break;
                    case (JsonArray a, _): a[(int)key] = JsonNode.Parse(by); break;
                }

                return true;
            }

            if (value is not null && Damage(value, ref number, by))
            {
                return true;
            }
        }

        return false;
    }

    [TestMethod]
    public void RecordThatDoesNotFitItsDigestSaysNothing()
        => Assert.IsNull(ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(Rule(5, IrExpr.Bool(true)))), ApprovedContracts.Digest(Rule(6, IrExpr.Bool(true)))));

    [TestMethod]
    public async Task NarrowedPreconditionIsShownWithAnInputOnlyTheApprovedOneAdmits()
    {
        var ensures = Compare(IrOp.Ge, Result, 0);
        Assert.AreEqual("It is weaker: the approved contract admits the input (n = 6), the new one does not.", await Verdict(Rule(5, ensures), Rule(6, ensures)));
        StringAssert.StartsWith(await Verdict(Rule(6, ensures), Rule(5, ensures)), ContractComparison.Undecided);
    }

    [TestMethod]
    public async Task WeakenedPostconditionIsShownWithAResult()
    {
        var verdict = await Verdict(Rule(5, Compare(IrOp.Gt, Result, 0)), Rule(5, Compare(IrOp.Ge, Result, 0)));
        StringAssert.StartsWith(verdict, "It is weaker: for the input (n = ");
        StringAssert.Contains(verdict, "it admits result = 0, which the approved contract does not.");
        StringAssert.StartsWith(await Verdict(Rule(5, Compare(IrOp.Ge, Result, 0)), Rule(5, Compare(IrOp.Gt, Result, 0))), ContractComparison.Undecided);
    }

    [TestMethod]
    public async Task ObservationsAreMatchedByWhatTheyRead()
    {
        // The new rule reads the same two places in another order and one of them no longer.
        var grows = Counter(IrExpr.Binary(IrOp.Ge, IrType.Bool, false, IrExpr.Param(0, Long), IrExpr.Param(1, Long)), Total(false), Total(true));
        var turned = Counter(IrExpr.Binary(IrOp.Le, IrType.Bool, false, IrExpr.Param(0, Long), IrExpr.Param(1, Long)), Total(true), Total(false));
        var positive = Counter(Compare(IrOp.Ge, IrExpr.Param(0, Long), 0), Total(false));
        StringAssert.StartsWith(await Verdict(grows, turned), ContractComparison.Undecided);
        var weaker = await ContractComparison.VerdictAsync(Approval(grows), positive, ["this", "amount"], null, "", "", [], CancellationToken.None);
        StringAssert.Contains(weaker, "this._total afterwards = ");
        var aligned = ContractComparison.Aligned(grows, positive)!.Value;
        CollectionAssert.AreEqual(aligned.Old.Observed.ToList(), aligned.New.Observed.ToList());
    }

    [TestMethod]
    public async Task WithoutRecordOrWithOtherTypesNothingIsClaimed()
    {
        StringAssert.Contains(await Verdict(new RequiredRule { ContractSha256 = "ab" }, Rule(5, IrExpr.Bool(true))), "does not record the contract");
        var other = new IrRule("R", new IrTarget("A", "N.T", "M", [IrType.Int32], Long), null, IrExpr.Bool(true));
        StringAssert.Contains(await Verdict(Rule(5, IrExpr.Bool(true)), other), "types of the method changed");
    }

    [TestMethod]
    public void RecordOfListsInAnyOrderWithStoredFieldsIsReadBack()
    {
        foreach (var anyOrder in new[] { false, true })
        {
            var rule = Lists(anyOrder, new IrStorage("N.Line", new Dictionary<string, string> { ["_a"] = "System.Int32", ["_b"] = "System.Int64" }), new IrStorage("N.Empty", new Dictionary<string, string>()));
            var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule));
            Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read!));
            Assert.IsTrue(read!.Target.Declared[0].IsList);
            Assert.AreEqual(anyOrder, read.Observed[0].AnyOrder);
        }
    }

    [TestMethod]
    public void RecordOfAListBehindAnInterfaceKeepsTheInterface() // issue 117
    {
        foreach (var type in IrSlot.Lists)
        {
            var slot = IrSlot.List(IrSlot.Of(IrType.Int32), type);
            var rule = new IrRule("R", new IrTarget("A", "N.T", "M", false, [slot], IrSlot.Of(IrType.Bool)), null, IrExpr.Bool(true), []);
            var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule));
            Assert.AreEqual(type + "System.Int32>", read!.Target.Declared[0].Name);
            Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read));

            // issue 570: the same list as the result, with a condition for its entries.
            var result = new IrPlace(IrPlace.ResultRoot, [], false);
            var every = IrObservation.Items(result, result, [IrObservation.Value(new IrPlace(0, [], false), IrType.Int32)], IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(0)));
            rule = new IrRule("R", new IrTarget("A", "N.T", "M", false, [IrSlot.Of(IrType.Int32)], slot), null, IrExpr.Param(0, IrType.Bool), [every]);
            read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule));
            Assert.AreEqual(type + "System.Int32>", read!.Target.Result.Name);
            CollectionAssert.AreEqual(rule.Observed.ToList(), read.Observed.ToList());
            Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read));
        }
    }

    [TestMethod]
    public async Task RecordOfQuestionsForAKeyIsReadBackAndComparedByLean() // issue 117
    {
        IrPlace Argument(int index) => new(index, [], true);
        IrSlot[] slots = [IrSlot.Class("System.Collections.Generic.Dictionary`2<System.String,System.Int32>"), IrSlot.Class("System.String"), IrSlot.Of(IrType.Int32)];
        IrRule Asks(params IrObservation[] observed) => new("R", new IrTarget("A", "N.T", "M", false, slots, IrSlot.Of(IrType.Bool)), null, IrExpr.Param(0, IrType.Bool), observed);
        var key = IrObservation.Asked(Argument(0), IrKey.At(Argument(1), true), IrType.Bool);
        var rule = Asks(key, IrObservation.Asked(Argument(0), IrKey.Of("\"x\""), IrType.Int32), IrObservation.Asked(Argument(0), IrKey.Of(-3), IrType.Bool));
        var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule))!;
        Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read));
        CollectionAssert.AreEqual(rule.Observed.ToList(), read.Observed.ToList());
        CollectionAssert.AreEqual(slots.Select(s => s.Name).ToList(), read.Target.Declared.Select(s => s.Name).ToList(), "A dictionary names two types.");
        var other = Asks(IrObservation.Asked(Argument(0), IrKey.Of("y"), IrType.Bool));
        Assert.AreNotEqual(ApprovedContracts.Digest(Asks(key)), ApprovedContracts.Digest(other));
        Assert.AreEqual(ContractComparison.Undecided + ": Lean is not available.", await Verdict(Asks(key), other));
        StringAssert.Contains(ContractComparison.Theorem(rule, rule), ".asked ⟨.arg 0, [], true⟩ (.place ⟨.arg 1, [], true⟩) Selvage.Ty.bool");
        StringAssert.Contains(ContractComparison.Theorem(rule, rule), "(.literal (-3)) Selvage.Ty.bool");
    }

    [TestMethod]
    public async Task RecordOfAnEntryAtAComputedPositionIsReadBackAndComparedByLean() // issue 580
    {
        IrPlace Argument(int index, bool old = true) => new(index, [], old);
        IrSlot[] slots = [IrSlot.Array(IrSlot.Class("N.Line")), IrSlot.Of(IrType.Int32)];
        IrRule Reads(params IrObservation[] observed) => new("R", new IrTarget("A", "N.T", "M", false, slots, IrSlot.Of(IrType.Int32)), null,
            IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, observed[0].Type), IrExpr.Param(0, observed[0].Type)), observed);
        var (units, result) = (new IrField("N.Line", "Units"), new IrPlace(IrPlace.ResultRoot, [], false));
        var rule = Reads(IrObservation.Entry(Argument(0, false), result, [units], IrType.Int32), IrObservation.Entry(Argument(0), Argument(1), [], null));
        var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule))!;
        Assert.AreEqual(ApprovedContracts.Text(rule), ApprovedContracts.Text(read));
        CollectionAssert.AreEqual(rule.Observed.ToList(), read.Observed.ToList());
        var theorem = ContractComparison.Theorem(rule, rule);
        StringAssert.Contains(theorem, ".entry ⟨.arg 0, [], false⟩ ⟨.result, [], false⟩ [2] (some Selvage.Ty.int32)");
        StringAssert.Contains(theorem, ".entry ⟨.arg 0, [], true⟩ ⟨.arg 1, [], true⟩ [] none");

        // The position can be the same as another one, so an input with independent values shows nothing.
        var there = Reads(IrObservation.Entry(Argument(0), Argument(1), [], null));
        var never = new IrRule("R", there.Target, null, IrExpr.Bool(true), there.Observed);
        var always = new IrRule("R", there.Target, null, IrExpr.Param(0, IrType.Bool), there.Observed);
        Assert.AreEqual(ContractComparison.Undecided + ": Lean is not available.", await Verdict(always, never));
    }

    [TestMethod]
    public async Task RecordOfJoinedTextsIsReadBackAndAnotherWayToJoinThemIsNotCalledWeaker()
    {
        IrPlace Argument(int index) => new(index, [], true);
        var text = IrSlot.Class("System.String");
        IrRule Joins(IrJoined joined) => new("R", new IrTarget("A", "N.T", "M", false, [text, text], IrSlot.Of(IrType.Bool)), null,
            IrExpr.Binary(IrOp.And, IrType.Bool, false, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.BigInteger), IrExpr.Const(IrType.BigInteger, IrText.Number("x").ToString(CultureInfo.InvariantCulture))), IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.BigInteger), IrExpr.Literal("x"))),
            [IrObservation.Joined(joined, false), IrObservation.Joined(joined, true)]);
        var (a, b, literals) = (IrJoined.At(Argument(0)), IrJoined.At(Argument(1)), IrJoined.Join(IrJoined.Of(null), IrJoined.Of("\"x\"")));
        var left = Joins(IrJoined.Join(IrJoined.Join(a, literals), b));
        var read = ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(left)), ApprovedContracts.Digest(left))!;
        Assert.AreEqual(ApprovedContracts.Text(left), ApprovedContracts.Text(read));
        CollectionAssert.AreEqual(left.Observed.ToList(), read.Observed.ToList());
        var right = Joins(IrJoined.Join(a, IrJoined.Join(literals, b)));
        Assert.AreNotEqual(ApprovedContracts.Digest(left), ApprovedContracts.Digest(right));
        Assert.AreEqual(ContractComparison.Undecided + ": Lean is not available.", await Verdict(left, right));
        StringAssert.Contains(ContractComparison.Theorem(left, right), ".joined (.join (.join (.place ⟨.arg 0, [], true⟩)");
    }

    [TestMethod]
    public async Task ChangedStoredFieldsAreNotCalledEquivalent()
    {
        IrRule Stored(params string[] fields) => new("R", Target, null, IrExpr.Bool(true), null, storage: [new IrStorage("N.Line", fields.ToDictionary(f => f, _ => "System.Int32"))]);
        Assert.AreNotEqual(ApprovedContracts.Digest(Stored("_a")), ApprovedContracts.Digest(Stored("_a", "_b")));
        Assert.AreEqual(ContractComparison.Undecided + ": the classes it compares, or their stored fields, changed.", await Verdict(Stored("_a"), Stored("_a", "_b")));
        Assert.AreEqual(ContractComparison.Undecided + ": Lean is not available.", await Verdict(Stored("_a", "_b"), Stored("_b", "_a")));
    }

    // issue 474
    [TestMethod]
    [DataRow(IrType.Single, "It is weaker: for the input (a = ")]
    [DataRow(IrType.Double, "It is weaker: for the input (a = ")]
    [DataRow(IrType.Decimal, "It is weaker: for the input (a = ", DisplayName = "Neighbour: decimal")]
    public async Task AWeakerContractAboutFloatingPointIsShownWithAnInput(IrType type, string expected)
    {
        var (exact, weaker) = Cheaper(type);
        var verdict = await ContractComparison.VerdictAsync(Approval(exact), weaker, ["a", "b"], null, "", "", [], CancellationToken.None);
        StringAssert.StartsWith(verdict, expected);
        StringAssert.Contains(verdict, "it admits result = true, which the approved contract does not.");
    }

    // issue 474
    /// <summary>The tactic refuses both types, so Lean is not started: the tool here would prove whatever it is asked.</summary>
    [TestMethod]
    [DataRow(IrType.Single, ": Lean does not compare contracts about float or double.")]
    [DataRow(IrType.Double, ": Lean does not compare contracts about float or double.")]
    [DataRow(IrType.Decimal, ": Lean is not available.", DisplayName = "Neighbour: decimal")]
    public async Task AStrongerContractAboutFloatingPointIsNotDecidedAndTheReasonIsNamed(IrType type, string reason)
    {
        var (exact, weaker) = Cheaper(type);
        Assert.AreEqual(ContractComparison.Undecided + reason, await Verdict(weaker, exact));

        // Only the result has the type.
        var returns = new IrRule("R", new IrTarget("A", "N.T", "M", [Long], type), null, IrExpr.Bool(true));
        Assert.AreEqual(ContractComparison.Undecided + reason, await Verdict(returns, returns));
    }

    /// <summary><c>r == (a &lt; b)</c> and <c>!r || a &lt;= b</c>.</summary>
    private static (IrRule Exact, IrRule Weaker) Cheaper(IrType type)
    {
        var target = new IrTarget("A", "N.T", "Cheaper", [type, type], IrType.Bool);
        IrExpr Of(IrOp op, IrExpr left, IrExpr right) => IrExpr.Binary(op, IrType.Bool, false, left, right);
        var (a, b, r) = (IrExpr.Param(0, type), IrExpr.Param(1, type), IrExpr.Result(IrType.Bool));
        return (new("R", target, null, Of(IrOp.Eq, r, Of(IrOp.Lt, a, b))), new("R", target, null, Of(IrOp.Or, IrExpr.Unary(IrOp.Not, IrType.Bool, false, r), Of(IrOp.Le, a, b))));
    }

    // issue 474
    [TestMethod]
    [DataRow("\"widen\"", "\"stretch\"", DisplayName = "unknown expression")]
    [DataRow("\"same\"", "\"alike\"", DisplayName = "unknown observation")]
    [DataRow("\"Int32\"", "\"Half\"", DisplayName = "unknown type")]
    [DataRow("", "", DisplayName = "another digest")]
    public async Task ARecordThatCannotBeReadIsNotCalledMissing(string written, string damaged)
    {
        var place = new IrPlace(0, [], true);
        var rule = new IrRule("R", new IrTarget("A", "N.T", "M", false, [IrSlot.Class("N.Node"), IrSlot.Of(IrType.Int32)], IrSlot.Of(IrType.Bool)), null,
            Compare(IrOp.Eq, IrExpr.Widen(IrExpr.Int32(1)), 1), [IrObservation.Same(place, place)]);
        var text = ApprovedContracts.Text(rule);
        StringAssert.Contains(text, written, StringComparison.OrdinalIgnoreCase);
        var changed = written.Length == 0 ? text : text.Replace(written, damaged, StringComparison.OrdinalIgnoreCase);
        var approval = new RequiredRule { Contract = JsonElement.Parse(changed), ContractSha256 = written.Length == 0 ? "ab" : Hashing.Sha256Hex(changed) };
        Assert.AreEqual(ContractComparison.Undecided + ": the contract in the approval cannot be read. It was changed by hand, or another version of Selvage wrote it.", await Verdict(approval, rule));
    }

    // issue 474
    /// <summary>The next value of one of these enums needs an example here, and the reader has to know it.</summary>
    [TestMethod]
    public void EveryValueThatTheWriterKnowsIsReadBack()
    {
        var examples = Enum.GetValues<IrType>().Select(t => ($"{t}", Example(t)))
            .Concat(Enum.GetValues<IrNumber>().Select(n => ($"{n}", Example(n))))
            .Concat(Enum.GetValues<IrKind>().Select(k => ($"{k}", With(Example(k), Example(IrObservationKind.Value)))))
            .Concat(Enum.GetValues<IrOp>().Select(o => ($"{o}", With(Example(o), Example(IrObservationKind.Value)))))
            .Concat(Enum.GetValues<IrObservationKind>().Select(k => ($"{k}", With(IrExpr.Bool(true), Example(k)))));
        foreach (var (value, rule) in examples)
        {
            var text = ApprovedContracts.Text(rule);
            var read = ContractComparison.Recorded(JsonElement.Parse(text), ApprovedContracts.Digest(rule));
            Assert.IsNotNull(read, $"{value} is not read back: {text}");
            Assert.AreEqual(text, ApprovedContracts.Text(read));
        }
    }

    // issue 567
    /// <summary>A record changed by hand can name a value that the rule does not read. It cannot be compared, also if its digest fits.</summary>
    [TestMethod]
    public void AValueThatTheRuleDoesNotReadMakesTheRecordUnreadable()
    {
        IrRule Rule(int index) => With(IrExpr.Param(index, IrType.Double), Example(IrObservationKind.Value));
        Assert.IsNotNull(ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(Rule(0))), ApprovedContracts.Digest(Rule(0))));
        Assert.IsNull(ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(Rule(1))), ApprovedContracts.Digest(Rule(1))));
    }

    private static IrRule With(IrExpr ensures, params IrObservation[] observed) => new("R", new IrTarget("A", "N.T", "M", false, [IrSlot.Class("N.Node")], IrSlot.Void), null, ensures, observed);

    /// <summary>Alone, in an array and in a list, and as the result.</summary>
    private static IrRule Slots(IrSlot slot) => new("R", new IrTarget("A", "N.T", "M", false, [slot, IrSlot.Array(slot), IrSlot.List(slot)], slot), null, IrExpr.Bool(true), []);

    private static IrRule Example(IrType type) => Slots(IrSlot.Of(type));

    private static IrRule Example(IrNumber number) => Slots(IrSlot.Of(number));

    private static IrExpr Example(IrKind kind)
    {
        var number = IrExpr.Int32(1);
        IrExpr example = kind switch
        {
            IrKind.Const => number,
            IrKind.Param => IrExpr.Param(0, IrType.Int32),
            IrKind.Result => IrExpr.Result(IrType.Int32),
            IrKind.Unary => IrExpr.Unary(IrOp.Neg, IrType.Int32, true, number),
            IrKind.Binary => IrExpr.Binary(IrOp.Add, IrType.Int32, true, number, number),
            IrKind.Cond => IrExpr.Cond(IrType.Int32, IrExpr.Bool(true), number, number),
            IrKind.Widen => IrExpr.Widen(number),
            IrKind.WidenUn => IrExpr.WidenUn(IrExpr.Const(IrType.UInt32, "1")),
            IrKind.WidenBig => IrExpr.WidenBig(number),
            IrKind.WidenDec => IrExpr.WidenDec(number),
            _ => throw new AssertFailedException($"{kind} has no example."),
        };
        Assert.AreEqual(kind, example.Kind);
        return example;
    }

    private static IrExpr Example(IrOp op)
    {
        var (number, yes) = (IrExpr.Int32(1), IrExpr.Bool(true));
        var example = op switch
        {
            IrOp.None => yes,
            IrOp.Not => IrExpr.Unary(op, IrType.Bool, false, yes),
            IrOp.Neg => IrExpr.Unary(op, IrType.Int32, false, number),
            IrOp.IsNaN => IrExpr.Unary(op, IrType.Bool, false, IrExpr.Param(0, IrType.Double)),
            IrOp.Add or IrOp.Sub or IrOp.Mul or IrOp.Div or IrOp.Rem or IrOp.BitAnd or IrOp.BitOr or IrOp.BitXor => IrExpr.Binary(op, IrType.Int32, false, number, number),
            IrOp.Eq or IrOp.Ne or IrOp.Lt or IrOp.Le or IrOp.Gt or IrOp.Ge => IrExpr.Binary(op, IrType.Bool, false, number, number),
            IrOp.And or IrOp.Or => IrExpr.Binary(op, IrType.Bool, false, yes, yes),
            _ => throw new AssertFailedException($"{op} has no example."),
        };
        Assert.AreEqual(op, example.Op);
        return example;
    }

    private static IrObservation Example(IrObservationKind kind)
    {
        var place = new IrPlace(0, [], true);
        var example = kind switch
        {
            IrObservationKind.Value => IrObservation.Value(place, IrType.Double),
            IrObservationKind.IsNull => IrObservation.IsNull(place),
            IrObservationKind.Same => IrObservation.Same(place, place),
            IrObservationKind.Items => IrObservation.Items(place, place, [IrObservation.Value(place, IrType.Int32)], IrExpr.Bool(true)),
            IrObservationKind.Entry => IrObservation.Entry(place, new IrPlace(1, [], true), [], IrType.Int32),
            IrObservationKind.Joined => IrObservation.Joined(IrJoined.At(place), true),
            IrObservationKind.Asked => IrObservation.Asked(place, IrKey.Of(1), IrType.Bool),
            _ => throw new AssertFailedException($"{kind} has no example."),
        };
        Assert.AreEqual(kind, example.Kind);
        return example;
    }

    private static IrRule Lists(bool anyOrder, params IrStorage[] storage)
    {
        IrPlace Argument(int index) => new(index, [], true);
        var list = IrSlot.List(IrSlot.Class("N.Line"));
        var entries = IrObservation.Items(Argument(0), Argument(1), [IrObservation.Same(Argument(0), Argument(1))], IrExpr.Param(0, IrType.Bool), anyOrder);
        return new("R", new IrTarget("A", "N.T", "Same", false, [list, list], IrSlot.Of(IrType.Bool)), null, IrExpr.Param(0, IrType.Bool), [entries], storage: storage);
    }

    /// <summary>A number of entries is read again as one, and is not the comparison with the same condition (ADR-74).</summary>
    [TestMethod] // issue 568
    public void ANumberOfEntriesIsReadAgain()
    {
        var at = new IrPlace(0, [], true);
        IrRule Counts(bool counts, IrPlace? upTo = null) => new("R", new IrTarget("A", "N.T", "Same", false, [IrSlot.Array(IrSlot.Of(IrType.Int32)), IrSlot.Of(IrType.Int32)], IrSlot.Of(IrType.Bool)), null, IrExpr.Bool(true),
            [IrObservation.Items(at, at, [IrObservation.Value(at, IrType.Int32)], IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(0)), upTo: upTo, counts: counts)]);

        var bound = new IrPlace(1, [], true); // issue 580
        foreach (var rule in new[] { Counts(true), Counts(false), Counts(true, bound), Counts(false, bound) })
        {
            Assert.AreEqual(rule.Observed[0], ContractComparison.Recorded(JsonElement.Parse(ApprovedContracts.Text(rule)), ApprovedContracts.Digest(rule))!.Observed[0]);
        }

        Assert.AreNotEqual(ApprovedContracts.Digest(Counts(true)), ApprovedContracts.Digest(Counts(false)));
    }

    [TestMethod]
    public async Task ComparisonOfArraysIsNotDecidedWhicheverWayItChanged()
    {
        var same = IrExpr.Param(0, IrType.Bool);
        foreach (var (approved, current) in new[] { (same, IrExpr.Bool(true)), (IrExpr.Bool(true), same) })
        {
            Assert.AreEqual(ContractComparison.Undecided + ": it compares the entries of arrays or lists.", await Verdict(Arrays(approved), Arrays(current)));
        }
    }

    /// <summary><c>static bool Same(int[]? a, int[]? b)</c> with a rule about whether the two are the same.</summary>
    private static IrRule Arrays(IrExpr ensures)
    {
        IrPlace Argument(int index) => new(index, [], true);
        var entries = IrObservation.Items(Argument(0), Argument(1), [IrObservation.Value(Argument(0), IrType.Int32), IrObservation.Value(Argument(1), IrType.Int32)],
            IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Param(1, IrType.Int32)));
        return new("R", new IrTarget("A", "N.T", "Same", false, [IrSlot.Array(IrSlot.Of(IrType.Int32)), IrSlot.Array(IrSlot.Of(IrType.Int32))], IrSlot.Of(IrType.Bool)), null, ensures, [entries]);
    }

    private const string Said = """{"severity":"information","data":"X.refines : A.Refines X.a\n  X.b"}""";
    private const string Axioms = """{"severity":"information","data":"'X.refines' depends on axioms: [propext]"}""";
    private const string Held = "\n" + """{"severity":"information","data":"The kernel holds X.refines"}""";

    [TestMethod]
    [DataRow(Said + "\n" + Axioms + Held, true, DisplayName = "proven")]
    [DataRow(Said + "\n" + Axioms, false, DisplayName = "the kernel does not hold it")]
    [DataRow(Said + "\n" + Axioms + "\n" + """{"severity":"information","data":"The kernel holds X.other"}""", false, DisplayName = "the kernel holds another theorem")]
    [DataRow(Said + Held, false, DisplayName = "no axioms reported")]
    [DataRow(Axioms + Held, false, DisplayName = "no statement")]
    [DataRow(Said + Held + "\n" + """{"severity":"information","data":"'X.refines' depends on axioms: [propext, sorryAx]"}""", false, DisplayName = "sorry")]
    [DataRow(Said + Held + "\n" + """{"severity":"error","data":"omega failed"}""" + "\n" + """{"severity":"information","data":"'X.other' depends on axioms: [propext]"}""", false, DisplayName = "axioms of another theorem")]
    [DataRow("no json", false, DisplayName = "unreadable")]
    [DataRow("[]", false, DisplayName = "no message")]
    public void OnlyAReportedProofWithAllowedAxiomsCounts(string output, bool expected)
        => Assert.AreEqual(expected, LeanRunner.Proves(output, "X.refines", "A.Refines X.a X.b", ["propext"]));

    /// <summary>Lean gives up on the comparison, prints the statement nevertheless and finds no axioms, because the kernel has no such theorem.</summary>
    [TestMethod]
    [DataRow(false, ContractComparison.Undecided + ".")]
    [DataRow(true, "It is equivalent: Lean proved that each of the two implies the other.")]
    public async Task ComparisonOnWhichLeanGaveUpIsNotDecided(bool held, string expected)
    {
        List<string> messages =
        [
            EvidenceSamples.Message("information", 307, "SelvageComparison.refines : Selvage.Program.Refines SelvageComparison.stronger SelvageComparison.weaker"),
            EvidenceSamples.Message("information", 308, "'SelvageComparison.refines' does not depend on any axioms"),
            held ? EvidenceSamples.Message("information", 309, "The kernel holds SelvageComparison.refines")
                : EvidenceSamples.Message("error", 304, "(deterministic) timeout at `whnf`, maximum number of heartbeats (200000) has been reached"),
        ];
        using var tool = new FakeTool().Prints(string.Join('\n', messages) + "\n");
        var rule = Rule(5, Compare(IrOp.Gt, Result, 5));
        Assert.AreEqual(expected, await ContractComparison.VerdictAsync(Approval(rule), rule, Names, tool.Runner(held ? 0 : 1), tool.Home, Path.Combine(tool.Home, "work"), [], CancellationToken.None));
        StringAssert.EndsWith(ContractComparison.Theorem(rule, rule), LeanRunner.Asking("SelvageComparison.refines", "Selvage.Program.Refines SelvageComparison.stronger SelvageComparison.weaker"));
    }
}
