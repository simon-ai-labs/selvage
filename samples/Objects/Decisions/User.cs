using Selvage;

namespace Objects.Decisions;

// 22 · Permissions of a user object: truth values only.
public sealed record User(bool IsAdmin, bool IsLocked)
{
    public bool CanEdit(bool ownsDocument) => MayEdit(IsAdmin, ownsDocument, IsLocked);

    [Verify]
    public static bool MayEdit(bool admin, bool owner, bool locked)
    {
        Spec.Ensures((bool r) => !locked || !r);
        Spec.Ensures((bool r) => locked || r == (admin || owner));

#if REFUTED
        // Broken variant: a locked admin may still edit.
        return admin || (owner && !locked);
#else
        return !locked && (admin || owner);
#endif
    }
}
