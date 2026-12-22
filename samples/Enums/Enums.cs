using Sizzle;

namespace Enums;

public enum Light { Red, Green, Yellow }

public enum Role { Guest, Member, Editor, Admin }

/// <summary>Values with gaps and an underlying type of 64 bits.</summary>
public enum Region : long { Unknown = 0, Europe = 100, America = 200, World = 10_000_000_000 }

public enum HttpStatus { Ok = 200, NotFound = 404, TooManyRequests = 429, ServerError = 500 }

/// <summary>
/// Rules about enums. An enum value is an integer: <c>(Light)7</c> is legal C#. Every proof here
/// therefore covers all values of the underlying type, also those without a name.
/// </summary>
public static class Rules
{
    // 1 · Enum in, enum out: the next light. A value without a name becomes red.
    [Verify]
    public static Light Next(Light current)
    {
        Spec.Ensures((Light next) => next == Light.Red || next == Light.Green || next == Light.Yellow);
        Spec.Ensures((Light next) => (next == Light.Green) == (current == Light.Red));
        Spec.Ensures((Light next) => (next == Light.Yellow) == (current == Light.Green));

        if (current == Light.Red)
            return Light.Green;
        return current == Light.Green ? Light.Yellow : Light.Red;
    }

    // 2 · Ordered values: editors and admins, but nothing above admin.
    [Verify]
    public static bool MayEdit(Role role, bool locked)
    {
        Spec.Ensures((bool r) => r == (!locked && (role == Role.Editor || role == Role.Admin)));

        return !locked && role >= Role.Editor && role <= Role.Admin;
    }

    // 3 · Enum over long decides about an amount.
    [Verify]
    public static long Shipping(Region region, long weight)
    {
        Spec.Requires(weight >= 0L && weight <= 1_000_000L);
        Spec.Ensures((long r) => region == Region.Europe ? r == checked(weight + 490L) : r >= 990L);

        if (region == Region.Europe)
            return checked(weight + 490L);
        return region == Region.World ? checked(weight + 1990L) : checked(weight + 990L);
    }

    // 4 · Conversion between enum and number.
    [Verify]
    public static HttpStatus FromCode(int code)
    {
        Spec.Ensures((HttpStatus s) => s == HttpStatus.ServerError || (int)s == code);
        Spec.Ensures((HttpStatus s) => (int)s >= 200 && (int)s <= 599);

        return code >= 200 && code <= 599 ? (HttpStatus)code : HttpStatus.ServerError;
    }

    // 5 · Retry only when it can help.
    [Verify]
    public static bool Retry(HttpStatus status, int attempt, int maximum)
    {
        Spec.Ensures((bool r) => !r || attempt < maximum);
        Spec.Ensures((bool r) => !r || (status != HttpStatus.Ok && status != HttpStatus.NotFound));

        return attempt < maximum && (status == HttpStatus.TooManyRequests || status == HttpStatus.ServerError);
    }

    // 6 · A precondition can exclude values without a name.
    [Verify]
    public static int Priority(Role role)
    {
        Spec.Requires(role >= Role.Guest && role <= Role.Admin);
        Spec.Ensures((int r) => r >= 1 && r <= 3);
        Spec.Ensures((int r) => (r == 3) == (role == Role.Admin));

        if (role == Role.Admin)
            return 3;
        return role == Role.Guest ? 1 : 2;
    }
}
