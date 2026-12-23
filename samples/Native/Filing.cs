using Selvage;

public static class Filing
{
    [Verify]
    public static bool MaySend(bool open, bool sameTenant,
        bool approved, bool sameVersion, bool independent)
    {
        Spec.Ensures((bool allowed) => allowed ==
            (open && sameTenant && approved && sameVersion && independent));

        if (!open || !approved || !independent)
            return false;

#if REFUTED
        // Broken variant: an approval of another version is enough.
        return sameTenant;
#else
        return sameTenant && sameVersion;
#endif
    }
}
