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
                return TryJoin(observation.Text, out var text) ? observation.Type == IrType.Int32 ? IrValue.Of(IrType.Int32, text.Length) : IrValue.Of(IrType.Int64, IrText.Number(text)) : IrValue.Overflow;
            }

            if (!TryFind(observation.Place, out var first))
            {
                return IrValue.Overflow;
            }

            switch (observation.Kind)
            {
                case IrObservationKind.Value:
                    return first is IrValue value ? value : IrValue.Overflow;
                case IrObservationKind.IsNull:
                    return IrValue.Of(first is null);
                case IrObservationKind.Items:
                    return TryFind(observation.Other!, out var right) ? Compare(observation, first as IrObject, right as IrObject) : IrValue.Overflow;
                default:
                    return TryFind(observation.Other!, out var second) ? IrValue.Of((first as IrObject)?.Id == (second as IrObject)?.Id) : IrValue.Overflow;
            }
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
            joined = (value as IrObject)?.Text ?? "";
            return found && (value is null || value is IrObject { Text: { } });
        }

        private static IrValue Compare(IrObservation observation, IrObject? left, IrObject? right)
        {
            if (left is null || right is null)
            {
                return IrValue.Of(left is null && right is null);
            }

            if (left.Items is null || right.Items is null)
            {
                return IrValue.Overflow;
            }

            bool Same(object? x, object? y)
            {
                var entries = Entered(new[] { x, y });
                return IrEvaluator.Evaluate(observation.Equal!, observation.Entries.Select(entries.Read).ToList(), null).IsTrue;
            }

            return IrValue.Of(left.Items.Count == right.Items.Count && (observation.AnyOrder
                ? left.Items.All(x => left.Items.Count(y => Same(y, x)) == right.Items.Count(y => Same(y, x)))
                : left.Items.Zip(right.Items, Same).All(same => same)));
        }

        private bool TryFind(IrPlace place, out object? value)
        {
            value = place.Root == IrPlace.ResultRoot ? result : (place.Old ? Before : After)[place.Root];
            if (place.Root == IrPlace.ResultRoot && !returned)
            {
                return false;
            }

            foreach (var field in place.Fields)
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
