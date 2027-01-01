namespace Selvage.Cli.Pipeline;

/// <summary>
/// The reasons of the extraction in words of C#, for somebody who asks where a rule could stand. The extraction speaks about the instructions of the DLL, because
/// that is what it reads; the diagnostic SEL1101 of a rule keeps those words.
/// </summary>
internal static partial class OutsideWords
{
    private const string Unwritten = "has code that no C# compiler writes; that is outside the model";

    /// <summary>What a programmer wrote for an instruction the model does not have.</summary>
    private static readonly Dictionary<string, string> Constructs = new(StringComparer.Ordinal)
    {
        ["22"] = "a floating-point number", ["23"] = "a floating-point number", ["6B"] = "a conversion to float", ["6C"] = "a conversion to double", ["76"] = "a conversion to a floating-point number",
        ["29"] = "a function pointer", ["70"] = "a copy of a struct through a reference", ["71"] = "a value behind a ref or a pointer", ["81"] = "a value behind a ref or a pointer",
        ["79"] = "a cast from object to a value type", ["A5"] = "a cast from object to a value type", ["8C"] = "a value where an object is expected (boxing)",
        ["8F"] = "the address of an entry of an array, as x[i]++ and x[i].F = … do", ["A3"] = "an entry of an array whose type is a struct", ["A4"] = "an entry of an array whose type is a struct",
        ["9B"] = "an entry of an array of nint", ["97"] = "an entry of an array of nint", ["98"] = "an entry of an array of float", ["99"] = "an entry of an array of double", ["A0"] = "an entry of an array of float", ["A1"] = "an entry of an array of double",
        ["C2"] = "__refvalue", ["C6"] = "__makeref", ["C3"] = "a check for a finite number",
        ["D0"] = "typeof, or a new array with three or more constants other than 0, false and null",
        ["D3"] = "nint or a pointer", ["D4"] = "nint or a pointer", ["D5"] = "nuint, a pointer or stackalloc", ["E0"] = "nuint, a pointer or stackalloc", ["8A"] = "nint or a pointer", ["8B"] = "nuint or a pointer",
        ["FE07"] = "the address of a virtual method for a delegate", ["FE0F"] = "stackalloc", ["FE13"] = "a volatile field", ["FE16"] = "a member called on a value whose type is a type parameter or a struct of .NET",
        ["FE17"] = "a copy of memory", ["FE18"] = "memory that is set as a whole", ["FE1A"] = "throw; without an exception", ["FE1C"] = "sizeof", ["FE1E"] = "a readonly reference",
    };

    /// <param name="reason">The reason as the extraction gives it.</param>
    /// <param name="method">The name of the method that it is about, as the extraction writes it.</param>
    /// <param name="isOwn">Whether that is the method that was asked about, and not one it calls.</param>
    public static string Of(string reason, string method, bool isOwn)
    {
        var text = Instruction().Replace(reason, " use code that the model does not describe");
        foreach (var prefix in new[] { $"The method {method} ", $"{method}: ", $"{method} " })
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                text = text[prefix.Length..];
                break;
            }
        }

        var words = Opcode().Match(text) is { Success: true } opcode ? $"uses {Constructs.GetValueOrDefault(opcode.Groups[1].Value, Behind(opcode.Groups[1].Value))}, which is outside the model"
            : text.Contains("that is not valid code", StringComparison.Ordinal) || text.Contains("token", StringComparison.Ordinal) ? Unwritten
            : text.StartsWith("has an invalid path: ", StringComparison.Ordinal) ? Path(text)
            : Plain(text);
        return isOwn ? words : $"calls {Names(method)}, which {words}";
    }

    /// <summary>The instructions that read or write behind a reference stand in two rows.</summary>
    private static string Behind(string opcode)
        => int.Parse(opcode, NumberStyles.HexNumber, CultureInfo.InvariantCulture) is (>= 0x46 and <= 0x57) or 0xDF ? "a value behind a ref or a pointer" : "an instruction";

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

    [GeneratedRegex(@"^The opcode 0x([0-9A-F]+) at IL offset [0-9]+ is outside the profile\.", RegexOptions.CultureInvariant)]
    private static partial Regex Opcode();

    [GeneratedRegex(@" \(IL offset [0-9]+\)| at IL offset [0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Offset();
}
