using Selvage;

namespace Objects.Types;

// 1 · Class with mutable state.
public sealed class BankAccount(long balance)
{
    public long Balance { get; private set; } = balance;

    public bool TryWithdraw(long amount)
    {
        if (!MayWithdraw(Balance, amount))
            return false;
        Balance -= amount;
        return true;
    }

    [Verify]
    public static bool MayWithdraw(long balance, long amount)
    {
        Spec.Ensures((bool ok) => ok == (amount > 0L && amount <= balance));

#if REFUTED
        // Broken variant: a negative amount can be withdrawn and raises the balance.
        return amount <= balance;
#else
        return amount > 0L && amount <= balance;
#endif
    }
}
