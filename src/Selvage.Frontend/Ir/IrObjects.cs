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

        /// <summary>True for a <c>System.Collections.Generic.List</c> and for the interfaces behind which the model takes one for granted (ADR-61).</summary>
        public bool IsList { get; }
        /// <summary>The integer type, or null for a truth value, a floating-point value, a <c>decimal</c>, a <c>BigInteger</c>, a reference and <c>void</c>.</summary>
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

        public static IrSlot Of(IrType type, string? name = null) => new IrSlot(type, name ?? IrTarget.ClrName(type), type is IrType.BigInteger or IrType.Single or IrType.Double or IrType.Decimal ? null : IrNumbers.Of(type));
        public static IrSlot Of(IrNumber number, string? name = null) => new IrSlot(number.Type(), name ?? number.ClrName(), number);

        [Verify]
        public static IrSlot Class(string name)
        {
            Spec.Ensures((IrSlot r) => r != null && r.Name == name && r.Scalar == null && r.Number == null && r.Element == null && !r.IsList);

            return new IrSlot(null, name);
        }

        [Verify]
        public static IrSlot Array(IrSlot element)
        {
            Spec.Requires(element != null);
            Spec.Ensures((IrSlot r) => r != null && r.Name == element.Name + "[]" && ReferenceEquals(r.Element, element) && r.Scalar == null && r.Number == null && !r.IsList);

            return new IrSlot(null, element.Name + "[]", element: element);
        }

        /// <summary>The types that are lists in the model, as they stand in a signature before the type of the entries. The last one is a list only as a parameter (ADR-77).</summary>
        public static readonly IReadOnlyList<string> Lists = new[] { "System.Collections.Generic.List`1<", "System.Collections.Generic.IReadOnlyList`1<", "System.Collections.Generic.IReadOnlyCollection`1<", "System.Collections.Generic.IEnumerable`1<" };

        /// <param name="type">One of <see cref="Lists"/>.</param>
        public static IrSlot List(IrSlot element, string? type = null) => new IrSlot(null, (type ?? Lists[0]) + element.Name + ">", element: element, isList: true);

        /// <summary>The <c>ImmutableArray</c> as it stands in a signature before the type of the entries. Its value is the array in it, and null for the one of <c>default</c> (ADR-77).</summary>
        public const string ImmutablePrefix = "System.Collections.Immutable.ImmutableArray`1<";

        public static IrSlot Immutable(IrSlot element) => new IrSlot(null, ImmutablePrefix + element.Name + ">", element: element);

        public static readonly IrSlot Void = new IrSlot(null, VoidName);

        /// <summary>The types a rule can only ask for a key, as they stand in a signature before the type of the key (ADR-62).</summary>
        public static readonly IReadOnlyList<string> Keyed = new[] { "System.Collections.Generic.HashSet`1<", "System.Collections.Generic.IReadOnlySet`1<", "System.Collections.Generic.Dictionary`2<", "System.Collections.Generic.IReadOnlyDictionary`2<" };

        /// <summary>True for a set and a dictionary.</summary>
        public bool IsKeyed => Scalar is null && Keyed.Any(k => Name.StartsWith(k, StringComparison.Ordinal));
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

        [Verify]
        public bool Equals(IrField? other)
        {
            Spec.Ensures((bool r) => r == (other != null && DeclaringType == other.DeclaringType && Name == other.Name));

            return other != null && DeclaringType == other.DeclaringType && Name == other.Name;
        }

        public override bool Equals(object? obj) => Equals(obj as IrField);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(DeclaringType) * 31 + StringComparer.Ordinal.GetHashCode(Name);

        [Verify]
        public override string ToString()
        {
            Spec.Ensures((string r) => r == DeclaringType + "::" + Name);

            return DeclaringType + "::" + Name;
        }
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

        /// <summary>The number of a joined text, or its length (ADR-31).</summary>
        Joined,

        /// <summary>Whether a set, a list or a dictionary has a key, or the value a dictionary has for it (ADR-62).</summary>
        Asked,

        /// <summary>An entry of an array or a list at a position that a place says, or what its fields lead to: the value, or whether it is null (ADR-79).</summary>
        Entry,
    }

    /// <summary>The key a rule asks for: the value at a place, or a constant.</summary>
    public sealed class IrKey : IEquatable<IrKey>
    {
        private IrKey(IrPlace? place, IrExpr? constant, bool isText)
        {
            Place = place; Constant = constant; IsText = isText;
        }

        public IrPlace? Place { get; }

        /// <summary>The number of the key as an Int64. A text the rule names is a BigInteger and carries the text.</summary>
        public IrExpr? Constant { get; }

        public bool IsText { get; }

        [Verify]
        public static IrKey At(IrPlace place, bool isText)
        {
            Spec.Ensures((IrKey r) => r != null && ReferenceEquals(r.Place, place) && r.Constant == null && r.IsText == isText);

            return new IrKey(place, null, isText);
        }

        public static IrKey Of(string text) => new IrKey(null, IrExpr.Literal(text), true);
        public static IrKey Of(long number) => new IrKey(null, IrExpr.Int64(number), false);
        public bool Equals(IrKey? other) => other != null && Equals(Place, other.Place) && IsText == other.IsText && Constant?.Value == other.Constant?.Value && Constant?.Text == other.Constant?.Text;
        public override bool Equals(object? obj) => Equals(obj as IrKey);
        public override int GetHashCode() => Place?.GetHashCode() ?? StringComparer.Ordinal.GetHashCode(Constant!.Value!);
    }

    /// <summary>A text in a rule: that at a place, the decimal one of the <c>int</c> or the <c>long</c> at a place, one the rule names, or two joined ones. Null counts as the empty text, as in <c>string.Concat</c>.</summary>
    public sealed class IrJoined : IEquatable<IrJoined>
    {
        private IrJoined(IrPlace? place, string? text, IrJoined? left, IrJoined? right, bool isNumber = false)
        {
            Place = place; Text = text; Left = left; Right = right; IsNumber = isNumber;
        }

        public IrPlace? Place { get; }

        /// <summary>Whether an <c>int</c>, a <c>long</c> or an enum is at <see cref="Place"/>, and the text is that number as the invariant culture writes it (ADR-64, ADR-71).</summary>
        public bool IsNumber { get; }

        /// <summary>The text the rule names. Null is the null reference; see <see cref="IsLiteral"/>.</summary>
        public string? Text { get; }

        public IrJoined? Left { get; }
        public IrJoined? Right { get; }

        public bool IsLiteral
        {
            [Verify]
            get
            {
                Spec.Ensures((bool r) => r == !(Place != null || Left != null));

                return Place is null && Left is null;
            }
        }

        [Verify]
        public static IrJoined At(IrPlace place)
        {
            Spec.Ensures((IrJoined r) => r != null && ReferenceEquals(r.Place, place) && r.Text == null && r.Left == null && r.Right == null);

            return new IrJoined(place, null, null, null);
        }

        [Verify]
        public static IrJoined Decimal(IrPlace place)
        {
            Spec.Ensures((IrJoined r) => r != null && ReferenceEquals(r.Place, place) && r.IsNumber && r.Text == null);

            return new IrJoined(place, null, null, null, true);
        }

        [Verify]
        public static IrJoined Of(string? text)
        {
            Spec.Ensures((IrJoined r) => r != null && r.Text == text && r.Place == null && r.Left == null && r.Right == null);

            return new IrJoined(null, text, null, null);
        }

        [Verify]
        public static IrJoined Join(IrJoined left, IrJoined right)
        {
            Spec.Ensures((IrJoined r) => r != null && ReferenceEquals(r.Left, left) && ReferenceEquals(r.Right, right) && r.Place == null && r.Text == null);

            return new IrJoined(null, null, left, right);
        }

        public IEnumerable<IrPlace> Places => Place != null ? new[] { Place } : Left != null ? Left.Places.Concat(Right!.Places) : [];

        /// <summary>The texts the rule names in it.</summary>
        public IEnumerable<string> Texts => Left != null ? Left.Texts.Concat(Right!.Texts) : Text != null ? new[] { Text } : [];

        /// <summary>This text and every one it is joined from.</summary>
        public IEnumerable<IrJoined> All => Left != null ? Left.All.Concat(Right!.All).Concat(new[] { this }) : new[] { this };

        public bool Equals(IrJoined? other) => other != null && Equals(Place, other.Place) && IsNumber == other.IsNumber && Text == other.Text && Equals(Left, other.Left) && Equals(Right, other.Right);
        public override bool Equals(object? obj) => Equals(obj as IrJoined);
        public override int GetHashCode() => Place?.GetHashCode() ?? (Left != null ? Left.GetHashCode() * 31 + Right!.GetHashCode() : Text is null ? 0 : StringComparer.Ordinal.GetHashCode(Text));
    }

    /// <summary>
    /// One value a rule about objects reads. A parameter node of the expression refers to an observation by its position.
    /// A place beyond a null reference does not exist; reading it is an error like a checked overflow.
    /// </summary>
    public sealed class IrObservation : IEquatable<IrObservation>
    {
        private IrObservation(IrObservationKind kind, IrType type, IrPlace place, IrPlace? other, IReadOnlyList<IrObservation>? entries = null, IrExpr? equal = null, bool anyOrder = false, IrJoined? text = null, IrKey? key = null, IrPlace? upTo = null, IReadOnlyList<IrField>? below = null, bool asksForNull = false)
        {
            (Below, AsksForNull) = (below ?? [], asksForNull);
            UpTo = upTo; Kind = kind; Type = type; Place = place; Other = other; Entries = entries ?? []; Equal = equal; AnyOrder = anyOrder; Text = text; Key = key;
        }

        /// <summary>The position of the first argument of the call in <see cref="Entries"/>.</summary>
        public const int CallRoot = 2;

        public IrObservationKind Kind { get; }
        public IrType Type { get; }
        public IrPlace Place { get; }

        /// <summary>Whether this is the number of a text, which the recorded contract calls an <c>Int64</c> (<see cref="IrJsonWriter"/>).</summary>
        public bool IsTextNumber => Kind == IrObservationKind.Joined ? Type == IrType.BigInteger : Kind == IrObservationKind.Value && Place.Fields.Count > 0 && Place.Fields[Place.Fields.Count - 1].Equals(IrText.Field);

        /// <summary>The second place of <see cref="IrObservationKind.Same"/> and <see cref="IrObservationKind.Items"/>, and the position of <see cref="IrObservationKind.Entry"/>, an <c>int</c>.</summary>
        public IrPlace? Other { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: what <see cref="Equal"/> reads of two entries. There argument 0 is the entry of the first array, argument 1 that of the second,
        /// and the arguments of the call follow from <see cref="CallRoot"/> on (ADR-73).</summary>
        public IReadOnlyList<IrObservation> Entries { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: when two entries are the same.</summary>
        public IrExpr? Equal { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: the position does not matter, only how often an entry occurs.</summary>
        public bool AnyOrder { get; }

        /// <summary>For <see cref="IrObservationKind.Items"/>: where the number stands before which the entries count, or null if all do. It is an <c>int</c>; none counts if it is negative.</summary>
        public IrPlace? UpTo { get; }

        /// <summary>For <see cref="IrObservationKind.Entry"/>: the fields behind the entry. They and the entry are read as <see cref="Place"/> is, before or after the call; the position chooses for itself.</summary>
        public IReadOnlyList<IrField> Below { get; }

        /// <summary>For <see cref="IrObservationKind.Entry"/>: whether it says that the reference there is null, instead of its value.</summary>
        public bool AsksForNull { get; }

        /// <summary>Whether this is a number of entries (ADR-74).</summary>
        public bool IsCount => Kind == IrObservationKind.Items && Type == IrType.Int32;

        /// <summary>For <see cref="IrObservationKind.Joined"/>: the text. <see cref="Places"/> are those in it; <see cref="Place"/> says nothing then.</summary>
        public IrJoined? Text { get; }

        /// <summary>For <see cref="IrObservationKind.Asked"/>: the key. <see cref="Place"/> is then the set, the list or the dictionary.</summary>
        public IrKey? Key { get; }

        public IEnumerable<IrPlace> Places => Text != null ? Text.Places : new[] { Place, Other, Key?.Place, UpTo }.OfType<IrPlace>();

        /// <summary>Every field it reads on the way from an argument or the result.</summary>
        public IEnumerable<IrField> Fields => Places.SelectMany(p => p.Fields).Concat(Below);

        [Verify]
        public static IrObservation Value(IrPlace place, IrType type)
        {
            Spec.Ensures((IrObservation r) => r != null && r.Kind == IrObservationKind.Value && r.Type == type && ReferenceEquals(r.Place, place) && r.Other == null && r.Equal == null && !r.AnyOrder && r.Text == null && r.Key == null);

            return new IrObservation(IrObservationKind.Value, type, place, null);
        }

        [Verify]
        public static IrObservation IsNull(IrPlace place)
        {
            Spec.Ensures((IrObservation r) => r != null && r.Kind == IrObservationKind.IsNull && r.Type == IrType.Bool && ReferenceEquals(r.Place, place) && r.Other == null && r.Equal == null && !r.AnyOrder && r.Text == null && r.Key == null);

            return new IrObservation(IrObservationKind.IsNull, IrType.Bool, place, null);
        }

        [Verify]
        public static IrObservation Same(IrPlace left, IrPlace right)
        {
            Spec.Ensures((IrObservation r) => r != null && r.Kind == IrObservationKind.Same && r.Type == IrType.Bool && ReferenceEquals(r.Place, left) && ReferenceEquals(r.Other, right) && r.Equal == null && !r.AnyOrder && r.Text == null && r.Key == null);

            return new IrObservation(IrObservationKind.Same, IrType.Bool, left, right);
        }

        /// <param name="counts">Whether it is the number of positions at which the entries are the same, as an Int32, and not whether all are (ADR-74).</param>
        public static IrObservation Items(IrPlace left, IrPlace right, IReadOnlyList<IrObservation> entries, IrExpr equal, bool anyOrder = false, IrPlace? upTo = null, bool counts = false)
            => new IrObservation(IrObservationKind.Items, counts ? IrType.Int32 : IrType.Bool, left, right, entries, equal, anyOrder, upTo: upTo);

        private static readonly IrPlace Nowhere = new IrPlace(IrPlace.ResultRoot, [], false);

        /// <summary>The number of a joined text as a BigInteger, or its length as an Int32.</summary>
        public static IrObservation Joined(IrJoined text, bool length)
            => new IrObservation(IrObservationKind.Joined, length ? IrType.Int32 : IrType.BigInteger, Nowhere, null, text: text);

        /// <summary>As a Bool whether <paramref name="place"/> has the key, otherwise the value it has for it; without the key there is none.</summary>
        [Verify]
        public static IrObservation Asked(IrPlace place, IrKey key, IrType type)
        {
            Spec.Ensures((IrObservation r) => r != null && r.Kind == IrObservationKind.Asked && r.Type == type && ReferenceEquals(r.Place, place) && r.Other == null && r.Equal == null && !r.AnyOrder && r.Text == null && ReferenceEquals(r.Key, key));

            return new IrObservation(IrObservationKind.Asked, type, place, null, key: key);
        }

        /// <summary>The value of this type at a computed position, without a type whether it is null.</summary>
        public static IrObservation Entry(IrPlace place, IrPlace position, IReadOnlyList<IrField> below, IrType? type)
            => new IrObservation(IrObservationKind.Entry, type ?? IrType.Bool, place, position, below: below, asksForNull: type is null);

        // The same two arrays can be compared in different ways: All and Any bring a condition of their own (ADR-63).
        private bool ComparesAs(IrObservation other) => Equal is null || other.Equal is null ? Equal == other.Equal : Equal.IsSame(other.Equal) && Entries.SequenceEqual(other.Entries);

        public bool Equals(IrObservation? other) => other != null && ComparesAs(other) && Kind == other.Kind && AnyOrder == other.AnyOrder && Type == other.Type && Place.Equals(other.Place) && Equals(Other, other.Other) && Equals(Text, other.Text) && Equals(Key, other.Key) && Equals(UpTo, other.UpTo) && AsksForNull == other.AsksForNull && Below.SequenceEqual(other.Below);
        public override bool Equals(object? obj) => Equals(obj as IrObservation);
        public override int GetHashCode() => (Text?.GetHashCode() ?? Place.GetHashCode()) * 31 + (int)Kind;
    }
}
