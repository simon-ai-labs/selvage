using System;
using Selvage;

namespace Objects.Decisions;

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
#if REFUTED
        // Broken variant: the minimum length is forgotten.
        return digit && capital;
#else
        return length >= 10 && digit && capital;
#endif
    }
}
