using Selvage;

namespace Objects.Functions;

// 15 · Nullable value: a setting that may be missing.
public sealed class Settings
{
    public int? Timeout { get; init; }

    public int EffectiveTimeout => OrDefault(Timeout.HasValue, Timeout.GetValueOrDefault(), fallback: 30);

    [Verify]
    public static int OrDefault(bool present, int value, int fallback)
    {
        Spec.Requires(fallback > 0);
        Spec.Ensures((int r) => r > 0);
        Spec.Ensures((int r) => present && value > 0 ? r == value : r == fallback);

#if REFUTED
        // Broken variant: a present value of 0 or less is used.
        return present ? value : fallback;
#else
        return present && value > 0 ? value : fallback;
#endif
    }
}
