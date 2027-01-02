namespace Selvage.Backend.Lean;

/// <summary>
/// The tokens of the model that no assembly has. The high byte of a metadata token is the number of its table (ECMA-335 II.22, III.1.9); the tables in use end at
/// 0x2C and a literal of <c>ldstr</c> has 0x70. Every range has a high byte of its own, so that no two things of one program ever share a token. The extractor puts
/// what it reads into tables by token, where the second of two would take the place of the first; so every such token is made from a range of this list. Lean refuses
/// an image that names two methods, two fields or two classes with one token (<c>Image.named</c> in <c>proofs/Selvage/Program/Paths.lean</c>).
/// </summary>
/// <remarks>
/// 0x70: the literals of the assembly, and row 0 for a literal no table explains. 0x71: a metadata token that no body
/// names (<see cref="TokenLabels"/>, ADR-52); only the text of a proof file has it. 0x72: a part of a tuple that no instruction names, and 0x73: a tuple of zeros within another one, by the exact type (ADR-78). 0x74: the class with the members of <c>ImmutableArray</c> (ADR-77), and from 0x74010000 on the classes and methods that stand for a query of <c>Where</c> or <c>Select</c> (ADR-75), by the types of its entries.
/// 0x75: what the searches through a sequence call, and their local variables (ADR-74), by the type of the entry. 0x76: the numbers of the texts the program compares with (ADR-71). 0x77: what asks a condition for every entry (ADR-63), by the type of the entry. 0x78: the questions for a key (ADR-62).
/// 0x79: the length and the entries of an array as steps of a place (ADR-29).
/// 0x7A: <c>initobj</c> of a struct, by the row of its type (ADR-23). 0x7B: <c>string</c>, its fields and its constructor (ADR-21), and its
/// characters (ADR-28). 0x7C: constructors of exceptions that described methods call (<see cref="DescribedExceptions"/>). 0x7D and 0x7E: the field and the class of a <c>Nullable</c> (ADR-20).
/// 0x80: the length and entries used by <c>foreach</c> (ADR-80).
/// </remarks>
public static class SyntheticTokens
{
    public const int Literals = 0x70000000;
    public const int Labels = 0x71000000;
    public const int Parts = 0x72000000;
    public const int EmptyTuples = 0x73000000;
    public const int Immutables = 0x74000000;
    public const int Queries = Immutables + 0x10000;
    public const int Searches = 0x75000000;
    public const int Numbers = 0x76000000;
    public const int Predicates = 0x77000000;
    public const int Questions = 0x78000000;
    public const int Steps = 0x79000000;
    public const int Zeros = 0x7A000000;
    public const int Strings = 0x7B000000;
    public const int Exceptions = 0x7C000000;
    public const int OptionalFields = 0x7D000000;
    public const int OptionalClasses = 0x7E000000;
    public const int Each = unchecked((int)0x80000000);

    /// <summary>Whether the token is that of a class, a field or a method of a query (ADR-75).</summary>
    public static bool IsOfQuery(int token) => token is >= Queries and < Searches;

    /// <summary>Every range, with what it is for.</summary>
    public static IReadOnlyList<(int Start, string Use)> Ranges { get; } =
    [
        (Literals, "literals"),
        (Labels, "tokens that no body names"),
        (Parts, "parts of tuples that no instruction names"),
        (EmptyTuples, "tuples of zeros in another tuple"),
        (Immutables, "the class of ImmutableArray and queries over a sequence"),
        (Searches, "searches through a sequence"),
        (Numbers, "numbers of texts"),
        (Predicates, "conditions for all entries"),
        (Questions, "questions about keys"),
        (Steps, "steps into an array"),
        (Zeros, "structs of zeros"),
        (Strings, "strings"),
        (Exceptions, "exceptions of described methods"),
        (OptionalFields, "fields of Nullable"),
        (OptionalClasses, "classes of Nullable"),
        (Each, "foreach over a list"),
    ];
}

/// <summary>The steps of a place into an array (ADR-29), as <c>Selvage.Program.lengthStep</c> and <c>entryStep</c> name them.</summary>
public static class ProgramArrays
{
    /// <summary>The name under which a contract speaks about a step. No type has it.</summary>
    public const string Name = "[]";

    /// <summary>The name of the length; an entry has its index as its name.</summary>
    public const string LengthName = "Length";

    /// <summary>The highest index a rule can name, and the longest array a method can create.</summary>
    public const int MaxIndex = 255;
    public const int MaxLength = 256;
    public const int Length = SyntheticTokens.Steps;

    private const int Entries = SyntheticTokens.Steps + 0x10000;

    [Verify]
    public static int Entry(int index)
    {
        Spec.Throws<ArgumentOutOfRangeException>(index < 0 || index > 255);
        Spec.Ensures((int r) => r == 0x79010000 + index);

        return index is >= 0 and <= MaxIndex ? Entries + index : throw new ArgumentOutOfRangeException(nameof(index));
    }
}
