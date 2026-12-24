namespace Selvage.Evidence;

/// <summary>How far an SDK may be ahead of the pinned one, with the meaning the values have in global.json.</summary>
public enum RollForward
{
    /// <summary>A policy that cannot be read. It admits nothing.</summary>
    None,
    Patch,
    Feature,
    Minor,
    Major,
}

/// <summary>
/// What the release decision comes down to once every piece of evidence is read: decisions over numbers, truth values and states. Each is
/// proven in the build against the compiled assembly (ADR-16). Reading and comparing the evidence is not.
/// </summary>
public static class ReleaseDecisions
{
    /// <summary>The exit code of a single rule. A status without a name is an error, never a success.</summary>
    [Verify]
    public static int ExitCode(ResultStatus status)
    {
        Spec.Ensures((int r) => r == (status == ResultStatus.Proven ? 0 : status == ResultStatus.Refuted ? 2
            : status == ResultStatus.Unknown || status == ResultStatus.Unsupported ? 3 : 4));

        return status switch
        {
            ResultStatus.Proven => ExitCodes.Fulfilled,
            ResultStatus.Refuted => ExitCodes.Refuted,
            ResultStatus.Unknown or ResultStatus.Unsupported => ExitCodes.Open,
            _ => ExitCodes.TechnicalError,
        };
    }

    /// <summary>The exit code of two results together: 4 before 2 before 3 before 0.</summary>
    [Verify]
    public static int Worse(int first, int second)
    {
        Spec.Requires((first == 0 || first == 2 || first == 3 || first == 4) && (second == 0 || second == 2 || second == 3 || second == 4));
        Spec.Ensures((int r) => r == (first == 4 || second == 4 ? 4 : first == 2 || second == 2 ? 2 : first == 3 || second == 3 ? 3 : 0));

        return Rank(second) > Rank(first) ? second : first;
    }

    /// <summary>The precedence of an exit code; a higher one wins.</summary>
    [Verify]
    internal static int Rank(int code)
    {
        Spec.Ensures((int r) => r == (code == 4 ? 3 : code == 2 ? 2 : code == 3 ? 1 : 0));

        return code switch { ExitCodes.TechnicalError => 3, ExitCodes.Refuted => 2, ExitCodes.Open => 1, _ => 0 };
    }

    /// <summary>Whether the delivery may be released: no error anywhere, at least one rule, and every one of them proven.</summary>
    [Verify]
    public static bool Releases(int exitCode, int rules, int proven)
    {
        Spec.Ensures((bool r) => r == (exitCode == 0 && rules >= 1 && proven == rules));

        return exitCode == ExitCodes.Fulfilled && rules > 0 && proven == rules;
    }

    /// <summary>Whether a recorded failure may carry the status: one of the three without a verdict. Above all "proven" is no failure.</summary>
    [Verify]
    public static bool IsWithoutVerdict(ResultStatus status)
    {
        Spec.Ensures((bool r) => r == (status == ResultStatus.Error || status == ResultStatus.Unknown || status == ResultStatus.Unsupported));

        return status is ResultStatus.Error or ResultStatus.Unknown or ResultStatus.Unsupported;
    }

    /// <summary>
    /// Whether an input that the precondition admits was run on the DLL. A generated rule without examples needs one of the inputs tried;
    /// any other rule needs one of its own examples confirmed.
    /// </summary>
    [Verify]
    public static bool IsInhabited(bool automated, int examples, int inDomain, int confirmed)
    {
        Spec.Ensures((bool r) => r == (automated && examples == 0 ? inDomain >= 1 : confirmed >= 1));

        return automated && examples == 0 ? inDomain > 0 : confirmed > 0;
    }

    /// <summary>Whether the proven level is at least the required one.</summary>
    [Verify]
    public static bool Reaches(EvidenceLevel proven, EvidenceLevel required)
    {
        Spec.Ensures((bool r) => r == (proven >= required));

        return !(proven < required);
    }

    /// <summary>Whether an SDK that is not the pinned one counts as well. Only a newer one can.</summary>
    /// <param name="sameBand">Whether the feature band is the same, the hundreds of the third number.</param>
    [Verify]
    public static bool Admits(RollForward policy, bool older, bool sameMajor, bool sameMinor, bool sameBand)
    {
        Spec.Ensures((bool r) => r == (!older && (policy == RollForward.Major || (policy == RollForward.Minor && sameMajor)
            || (policy == RollForward.Feature && sameMajor && sameMinor) || (policy == RollForward.Patch && sameMajor && sameMinor && sameBand))));

        return !older && policy switch
        {
            RollForward.Patch => sameMajor && sameMinor && sameBand,
            RollForward.Feature => sameMajor && sameMinor,
            RollForward.Minor => sameMajor,
            RollForward.Major => true,
            _ => false,
        };
    }

    /// <summary>Whether two SDK versions of the same minor version are of one feature band.</summary>
    [Verify]
    public static bool IsSameBand(int first, int second)
    {
        Spec.Requires(first >= 0 && second >= 0);
        Spec.Ensures((bool r) => r == (first / 100 == second / 100));

        return first / 100 == second / 100;
    }

    /// <summary>Whether the evidence says consistently where its proof comes from: a fresh one names no earlier run, any other one does.</summary>
    [Verify]
    public static bool IsOriginStated(bool fresh, bool namesEarlierRun)
    {
        Spec.Ensures((bool r) => r == (fresh != namesEarlierRun));

        return fresh != namesEarlierRun;
    }
}
