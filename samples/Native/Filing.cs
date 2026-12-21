using Sizzle;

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

        return sameTenant && sameVersion;
    }
}
