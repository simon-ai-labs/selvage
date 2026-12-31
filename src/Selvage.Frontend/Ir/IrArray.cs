namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// The steps of a place into an array (ADR-29) or a list (ADR-61): its length, and the entry at a constant index. They stand among the fields of a place. No type has the name they carry, and
    /// an entry beyond the end does not exist, like a field of null.
    /// </summary>
    public static class IrArray
    {
        public const string Name = "[]";

        /// <summary>The highest index a clause can name.</summary>
        public const int MaxIndex = 255;

        public static readonly IrField Length = new IrField(Name, "Length");

        public static IrField Entry(int index) => new IrField(Name, index.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public static bool IsStep(IrField field) => field.DeclaringType == Name;

        /// <summary>What the step finds in these entries; false if there is no such entry.</summary>
        public static bool TryRead(IrField step, IReadOnlyList<object?> items, out object? value)
        {
            var index = step.Equals(Length) ? -1 : int.Parse(step.Name, System.Globalization.CultureInfo.InvariantCulture);
            value = index < 0 ? IrValue.Of(IrType.Int32, items.Count) : index < items.Count ? items[index] : null;
            return index < items.Count;
        }

        /// <summary>The type of the entries in the model: <c>uint[]</c> is an <c>int[]</c> there and <c>ulong[]</c> a <c>long[]</c>, as the runtime treats them.</summary>
        [Verify]
        public static IrNumber Stored(IrNumber number)
        {
            Spec.Ensures((IrNumber r) => r != IrNumber.UInt32 && r != IrNumber.UInt64);
            Spec.Ensures((IrNumber r) => r == number || (number == IrNumber.UInt32 && r == IrNumber.Int32) || (number == IrNumber.UInt64 && r == IrNumber.Int64));

            return number == IrNumber.UInt32 ? IrNumber.Int32 : number == IrNumber.UInt64 ? IrNumber.Int64 : number;
        }
    }
}
