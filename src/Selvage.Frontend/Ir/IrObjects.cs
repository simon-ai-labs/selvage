namespace Selvage.Frontend.Ir
{
    /// <summary>The type of a parameter or result of a rule about objects: an integer or truth value, a class of the assembly, an array or a list of one of them, or nothing (<c>void</c>).</summary>
    public sealed class IrSlot
    {
        private const string VoidName = "System.Void";

        private IrSlot(IrType? scalar, string name, IrNumber? number = null, IrSlot? element = null, bool isList = false)
        {
            Scalar = scalar; Name = name; Number = number; Element = element; IsList = isList;
        }

        /// <summary>The value type, or null for a reference and for <c>void</c>.</summary>
        public IrType? Scalar { get; }

        /// <summary>For an array or a list the type of its entries.</summary>
        public IrSlot? Element { get; }

        /// <summary>True for a <c>System.Collections.Generic.List</c>.</summary>
        public bool IsList { get; }
        /// <summary>The integer type, or null for a truth value, a <c>BigInteger</c>, a reference and <c>void</c>.</summary>
        public IrNumber? Number { get; }

        /// <summary>The type name as it stands in the signature.</summary>
        public string Name { get; }

        public bool IsVoid
        {
            [Verify]
            get
            {
                Spec.Ensures((bool r) => r == (Scalar == null && Name == "System.Void"));

                return Scalar is null && Name == VoidName;
            }
        }

        public bool IsReference
        {
            [Verify]
            get
            {
                Spec.Ensures((bool r) => r == (Scalar == null && Name != "System.Void"));

                return Scalar is null && Name != VoidName;
            }
        }

        /// <summary>The kind of the slot in the contract representation.</summary>
        public string Kind => Number?.ToString() ?? Scalar?.ToString() ?? (IsVoid ? "Void" : Element is null ? "Ref" : IsList ? "List<" + Element.Kind + ">" : Element.Kind + "[]");

        public static IrSlot Of(IrType type, string? name = null) => new IrSlot(type, name ?? IrTarget.ClrName(type), type == IrType.BigInteger ? null : IrNumbers.Of(type));
        public static IrSlot Of(IrNumber number, string? name = null) => new IrSlot(number.Type(), name ?? number.ClrName(), number);

        [Verify]
        public static IrSlot Class(string name)
        {
            Spec.Ensures((IrSlot r) => r != null && r.Name == name && r.Scalar == null && r.Number == null && r.Element == null && !r.IsList);

            return new IrSlot(null, name);
        }

        public static IrSlot Array(IrSlot element) => new IrSlot(null, element.Name + "[]", element: element);
        public static IrSlot List(IrSlot element) => new IrSlot(null, "System.Collections.Generic.List`1<" + element.Name + ">", element: element, isList: true);
        public static readonly IrSlot Void = new IrSlot(null, VoidName);
    }

    /// <summary>One structural type, even if it has no fields. Named field types include the assembly.</summary>
    public sealed class IrStorage
    {
        public IrStorage(string owner, IReadOnlyDictionary<string, string> fields)
        {
            Owner = owner; Fields = fields;
        }

        public string Owner { get; }
        public IReadOnlyDictionary<string, string> Fields { get; }
    }

    /// <summary>An instance field, named as in the metadata.</summary>
    public sealed class IrField : IEquatable<IrField>
    {
        public IrField(string declaringType, string name)
        {
            DeclaringType = declaringType; Name = name;
        }

        public string DeclaringType { get; }
        public string Name { get; }
        public bool Equals(IrField? other) => other != null && DeclaringType == other.DeclaringType && Name == other.Name;
        public override bool Equals(object? obj) => Equals(obj as IrField);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(DeclaringType) * 31 + StringComparer.Ordinal.GetHashCode(Name);
        public override string ToString() => DeclaringType + "::" + Name;
    }

    /// <summary>
    /// A place: an argument as passed (for an instance method <c>this</c> is argument 0) or the result, and from
    /// there along fields. <see cref="Old"/> reads the fields as they were before the call.
    /// </summary>
    public sealed class IrPlace : IEquatable<IrPlace>
    {
        public const int ResultRoot = -1;

        public IrPlace(int root, IReadOnlyList<IrField> fields, bool old)
        {
            Root = root; Fields = fields; Old = old;
        }

        public int Root { get; }
        public IReadOnlyList<IrField> Fields { get; }
        public bool Old { get; }
        public IrPlace Then(IrField field) => new IrPlace(Root, Fields.Concat(new[] { field }).ToList(), Old);
        public bool Equals(IrPlace? other) => other != null && Root == other.Root && Old == other.Old && Fields.SequenceEqual(other.Fields);
        public override bool Equals(object? obj) => Equals(obj as IrPlace);
        public override int GetHashCode() => Fields.Aggregate(Root * 2 + (Old ? 1 : 0), (hash, f) => hash * 31 + f.GetHashCode());
    }

    public enum IrObservationKind
    {
        /// <summary>The number or truth value at a place.</summary>
        Value,

        /// <summary>Whether the reference at a place is null.</summary>
        IsNull,

        /// <summary>Whether two places refer to the same object.</summary>
        Same,

        /// <summary>Whether two arrays or lists are both null, or have the same length and the same entries: at every position, or with <see cref="IrObservation.AnyOrder"/> equally often.</summary>
        Items,
    }

    /// <summary>
    /// One value a rule about objects reads. A parameter node of the expression refers to an observation by its position.
    /// A place beyond a null reference does not exist; reading it is an error like a checked overflow.
    /// </summary>
    public sealed class IrObservation : IEquatable<IrObservation>
    {
        private IrObservation(IrObservationKind kind, IrType type, IrPlace place, IrPlace? other, IReadOnlyList<IrObservation>? entries = null, IrExpr? equal = null, bool anyOrder = false)
        {
            Kind = kind; Type = type; Place = place; Other = other; Entries = entries ?? new IrObservation[0]; Equal = equal; AnyOrder = anyOrder;
        }

        public IrObservationKind Kind { get; }
        public IrType Type { get; }
        public IrPlace Place { get; }

        /// <summary>The second place of <see cref="IrObservationKind.Same"/> and <see cref="IrObservationKind.Items"/>.</summary>
        public IrPlace? Other { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: what <see cref="Equal"/> reads of two entries. There argument 0 is the entry of the first array, argument 1 that of the second.</summary>
        public IReadOnlyList<IrObservation> Entries { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: when two entries are the same.</summary>
        public IrExpr? Equal { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: the position does not matter, only how often an entry occurs.</summary>
        public bool AnyOrder { get; }
        public IEnumerable<IrPlace> Places => Other is null ? new[] { Place } : new[] { Place, Other };

        public static IrObservation Value(IrPlace place, IrType type) => new IrObservation(IrObservationKind.Value, type, place, null);
        public static IrObservation IsNull(IrPlace place) => new IrObservation(IrObservationKind.IsNull, IrType.Bool, place, null);
        public static IrObservation Same(IrPlace left, IrPlace right) => new IrObservation(IrObservationKind.Same, IrType.Bool, left, right);

        public static IrObservation Items(IrPlace left, IrPlace right, IReadOnlyList<IrObservation> entries, IrExpr equal, bool anyOrder = false)
            => new IrObservation(IrObservationKind.Items, IrType.Bool, left, right, entries, equal, anyOrder);

        // What two entries have to share follows from the types of the arrays, so the places say it all.
        public bool Equals(IrObservation? other) => other != null && Kind == other.Kind && AnyOrder == other.AnyOrder && Type == other.Type && Place.Equals(other.Place) && Equals(Other, other.Other);
        public override bool Equals(object? obj) => Equals(obj as IrObservation);
        public override int GetHashCode() => Place.GetHashCode() * 31 + (int)Kind;
    }
}
