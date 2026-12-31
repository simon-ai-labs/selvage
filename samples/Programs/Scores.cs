using Selvage;

namespace Programs;

/// <summary>How well a customer pays, added up from many small conditions that have nothing to do with each other.</summary>
public static class Scores
{
    // 60 · Twelve branches one after the other: both sides of each meet again, so the proof does not follow 4096 paths.
    [Verify]
    public static int Rate(int orders, int years, bool company, bool insured)
    {
        Spec.Requires(orders >= 0 && years >= 0);
        Spec.Ensures((int score) => score >= 0 && score <= 100);
        Spec.Ensures((int score) => !company || score >= 10);

        var score = 0;
        if (orders > 0) score += 5;
        if (orders > 10) score += 10;
        if (orders > 100) score += 15;
        if (orders % 2 == 0) score += 1;
        if (orders % 5 == 0) score += 2;
        if (orders % 7 == 0) score += 2;
        if (years > 0) score += 5;
        if (years > 5) score += 10;
        if (years > 10) score += 20;
        if (years % 3 == 0) score += 5;
#if REFUTED
        // Broken variant: a side that adds more than the scale leaves.
        if (company) score += 16;
#else
        if (company) score += 15;
#endif
        if (insured) score += 10;
        return score;
    }
}
