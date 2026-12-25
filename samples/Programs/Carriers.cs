using System;
using Selvage;

namespace Programs;

public enum Zone
{
    Near,
    Far,
    Abroad,
}

/// <summary>A tariff of a carrier. Not every one of them belongs to a zone.</summary>
public sealed class Tariff
{
    public string Name { get; private set; } = "";
    public Zone? Zone { get; private set; }
}

/// <summary>A consignment that is charged by a tariff.</summary>
public sealed class Consignment(Tariff tariff)
{
    public Tariff Tariff { get; } = tariff;

    // 51 · A getter that throws for a missing value. The text of the exception is read from the object that has none.
    public Zone Zone
    {
        [Verify]
        get
        {
            Spec.Requires(Tariff != null);
            Spec.Throws<InvalidOperationException>(Tariff.Zone == null);
            Spec.Ensures((Zone zone) => zone == Tariff.Zone);

#if REFUTED
            // Broken variant: the first zone is taken for none.
            var zone = Tariff.Zone.GetValueOrDefault();
            return zone != Zone.Near ? zone : throw new InvalidOperationException(Tariff.Name);
#else
            return Tariff.Zone ?? throw new InvalidOperationException(Tariff.Name);
#endif
        }
    }
}
