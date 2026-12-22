using System;
using System.Collections.Generic;
using Sizzle;

// Thirty examples in ordinary object-oriented and functional C#. In each one the decision is a static
// method with [Verify]; that method is proven. The object, lambda or collection around it calls the
// proven method but is not proven itself: Sizzle's CIL model contains no objects and no calls.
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

        return amount > 0L && amount <= balance;
    }
}

// 2 · Record with an operator.
public sealed record Money(long Cents)
{
    public static Money operator +(Money a, Money b) => new(Add(a.Cents, b.Cents));

    [Verify]
    public static long Add(long a, long b)
    {
        Spec.Requires(a >= 0L && a <= 1_000_000_000L && b >= 0L && b <= 1_000_000_000L);
        Spec.Ensures((long r) => r == checked(a + b) && r >= a && r >= b);

        return checked(a + b);
    }
}

// 3 · Readonly record struct that normalises its value.
public readonly record struct Percentage
{
    public int Value { get; }

    public Percentage(int value) => Value = Normalise(value);

    [Verify]
    public static int Normalise(int value)
    {
        Spec.Ensures((int r) => r >= 0 && r <= 100);
        Spec.Ensures((int r) => value < 0 || value > 100 || r == value);

        if (value < 0)
            return 0;
        return value > 100 ? 100 : value;
    }
}

// 4 · Constructor that rejects invalid objects with an exception.
public sealed class Month
{
    public int Number { get; }

    public Month(int number)
        => Number = IsValid(number) ? number : throw new ArgumentOutOfRangeException(nameof(number));

    [Verify]
    public static bool IsValid(int number)
    {
        Spec.Ensures((bool ok) => ok == (number >= 1 && number <= 12));

        return number >= 1 && number <= 12;
    }
}

// 5 · Interface with a static method and two implementations.
public interface IShipping
{
    long Price(long orderValue);

    [Verify]
    static long FreeAbove(long orderValue, long limit, long fee)
    {
        Spec.Requires(fee >= 0L);
        Spec.Ensures((long r) => orderValue >= limit ? r == 0L : r == fee);

        return orderValue >= limit ? 0L : fee;
    }
}

public sealed class Standard : IShipping
{
    public long Price(long orderValue) => IShipping.FreeAbove(orderValue, limit: 50_00L, fee: 4_90L);
}

public sealed class Express : IShipping
{
    public long Price(long orderValue) => IShipping.FreeAbove(orderValue, limit: 200_00L, fee: 12_90L);
}

// 6 · Abstract base class with overrides.
public abstract class Ticket(int age)
{
    protected int Age { get; } = age;

    public abstract int Price { get; }

    [Verify]
    public static int ByAge(int age, int child, int adult, int senior)
    {
        Spec.Requires(age >= 0);
        Spec.Ensures((int r) => age < 14 ? r == child : (age >= 65 ? r == senior : r == adult));

        if (age < 14)
            return child;
        return age >= 65 ? senior : adult;
    }
}

public sealed class CinemaTicket(int age) : Ticket(age)
{
    public override int Price => ByAge(Age, child: 6, adult: 12, senior: 8);
}

public sealed class MuseumTicket(int age) : Ticket(age)
{
    public override int Price => ByAge(Age, child: 0, adult: 15, senior: 10);
}

// 7 · Comparer object, for example for List<T>.Sort.
public sealed record Player(string Name, int Score);

public sealed class ByScore : IComparer<Player>
{
    public int Compare(Player? x, Player? y) => Order(x?.Score ?? 0, y?.Score ?? 0);

    [Verify]
    public static int Order(int a, int b)
    {
        Spec.Ensures((int r) => (r == -1) == (a < b) && (r == 1) == (a > b) && (r == 0) == (a == b));

        if (a < b)
            return -1;
        return a > b ? 1 : 0;
    }
}

// 8 · Nested class with an indexer.
public sealed class Chess
{
    public sealed class Board
    {
        private readonly char[,] _fields = new char[8, 8];

        public char this[int row, int column]
        {
            get => Inside(row, column) ? _fields[row, column] : '#';
            set
            {
                if (Inside(row, column))
                    _fields[row, column] = value;
            }
        }

        [Verify]
        internal static bool Inside(int row, int column)
        {
            Spec.Ensures((bool ok) => ok == (row >= 0 && row < 8 && column >= 0 && column < 8));

            return row >= 0 && row < 8 && column >= 0 && column < 8;
        }
    }
}
