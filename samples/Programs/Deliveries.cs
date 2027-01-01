using System;
using Selvage;

namespace Programs;

/// <summary>Deliveries of a shop. Their codes are measured and sorted by many texts.</summary>
public static class Deliveries
{
    // 32 · A switch over many strings: the compiler sorts them by their length and by single characters.
    [Verify]
    public static int Days(string? service)
    {
        Spec.Ensures((int days) => days == (service == "now" ? 0 : service == "express" ? 1 : service == "standard" || service == "regular" ? 3
            : service == "economy" || service == "freight" ? 7 : service == "island" ? 10 : 5));

        return service switch
        {
            "now" => 0,
            "express" => 1,
            "standard" => 3,
            "regular" => 3,
            "economy" => 7,
#if REFUTED
            // Broken variant: a typing error in one of many texts.
            "frieght" => 7,
#else
            "freight" => 7,
#endif
            "island" => 10,
            _ => 5,
        };
    }

    // 33 · A string that is measured: a code has eight characters and starts with a P.
    [Verify]
    public static bool IsCode(string? code)
    {
        Spec.Ensures((bool good) => !good || (code != null && code.Length == 8));

#if REFUTED
        // Broken variant: the length is only bounded.
        return code != null && code.Length >= 8 && code[0] == 'P';
#else
        return code != null && code.Length == 8 && code[0] == 'P';
#endif
    }

    // 35 · One question after the other, some of them in a method of its own: the ways through each question meet again.
    [Verify]
    public static bool CanTrack(string? carrier)
    {
        Spec.Ensures((bool can) => can == (carrier == "dhl" || carrier == "ups" || carrier == "dpd" || carrier == "gls" || carrier == "fedex"
            || carrier == "royal mail" || carrier == "la poste" || carrier == "post"));

#if REFUTED
        // Broken variant: one of the texts is missing.
        return carrier == "dhl" || carrier == "ups" || carrier == "dpd" || carrier == "fedex" || IsPost(carrier);
#else
        return carrier == "dhl" || carrier == "ups" || carrier == "dpd" || carrier == "gls" || carrier == "fedex" || IsPost(carrier);
#endif
    }

    // 61 · The start and the end of a text; between them stand at least two characters.
    [Verify]
    public static bool IsLabel(string? label)
    {
        Spec.Ensures((bool ok) => !ok || (label != null && label.Length >= 9));
        Spec.Ensures((bool ok) => label != "PKG-17-DE" || ok);
        Spec.Ensures((bool ok) => label != "PKG-17-AT" || !ok);

#if REFUTED
        // Broken variant: the length is not looked at.
        return label != null && label.StartsWith("PKG-", StringComparison.Ordinal) && label.EndsWith("-DE", StringComparison.Ordinal);
#else
        return label != null && label.Length >= 9 && label.StartsWith("PKG-", StringComparison.Ordinal) && label.EndsWith("-DE", StringComparison.Ordinal);
#endif
    }

    private static bool IsPost(string? carrier) => carrier == "royal mail" || carrier == "la poste" || carrier == "post";
}
