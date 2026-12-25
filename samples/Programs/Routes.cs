using System;
using System.Collections.Generic;
using Selvage;

namespace Programs;

/// <summary>Whether a stop is reached by road or by rail.</summary>
public enum Way
{
    Road,
    Rail,
}

/// <summary>A stop of a route.</summary>
public sealed class Stop(string name, int minutes)
{
    public string Name { get; } = name;

    public int Minutes { get; } = minutes;
}

/// <summary>A route of a delivery with the stops in the order in which they are reached.</summary>
public sealed class Route
{
    private readonly IReadOnlyList<Stop> _reserve;

    private Route(Way way, Stop[] stops, IReadOnlyList<Stop> reserve)
    {
        Way = way;
        Stops = stops;
        _reserve = reserve;
    }

    public Way Way { get; }

    public Stop[] Stops { get; }

    // 45 · A new array of objects, and Array.Empty where there is nothing to hold.
    [Verify]
    public static Route Between(Way way, Stop from, Stop to)
    {
        Spec.Ensures((Route route) => route != null && route.Way == way && route.Stops.Length == 2 && route.Stops[0] == from && route.Stops[1] == to);

#if REFUTED
        // Broken variant: the way back.
        return new Route(way, new[] { to, from }, []);
#else
        return new Route(way, new[] { from, to }, []);
#endif
    }

    // 46 · Arrays of different length, one of them handed on as a list that is only read.
    [Verify]
    public static Route Over(Way way, Stop from, Stop? over, Stop to)
    {
        Spec.Ensures((Route route) => route.Way == way && route.Stops.Length == (over == null ? 2 : 3) && route.Stops[0] == from);

#if REFUTED
        // Broken variant: a route without a stop between has an empty place for it.
        return new Route(way, new[] { from, over!, to }, new[] { from });
#else
        return new Route(way, over is null ? new[] { from, to } : new[] { from, over, to }, new[] { from });
#endif
    }
}

/// <summary>What a delivery costs, as rows of numbers and texts.</summary>
public static class Rows
{
    // 47 · A row of numbers: the compiler stores only what is not zero.
    [Verify]
    public static long[] Split(long total, long deposit)
    {
        Spec.Requires(0 <= deposit && deposit <= total);
        Spec.Ensures((long[] row) => row.Length == 3 && row[0] == 0 && row[1] == deposit && row[1] + row[2] == total);

#if REFUTED
        // Broken variant: the deposit is not taken off.
        return new[] { 0, deposit, total };
#else
        return new[] { 0, deposit, total - deposit };
#endif
    }

    // 48 · A row that is filled step by step. An entry behind the end is an exception.
    [Verify]
    public static int[] Fill(int first, int last)
    {
        Spec.Ensures((int[] row) => row.Length == 4 && row[0] == first && row[1] == 0 && row[3] == last);

        var row = new int[4];
        row[0] = first;
#if REFUTED
        // Broken variant: one too far.
        row[4] = last;
#else
        row[3] = last;
#endif
        return row;
    }

    // 49 · A row of texts, and none without a name.
    [Verify]
    public static string[] Label(string? name)
    {
        Spec.Ensures((string[] label) => label.Length == (name == null ? 0 : 2));
        Spec.Ensures((string[] label) => name == null || (label[0] == name && label[1] == "km"));

#if REFUTED
        // Broken variant: an empty name counts as none.
        return string.IsNullOrEmpty(name) ? [] : new[] { name, "km" };
#else
        return name is null ? [] : new[] { name, "km" };
#endif
    }

    // 50 · Rows of numbers without a sign, of bool and of an enum, read again.
    [Verify]
    public static uint Total(byte weight, uint price, bool rail)
    {
        Spec.Requires(price <= 1_000_000);
        Spec.Ensures((uint total) => total == (rail ? 0 : weight) + price);

        var weights = new[] { weight, byte.MaxValue };
        var prices = new[] { price };
        var ways = new[] { Way.Road, rail ? Way.Rail : Way.Road };
        var free = new[] { ways[1] == Way.Rail, false };
#if REFUTED
        // Broken variant: the wrong entry.
        return (free[1] ? 0u : weights[0]) + prices[0];
#else
        return (free[0] ? 0u : weights[0]) + prices[0];
#endif
    }
}
