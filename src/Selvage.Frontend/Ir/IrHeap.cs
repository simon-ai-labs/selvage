namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// An object of a concrete input or output: its class and the content of the fields that matter. A value is an
    /// <see cref="IrValue"/>, another object, or null for the null reference. The same number means the same object, before and after a call.
    /// </summary>
    public sealed class IrObject
    {
        public IrObject(int id, string type)
        {
            Id = id; Type = type;
        }

        public int Id { get; }
        public string Type { get; }
        public Dictionary<IrField, object?> Fields { get; } = new Dictionary<IrField, object?>();

        /// <summary>The text, if the object is a string. Its fields hold only the number and the length.</summary>
        public string? Text { get; set; }

        /// <summary>The entries, if the object is an array or a list.</summary>
        public List<object?>? Items { get; set; }

        /// <summary>What a set or a dictionary has: every key with its value, which says nothing for a set.</summary>
        public Dictionary<BigInteger, long>? Keys { get; set; }
    }

    /// <summary>What a rule about objects can see of one call.</summary>
    public sealed class IrCall
    {
        private readonly object? result;
        private readonly bool returned;

        private IrCall(IReadOnlyList<object?> before, IReadOnlyList<object?> after, bool returned, object? result)
        {
            Before = before; After = after; this.returned = returned; this.result = result;
        }

        /// <summary>The arguments with their objects before the call.</summary>
        public IReadOnlyList<object?> Before { get; }

        /// <summary>The same arguments with their objects after the call.</summary>
        public IReadOnlyList<object?> After { get; }

        public static IrCall Entered(IReadOnlyList<object?> arguments) => new IrCall(arguments, arguments, false, null);
        public static IrCall Returned(IReadOnlyList<object?> before, IReadOnlyList<object?> after, object? result) => new IrCall(before, after, true, result);

        /// <summary>
        /// The values of the observations, as <c>Observation.read</c> in proofs/Selvage/Program/Rule.lean gives them. A place that does not
        /// exist is an error.
        /// </summary>
        public IReadOnlyList<IrValue> Read(IrRule rule) => rule.Observed.Select(Read).ToList();

        public IrValue Read(IrObservation observation)
        {
            if (observation.Text != null)
            {
                return TryJoin(observation.Text, out var text) ? observation.Type == IrType.Int32 ? IrValue.Of(IrType.Int32, text.Length) : IrValue.Of(IrType.BigInteger, IrText.Number(text)) : IrValue.Overflow;
            }

            if (!TryFind(observation.Place, out var first))
            {
                return IrValue.Overflow;
            }

            if (observation.Kind == IrObservationKind.Asked)
            {
                return !TryAsk(observation, out var asked, out var key) || !TryAnswer(asked, key, out var has, out var value) ? IrValue.Overflow
                    : observation.Type == IrType.Bool ? IrValue.Of(has) : has ? IrValue.Of(observation.Type, value) : IrValue.Overflow;
            }

            switch (observation.Kind)
            {
                case IrObservationKind.Value:
                    return first is IrValue read ? read : IrValue.Overflow;
                case IrObservationKind.IsNull:
                    return IrValue.Of(first is null);
                case IrObservationKind.Items:
                    return TryFind(observation.Other!, out var right) ? Compare(observation, first as IrObject, right as IrObject) : IrValue.Overflow;
                case IrObservationKind.Entry:
                    return !TryEntry(observation, first as IrObject, out var found) ? IrValue.Overflow : observation.AsksForNull ? IrValue.Of(found is null) : found as IrValue? ?? IrValue.Overflow;
                default:
                    return TryFind(observation.Other!, out var second) ? IrValue.Of((first as IrObject)?.Id == (second as IrObject)?.Id) : IrValue.Overflow;
            }
        }

        /// <summary>What stands at the computed position. Null, a negative position and one beyond the end have no entry.</summary>
        private bool TryEntry(IrObservation observation, IrObject? array, out object? value)
        {
            value = null;
            return TryFind(observation.Other!, out var at) && at is IrValue position && array?.Items is { } items && position.Number >= 0 && position.Number < items.Count
                && TryFollow(observation.Below, items[(int)position.Number], out value);
        }

        /// <summary>The object that <see cref="IrObservationKind.Asked"/> asks, and the number of the key; false if one of them does not exist.</summary>
        public bool TryAsk(IrObservation observation, out IrObject asked, out BigInteger key)
        {
            object? found = null;
            var exists = TryFind(observation.Place, out var place) & (observation.Key!.Place is null || TryFind(observation.Key.Place, out found));
            asked = (place as IrObject)!;
            var number = observation.Key.Constant is { } constant ? BigInteger.Parse(constant.Value!, System.Globalization.CultureInfo.InvariantCulture) : NumberOf(found);
            key = number ?? 0;
            return exists && asked != null && number != null;
        }

        /// <summary>The number the model has for a key: of a string that of its text, of a truth value 1 or 0. Null for what is no key.</summary>
        private static BigInteger? NumberOf(object? value) => value is IrObject { Text: { } text } ? IrText.Number(text)
            : value is IrValue number ? number.Type == IrType.Bool ? number.IsTrue ? 1 : 0 : number.Number : (BigInteger?)null;

        private static bool TryAnswer(IrObject asked, BigInteger key, out bool has, out long value)
        {
            value = 0;
            has = asked.Items != null ? asked.Items.Any(i => NumberOf(i) == key) : asked.Keys != null && asked.Keys.TryGetValue(key, out value);
            return asked.Items != null || asked.Keys != null;
        }

        /// <summary>The text as .NET joins it; false if a place in it does not exist.</summary>
        public bool TryJoin(IrJoined text, out string joined)
        {
            joined = text.Text ?? "";
            if (text.Left != null)
            {
                var exists = TryJoin(text.Left, out var left) & TryJoin(text.Right!, out var right);
                joined = string.Concat(left, right);
                return exists;
            }

            if (text.Place is null)
            {
                return true;
            }

            var found = TryFind(text.Place, out var value);
            if (text.IsNumber)
            {
                joined = value is IrValue number ? number.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
                return found && value is IrValue;
            }

            joined = (value as IrObject)?.Text ?? "";
            return found && (value is null || value is IrObject { Text: { } });
        }

        private IrValue Compare(IrObservation observation, IrObject? left, IrObject? right)
        {
            if (left is null || right is null)
            {
                return observation.IsCount ? IrValue.Overflow : IrValue.Of(left is null && right is null);
            }

            if (left.Items is null || right.Items is null)
            {
                return IrValue.Overflow;
            }

            var (these, those) = (left.Items, right.Items);
            if (observation.UpTo is { } upTo)
            {
                if (!TryFind(upTo, out var found) || found is not IrValue bound)
                {
                    return IrValue.Overflow;
                }

                var count = (int)bound.Number;
                (these, those) = (these.Take(count).ToList(), those.Take(count).ToList());
            }

            // The entry is a reference, and its fields are read as they were or as they are.
            var moved = observation.Entries.Any(e => e.Places.Any(p => p.Root is 0 or 1 && p.Fields.Count > 0 && p.Old != observation.Place.Old));
            object? At(IReadOnlyList<object?> heap, object? entry) => moved && entry is IrObject { Id: var id } ? Reachable(heap).FirstOrDefault(o => o.Id == id) ?? entry : entry;

            bool Same(object? x, object? y)
            {
                var entries = new IrCall(new[] { At(Before, x), At(Before, y) }.Concat(Before).ToList(), new[] { At(After, x), At(After, y) }.Concat(After).ToList(), returned, result);
                return IrEvaluator.Evaluate(observation.Equal!, observation.Entries.Select(entries.Read).ToList(), null).IsTrue;
            }

            if (observation.IsCount)
            {
                return IrValue.Of(IrType.Int32, these.Zip(those, Same).Count(same => same));
            }

            return IrValue.Of(these.Count == those.Count && (observation.AnyOrder
                ? these.All(x => these.Count(y => Same(y, x)) == those.Count(y => Same(y, x)))
                : these.Zip(those, Same).All(same => same)));
        }

        private static IEnumerable<IrObject> Reachable(IReadOnlyList<object?> heap)
        {
            var seen = new HashSet<int>();
            var open = new Stack<object?>(heap);
            while (open.Count > 0)
            {
                if (open.Pop() is IrObject at && seen.Add(at.Id))
                {
                    yield return at;
                    foreach (var next in at.Fields.Values.Concat(at.Items ?? new List<object?>()))
                    {
                        open.Push(next);
                    }
                }
            }
        }

        private bool TryFind(IrPlace place, out object? value)
        {
            value = place.Root == IrPlace.ResultRoot ? result : (place.Old ? Before : After)[place.Root];
            if (place.Root == IrPlace.ResultRoot && !returned)
            {
                return false;
            }

            return TryFollow(place.Fields, value, out value);
        }

        private static bool TryFollow(IReadOnlyList<IrField> fields, object? start, out object? value)
        {
            value = start;
            foreach (var field in fields)
            {
                if (IrArray.IsStep(field) && value is IrObject { Items: { } items })
                {
                    if (!IrArray.TryRead(field, items, out value))
                    {
                        return false;
                    }

                    continue;
                }

                if (!(value is IrObject at) || !at.Fields.TryGetValue(field, out value))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
