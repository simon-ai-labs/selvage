using Selvage;

namespace Enums;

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

#if REFUTED
        // Broken variant: yellow is skipped.
        return current == Light.Red ? Light.Green : Light.Red;
#else
        if (current == Light.Red)
            return Light.Green;
        return current == Light.Green ? Light.Yellow : Light.Red;
#endif
    }

    // 2 · Ordered values: editors and admins, but nothing above admin.
    [Verify]
    public static bool MayEdit(Role role, bool locked)
    {
        Spec.Ensures((bool r) => r == (!locked && (role == Role.Editor || role == Role.Admin)));

#if REFUTED
        // Broken variant: the upper bound is missing, so (Role)4, a value without a name, may edit.
        return !locked && role >= Role.Editor;
#else
        return !locked && role >= Role.Editor && role <= Role.Admin;
#endif
    }

    // 3 · Enum over long decides about an amount.
    [Verify]
    public static long Shipping(Region region, long weight)
    {
        Spec.Requires(weight >= 0L && weight <= 1_000_000L);
        Spec.Ensures((long r) => region == Region.Europe ? r == checked(weight + 490L) : r >= 990L);

#if REFUTED
        // Broken variant: outside Europe the surcharge is missing.
        return region == Region.Europe ? checked(weight + 490L) : weight;
#else
        if (region == Region.Europe)
            return checked(weight + 490L);
        return region == Region.World ? checked(weight + 1990L) : checked(weight + 990L);
#endif
    }

    // 4 · Conversion between enum and number.
    [Verify]
    public static HttpStatus FromCode(int code)
    {
        Spec.Ensures((HttpStatus s) => s == HttpStatus.ServerError || (int)s == code);
        Spec.Ensures((HttpStatus s) => (int)s >= 200 && (int)s <= 599);

#if REFUTED
        // Broken variant: any number becomes a status.
        return (HttpStatus)code;
#else
        return code >= 200 && code <= 599 ? (HttpStatus)code : HttpStatus.ServerError;
#endif
    }

    // 5 · Retry only when it can help.
    [Verify]
    public static bool Retry(HttpStatus status, int attempt, int maximum)
    {
        Spec.Ensures((bool r) => !r || attempt < maximum);
        Spec.Ensures((bool r) => !r || (status != HttpStatus.Ok && status != HttpStatus.NotFound));

#if REFUTED
        // Broken variant: one attempt too many.
        return attempt <= maximum && (status == HttpStatus.TooManyRequests || status == HttpStatus.ServerError);
#else
        return attempt < maximum && (status == HttpStatus.TooManyRequests || status == HttpStatus.ServerError);
#endif
    }

    // 6 · A precondition can exclude values without a name.
    [Verify]
    public static int Priority(Role role)
    {
        Spec.Requires(role >= Role.Guest && role <= Role.Admin);
        Spec.Ensures((int r) => r >= 1 && r <= 3);
        Spec.Ensures((int r) => (r == 3) == (role == Role.Admin));

#if REFUTED
        // Broken variant: editors get the priority of admins.
        if (role >= Role.Editor)
            return 3;
        return role == Role.Guest ? 1 : 2;
#else
        if (role == Role.Admin)
            return 3;
        return role == Role.Guest ? 1 : 2;
#endif
    }
}
