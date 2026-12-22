namespace Objects.Types;

public sealed class MuseumTicket(int age) : Ticket(age)
{
    public override int Price => ByAge(Age, child: 0, adult: 15, senior: 10);
}
