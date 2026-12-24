using System;
using System.Collections.Generic;
using Selvage;

namespace Programs;

/// <summary>A folder in a tree of folders. Nobody but its constructor writes it.</summary>
public sealed class Folder
{
    public Folder(int level, Folder? parent)
    {
        Level = level;
        Parent = parent;
    }

    public readonly int Level;
    public readonly Folder? Parent;
}

/// <summary>Where a new folder may go. The limit stands next to objects that are made once, when the first field of the class is used.</summary>
public static class Levels
{
    public static readonly int Limit = 5;
    public static readonly Folder Root = new Folder(1, null);
    private static readonly Dictionary<string, Func<int, int>> Moves = new(StringComparer.Ordinal) { ["up"] = level => level - 1, ["down"] = level => level + 1 };

    // 35 · A constant next to static readonly fields with objects.
    [Verify]
    public static int Below(int level)
    {
        Spec.Requires(level >= 1 && level <= 5);
        Spec.Ensures((int below) => below <= 5 && (below == level + 1 || below == level));

#if REFUTED
        // Broken variant: the last level has one below it.
        return level <= Limit ? level + 1 : level;
#else
        return level < Limit ? level + 1 : level;
#endif
    }

    // 36 · The object of a static readonly field: never null. What is in it is not known.
    [Verify]
    public static Folder Home(Folder? chosen, bool reset)
    {
        Spec.Ensures((Folder home) => home != null);
        Spec.Ensures((Folder home) => home == chosen || reset || chosen == null);

#if REFUTED
        // Broken variant: a reset without a chosen folder gives none.
        return reset ? chosen! : chosen ?? Root;
#else
        return reset ? Root : chosen ?? Root;
#endif
    }

    // 37 · Every use of the field gives the same object.
    [Verify]
    public static bool SameHome(bool reset)
    {
        Spec.Ensures((bool same) => same);

#if REFUTED
        // Broken variant: a reset makes a new folder instead of taking the one there is.
        return Home(null, false) == (reset ? new Folder(1, null) : Root);
#else
        return Home(null, false) == Home(Root, reset);
#endif
    }

    /// <summary>The level after a move by name.</summary>
    public static int Moved(int level, string move) => Moves.TryGetValue(move, out var by) ? by(level) : level;
}
