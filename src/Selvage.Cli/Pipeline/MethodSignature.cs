namespace Selvage.Cli.Pipeline;

/// <summary>A canonical signature and the token of a method as text, read back.</summary>
public static class MethodSignature
{
    /// <summary>
    /// Splits a canonical signature of the released profile. A name from <paramref name="enums"/>, the
    /// enums the DLL declares, stands for the underlying type it has there.
    /// </summary>
    public static (IReadOnlyList<IrType>? Parameters, IrType Returns, string DeclaringType, string Method) Parse(string signature,
        IReadOnlyDictionary<string, EnumFact>? enums = null)
    {
        var space = signature.IndexOf(' ');
        var separator = signature.IndexOf("::", StringComparison.Ordinal);
        var open = signature.IndexOf('(');
        if (space < 0 || separator < space || open < separator || !signature.EndsWith(')'))
        {
            return (null, IrType.Bool, "", "");
        }

        IrType? Map(string name) => (enums is not null && enums.TryGetValue(name, out var fact) ? fact.Underlying : name) switch
        {
            "System.Boolean" => IrType.Bool,
            "System.Single" => IrType.Single,
            "System.Double" => IrType.Double,
            "System.Numerics.BigInteger" => IrType.BigInteger,
            "System.Decimal" => IrType.Decimal,
            var integer => IrNumbers.Parse(integer)?.Type(),
        };
        var returns = Map(signature[..space]);
        var inner = signature[(open + 1)..^1];
        var parameters = inner.Length == 0 ? [] : inner.Split(',').Select(Map).ToList();
        if (returns is null || parameters.Any(p => p is null))
        {
            return (null, IrType.Bool, "", "");
        }

        return (parameters.Select(p => p!.Value).ToList(), returns.Value, signature[(space + 1)..separator], signature[(separator + 2)..open]);
    }

    internal static int Token(SubjectIdentity subject)
        => int.Parse(subject.MethodToken.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
}
