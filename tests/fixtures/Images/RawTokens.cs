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

    [GeneratedRegex(@"^namespace Portable\n.*?^end Portable\n", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Portable();

    [GeneratedRegex(@"\(r := \.of \[.*?\]")]
    private static partial Regex Exchanges();

    /// <summary>The tokens in the tables that do not count the rows of their table from 1 on without a gap, as only the numbers of the program do.</summary>
    private static IEnumerable<string> Uncounted(string part)
        => Token().Matches(Bytes().Replace(part, "")).Select(m => uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).Where(t => t is > 0 and < 0x70000000).Distinct()
            .GroupBy(t => t >> 24).Where(g => Named(part, g.Key).Concat(g).Distinct().Order().Select((t, i) => t == (g.Key << 24) + (uint)i + 1).Contains(false)).SelectMany(g => g).Select(t => t.ToString("X8", CultureInfo.InvariantCulture));

    /// <summary>What the bodies may name of a table without an entry for it: only a few of the bytes that look like it do, so only those with a low row count.</summary>
    private static IEnumerable<uint> Named(string part, uint table)
        => Bytes().Matches(part).SelectMany(m => Windows(m.Value)).Where(t => t >> 24 == table && (t & 0xFFFFFF) is > 0 and < 256);

    private static IEnumerable<uint> Windows(string body)
    {
        var bytes = body.Trim('[', ']').Split(", ").Select(b => byte.Parse(b.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        return Enumerable.Range(0, Math.Max(0, bytes.Length - 3)).Select(i => BitConverter.ToUInt32(bytes, i));
    }

    /// <summary>The metadata tokens in the text, wherever they stand, that occur in none of its bodies. There must be none, unless the bodies hold a number of the range for the labels.</summary>
    public static IReadOnlyList<string> Forgotten(string lean)
    {
        // issue 200: the program without tokens has numbers instead, and the exchanges between the two parts name both.
        if (Portable().Match(lean) is { Success: true } part)
        {
            return [.. Uncounted(part.Value), .. Forgotten(Exchanges().Replace(lean.Remove(part.Index, part.Length), ""))];
        }

        var held = new HashSet<uint>();
        held.UnionWith(Bytes().Matches(lean).SelectMany(m => Windows(m.Value)));

        return held.Any(t => t >> 24 == 0x71) ? []
            : [.. Token().Matches(lean).Select(m => m.Groups[1].Value).Where(t => uint.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture) is > 0 and < 0x70000000 and var token && !held.Contains(token)).Distinct()];
    }
}
