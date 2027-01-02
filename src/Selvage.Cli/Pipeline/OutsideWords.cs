namespace Selvage.Cli.Pipeline;

/// <summary>
/// The reasons of the extraction in words of C#, for somebody who asks where a rule could stand. The extraction speaks about the instructions of the DLL, because
/// that is what it reads; the diagnostic SEL1101 of a rule keeps those words.
/// </summary>
internal static partial class OutsideWords
{
    /// <summary>What a programmer wrote for an instruction the model does not have.</summary>
    private static readonly Dictionary<int, string> Constructs = new()
    {
        [0x22] = "a floating-point number", [0x23] = "a floating-point number", [0x6B] = "a conversion to float", [0x6C] = "a conversion to double", [0x76] = "a conversion to a floating-point number",
        [0x29] = "a function pointer", [0x70] = "a copy of a struct through a reference", [0x71] = "a value behind a ref or a pointer", [0x81] = "a value behind a ref or a pointer",
        [0x79] = "a cast from object to a value type", [0xA5] = "a cast from object to a value type", [0x8C] = "a value where an object is expected (boxing)",
        [0x8F] = "the address of an entry of an array, as x[i]++ and x[i].F = … do", [0xA3] = "an entry of an array whose type is a struct", [0xA4] = "an entry of an array whose type is a struct",
        [0x9B] = "an entry of an array of nint", [0x97] = "an entry of an array of nint", [0x98] = "an entry of an array of float", [0x99] = "an entry of an array of double", [0xA0] = "an entry of an array of float", [0xA1] = "an entry of an array of double",
        [0xC2] = "__refvalue", [0xC6] = "__makeref", [0xC3] = "a check for a finite number",
        [0xD0] = "typeof, or a new array with three or more constants other than 0, false and null",
        [0xD3] = "nint or a pointer", [0xD4] = "nint or a pointer", [0xD5] = "nuint, a pointer or stackalloc", [0xE0] = "nuint, a pointer or stackalloc", [0x8A] = "nint or a pointer", [0x8B] = "nuint or a pointer",
        [0xFE07] = "the address of a virtual method for a delegate", [0xFE0F] = "stackalloc", [0xFE13] = "a volatile field", [0xFE16] = "a member called on a value whose type is a type parameter or a struct of .NET",
        [0xFE17] = "a copy of memory", [0xFE18] = "memory that is set as a whole", [0xFE1A] = "throw; without an exception", [0xFE1C] = "sizeof", [0xFE1E] = "a readonly reference",
    };

    /// <param name="refusal">The reason as the extraction gives it.</param>
    /// <param name="method">The name of the method that it is about, as the extraction writes it.</param>
    /// <param name="isOwn">Whether that is the method that was asked about, and not one it calls.</param>
    public static string Of(Refusal refusal, string method, bool isOwn)
    {
        var text = Instruction().Replace(refusal.Reason, " use code that the model does not describe");
        foreach (var prefix in new[] { $"The method {method} ", $"{method}: ", $"{method} " })
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                text = text[prefix.Length..];
                break;
            }
        }

        var words = refusal.Opcode is { } opcode ? $"uses {Constructs.GetValueOrDefault(opcode, Behind(opcode))}, which is outside the model"
            : text.StartsWith("has an invalid path: ", StringComparison.Ordinal) ? Path(text)
            : Plain(text);
        return isOwn ? words : $"calls {Names(method)}, which {words}";
    }

    /// <summary>The instructions that read or write behind a reference stand in two rows.</summary>
    private static string Behind(int opcode)
        => opcode is (>= 0x46 and <= 0x57) or 0xDF ? "a value behind a ref or a pointer" : "an instruction";

    private static string Path(string text)
    {
        const string lead = "the instruction finds other values than it needs, ";
        var detail = Offset().Replace(text["has an invalid path: ".Length..], "").TrimEnd('.');
        return detail.StartsWith(lead + "or one", StringComparison.Ordinal) ? "uses a value of a type that the model does not describe here"
            : detail.StartsWith(lead, StringComparison.Ordinal) ? "uses " + Names(detail[lead.Length..])
            : "leaves a value on two paths in a way the model does not describe";
    }

    private static string Plain(string text) => Names(Offset().Replace(text, "")).TrimEnd('.').Replace("the profile", "the model", StringComparison.Ordinal);

    private static string Names(string text)
        => Arity().Replace(Lambda().Replace(LocalFunction().Replace(text, "$1"), "a lambda in $1"), "").Replace("::get_", "::", StringComparison.Ordinal).Replace("::set_", "::", StringComparison.Ordinal)
            .Replace("::.ctor", " (its constructor)", StringComparison.Ordinal).Replace("::.cctor", " (its static constructor)", StringComparison.Ordinal).Replace("::", ".", StringComparison.Ordinal).Replace('/', '.');

    /// <summary>An instruction by its own name, in the reason about a static field.</summary>
    [GeneratedRegex(@" use [a-z][a-z0-9.]*(?= \(IL offset)", RegexOptions.CultureInvariant)]
    private static partial Regex Instruction();

    /// <summary>The compiler writes <c>&lt;M&gt;g__Inner|0_1</c> for a local function.</summary>
    [GeneratedRegex(@"<[^<>|]*>g__([^|]+)\|[0-9_]+", RegexOptions.CultureInvariant)]
    private static partial Regex LocalFunction();

    /// <summary>And <c>&lt;&gt;c::&lt;M&gt;b__0_1</c> for a lambda, in a class of its own.</summary>
    [GeneratedRegex(@"(?:[^\s]*[/:])?<([^<>|]+)>b__[0-9_]+", RegexOptions.CultureInvariant)]
    private static partial Regex Lambda();

    [GeneratedRegex("`[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Arity();

    [GeneratedRegex(@" \(IL offset [0-9]+\)| at IL offset [0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Offset();
}
