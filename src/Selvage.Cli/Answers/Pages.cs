namespace Selvage.Cli.Answers;

/// <summary>Cuts a list into pages. The answer names the total, so nothing is left out in silence.</summary>
internal static class Pages
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 500;

    public static int Limit(Arguments a)
        => a.Single(OptionNames.Limit) is not { } text ? DefaultLimit
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit is >= 1 and <= MaxLimit ? limit
            : throw new UsageException($"--limit expects a number from 1 to {MaxLimit}: '{text}'.");

    /// <summary>
    /// The page behind the cursor and the cursor behind the page. A cursor belongs to one list: with a list that changed in between, entries would be left out or come twice, so it is refused.
    /// </summary>
    public static (int Start, IReadOnlyList<T> Page, string? Cursor) Cut<T>(IReadOnlyList<T> all, string? cursor, int limit)
    {
        var identity = Hashing.Sha256Hex(EvidenceJson.Write(all))[..16];
        var start = 0;
        if (cursor is not null)
        {
            var parts = cursor.Split('-');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out start) || start == 0 || start >= all.Count || parts[1] != identity)
            {
                throw new UsageException($"The cursor '{cursor}' is not one of this list. The project or the filters have changed; begin again without --cursor.");
            }
        }

        var end = Math.Min(all.Count, start + limit);
        return (start, [.. all.Skip(start).Take(limit)], end < all.Count ? end.ToString(CultureInfo.InvariantCulture) + "-" + identity : null);
    }
}
