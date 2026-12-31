using System.Globalization;
using System.Text.RegularExpressions;

namespace Selvage.Fixtures;

// issue 199
/// <summary>Reads the text of a proof file as a stranger would, without asking the class that numbers the tokens.</summary>
internal static partial class RawTokens
{
    [GeneratedRegex(@"0x([0-9A-F]{8})(?![0-9A-F])")]
    private static partial Regex Token();

    [GeneratedRegex(@"\[(?:0x[0-9A-F]{2}(?:, )?)+\]")]
    private static partial Regex Bytes();

    /// <summary>The metadata tokens in the text, wherever they stand, that occur in none of its bodies. There must be none, unless the bodies hold a number of the range for the labels.</summary>
    public static IReadOnlyList<string> Forgotten(string lean)
    {
        var held = new HashSet<uint>();
        foreach (Match body in Bytes().Matches(lean))
        {
            var bytes = body.Value.Trim('[', ']').Split(", ").Select(b => byte.Parse(b.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
            for (var i = 0; i + 4 <= bytes.Length; i++)
            {
                held.Add(BitConverter.ToUInt32(bytes, i));
            }
        }

        return held.Any(t => t >> 24 == 0x71) ? []
            : [.. Token().Matches(lean).Select(m => m.Groups[1].Value).Where(t => uint.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture) is > 0 and < 0x70000000 and var token && !held.Contains(token)).Distinct()];
    }
}
