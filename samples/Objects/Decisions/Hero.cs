using Selvage;

namespace Objects.Decisions;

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

#if REFUTED
        // Broken variant: health becomes negative.
        return checked(health - damage);
#else
        return damage < health ? checked(health - damage) : 0;
#endif
    }
}
