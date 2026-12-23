using Selvage;

namespace Programs;

/// <summary>Instance methods that read and change the fields of their object.</summary>
public sealed class Account
{
    private long _balance;
    private bool _locked;

    public Account(long balance) => _balance = balance;

    public long Limit { get; init; }

    // 5 · Reading a field and a property.
    [Verify]
    public bool MayWithdraw(long amount)
    {
        Spec.Requires(_balance >= 0L && _balance <= 1_000_000_000L && Limit >= 0L && Limit <= 1_000_000L);
        Spec.Ensures((bool ok) => ok == (!_locked && amount > 0L && amount <= checked(_balance + Limit)));

#if REFUTED
        // Broken variant: a negative amount may be withdrawn.
        return !_locked && amount <= checked(_balance + Limit);
#else
        return !_locked && amount > 0L && amount <= checked(_balance + Limit);
#endif
    }

    // 6 · Changing a field; Spec.Old is its value before the call.
    [Verify]
    public bool TryWithdraw(long amount)
    {
        Spec.Requires(_balance >= 0L);
        Spec.Ensures((bool done) => done == (amount > 0L && amount <= Spec.Old(_balance)));
        Spec.Ensures((bool done) => _balance == (done ? checked(Spec.Old(_balance) - amount) : Spec.Old(_balance)));
        Spec.Ensures((bool done) => _balance >= 0L);

        if (amount <= 0L || amount > _balance)
            return false;
#if REFUTED
        // Broken variant: the amount is added.
        _balance = unchecked(_balance + amount);
#else
        _balance -= amount;
#endif
        return true;
    }

    // 7 · Nothing is returned: the rule is about what the call leaves behind.
    [Verify]
    public void Lock()
    {
        Spec.Ensures(() => _locked && _balance == Spec.Old(_balance));

#if REFUTED
        // Broken variant: locking also empties the account.
        _balance = 0L;
#endif
        _locked = true;
    }

    // 8 · Two objects, which can be the same one.
    [Verify]
    public void MoveTo(Account other, long amount)
    {
        Spec.Requires(other != null && other != this);
        Spec.Requires(amount >= 0L && amount <= _balance && _balance <= 1_000_000L && other!._balance >= 0L && other._balance <= 1_000_000L);
        Spec.Ensures(() => checked(_balance + other._balance) == checked(Spec.Old(_balance) + Spec.Old(other._balance)));
        Spec.Ensures(() => other._balance == checked(Spec.Old(other._balance) + amount));

#if REFUTED
        // Broken variant: the amount is booked, but not taken away here.
        other._balance = checked(other._balance + amount);
#else
        _balance = checked(_balance - amount);
        other._balance = checked(other._balance + amount);
#endif
    }
}
