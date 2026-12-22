namespace Objects.Types;

public sealed class CinemaTicket(int age) : Ticket(age)
{
    public override int Price => ByAge(Age, child: 6, adult: 12, senior: 8);
}
