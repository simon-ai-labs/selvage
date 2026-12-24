using System;
using Selvage;

namespace Programs;

/// <summary>A support ticket. Its texts are compared, never taken apart.</summary>
public sealed class Ticket
{
    public string? Owner { get; private set; }

    // 21 · A string that is compared with literals.
    [Verify]
    public static int Priority(string? label)
    {
        Spec.Ensures((int p) => p == (label == "outage" ? 1 : label == "question" ? 3 : 2));

        return label switch
        {
            "outage" => 1,
#if REFUTED
            // Broken variant: a typing error in the literal.
            "questions" => 3,
#else
            "question" => 3,
#endif
            _ => 2,
        };
    }

    // 22 · A string that is stored: only a ticket without an owner can be taken.
    [Verify]
    public bool Take(string who)
    {
        Spec.Requires(who != null);
        Spec.Ensures((bool taken) => Owner == (Spec.Old(Owner) ?? who));
        Spec.Ensures((bool taken) => taken == (Spec.Old(Owner) == null || Spec.Old(Owner) == who));

        if (string.IsNullOrEmpty(Owner))
        {
#if REFUTED
            // Broken variant: an empty name counts as none.
            Owner = who;
#else
            Owner ??= who;
#endif
        }

        return string.Equals(Owner, who, StringComparison.Ordinal);
    }
}
