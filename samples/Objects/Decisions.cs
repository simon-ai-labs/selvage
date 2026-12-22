using System;
using Sizzle;

namespace Objects.Decisions;

// 22 · Permissions of a user object: truth values only.
public sealed record User(bool IsAdmin, bool IsLocked)
{
    public bool CanEdit(bool ownsDocument) => MayEdit(IsAdmin, ownsDocument, IsLocked);

    [Verify]
    public static bool MayEdit(bool admin, bool owner, bool locked)
    {
        Spec.Ensures((bool r) => !locked || !r);
        Spec.Ensures((bool r) => locked || r == (admin || owner));

        return !locked && (admin || owner);
    }
}

// 23 · Majority of three votes.
public sealed class Jury(Func<string, bool> first, Func<string, bool> second, Func<string, bool> third)
{
    public bool Accepts(string entry) => Majority(first(entry), second(entry), third(entry));

    [Verify]
    public static bool Majority(bool a, bool b, bool c)
    {
        Spec.Ensures((bool r) => r == ((a && b) || (a && c) || (b && c)));

        return a ? b || c : b && c;
    }
}

// 24 · Parity bit with exclusive or.
public readonly struct Packet(bool a, bool b, bool c, bool parity)
{
    public bool IsIntact => Odd(a, b, c) == parity;

    [Verify]
    public static bool Odd(bool a, bool b, bool c)
    {
        Spec.Ensures((bool r) => r == ((a != b) != c));

        return a ^ b ^ c;
    }
}

// 25 · Builder that checks a password policy.
public sealed class PasswordBuilder
{
    private string _text = "";

    public PasswordBuilder Append(string part)
    {
        _text += part;
        return this;
    }

    public string? Build()
        => Strong(_text.Length, _text.AsSpan().ContainsAnyInRange('0', '9'), _text.AsSpan().ContainsAnyInRange('A', 'Z')) ? _text : null;

    /// <summary>Long passwords pass; shorter ones need a digit and a capital letter.</summary>
    [Verify]
    public static bool Strong(int length, bool digit, bool capital)
    {
        Spec.Requires(length >= 0);
        Spec.Ensures((bool r) => !r || length >= 10);
        Spec.Ensures((bool r) => length < 16 || r);

        if (length >= 16)
            return true;
        return length >= 10 && digit && capital;
    }
}

// 26 · Game character that takes damage.
public sealed class Hero
{
    public int Health { get; private set; } = 100;

    public bool IsAlive => Health > 0;

    public void Hit(int damage, bool shield) => Health = shield ? Health : AfterHit(Health, damage);

    [Verify]
    public static int AfterHit(int health, int damage)
    {
        Spec.Requires(health >= 0 && damage >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= health);
        Spec.Ensures((int r) => damage < health ? r == checked(health - damage) : r == 0);

        return damage < health ? checked(health - damage) : 0;
    }
}

// 27 · Lift that moves one floor at a time.
public sealed class Lift
{
    public int Floor { get; private set; }

    public void MoveTo(int target)
    {
        while (Floor != target)
            Floor = Step(Floor, target);
    }

    [Verify]
    public static int Step(int floor, int target)
    {
        Spec.Ensures((int r) => floor == target ? r == floor : (floor < target ? r == checked(floor + 1) : r == checked(floor - 1)));

        if (floor == target)
            return floor;
        return floor < target ? checked(floor + 1) : checked(floor - 1);
    }
}
