namespace Selvage.Tests;

/// <summary>What a test expects of an extractor. Each one shows what the extractor said.</summary>
internal static class Expect
{
    /// <summary>The method has an image, covered or not.</summary>
    public static ProgramImage Image(ProgramExtraction extraction)
    {
        Accepted(extraction.Unsupported);
        return extraction.Image!;
    }

    /// <summary>The automation covers all of it as well.</summary>
    public static ProgramImage Covered(ProgramExtraction extraction)
    {
        Accepted(extraction.Unsupported ?? extraction.Uncovered);
        return extraction.Image!;
    }

    /// <param name="where">Which of several cases of a test this is.</param>
    public static void Accepted(string? refusal, string? where = null) => Assert.IsNull(refusal, where is null ? refusal : $"{where} {refusal}");

    /// <param name="reason">The part of the message that only this check writes.</param>
    public static void Refused(string reason, string? refusal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Assert.IsNotNull(refusal, "It is accepted.");
        Assert.Contains(reason, refusal);
    }

    /// <summary>For a table with both kinds of rows. No reason means that the row is accepted.</summary>
    public static void Answer(string? reason, string? refusal)
    {
        if (reason is null)
        {
            Accepted(refusal);
        }
        else
        {
            Refused(reason, refusal);
        }
    }
}
