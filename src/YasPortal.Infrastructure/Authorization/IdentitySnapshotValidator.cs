using YasPortal.Domain.Organization;

namespace YasPortal.Infrastructure.Authorization;

/// <summary>
/// Whether a principal's claimed identity — employee, admin flag, active position, password fingerprint — still matches
/// the database. This is the one place that check is written: it backs both the cookie's periodic
/// <c>OnValidatePrincipal</c> check (which only runs on a real HTTP request — see Program.cs) and
/// <c>SessionGuard</c>'s in-circuit check (which covers a long-lived Blazor Server session that
/// makes no further HTTP requests after the page first loads). Keeping both paths calling the same
/// method means they can never quietly drift apart and disagree about who is still valid.
/// </summary>
public static class IdentitySnapshotValidator
{
    // Still valid only if: the employee exists and is active, the admin flag is unchanged since sign-in, and (for a
    // non-admin) the position chosen at sign-in is still one of the employee's active assignments, and the password has
    // not been changed or reset since sign-in (the fingerprint in the cookie still matches).
    public static bool IsStillValid(Employee? employee, bool claimedIsAdmin, Guid? claimedPositionId, string? claimedPasswordStamp) =>
        InvalidReason(employee, claimedIsAdmin, claimedPositionId, claimedPasswordStamp) is null;

    // The same check as above, but says why in Persian when the sign-in is no longer valid (null when it is still valid).
    // The text is shown to the person in a banner, so it is written for them.
    public static string? InvalidReason(Employee? employee, bool claimedIsAdmin, Guid? claimedPositionId, string? claimedPasswordStamp)
    {
        if (employee is null || !employee.IsActive)
            return "حساب کاربری شما غیرفعال شده است.";

        if (employee.IsAdmin != claimedIsAdmin)
            return "نقش شما در سامانه تغییر کرده است.";

        if (claimedPasswordStamp != PasswordStamp.Of(employee))
            return "رمز عبور حساب شما تغییر کرده است.";

        var holdsPosition = claimedPositionId is Guid activePositionId
            && employee.Positions.Any(p => p.PositionId == activePositionId && p.IsActive);
        if (!claimedIsAdmin && !holdsPosition)
            return "سمت فعال شما تغییر کرده یا پایان یافته است.";

        return null;
    }

    // True when the cookie holds a permission the database no longer gives the person (capital letters do not matter).
    // This is the security case: the open page must stop being usable. A permission that was only added is ignored.
    public static bool AnyPermissionRemoved(IEnumerable<string> claimed, IEnumerable<string> fresh) =>
        !new HashSet<string>(claimed, StringComparer.OrdinalIgnoreCase).IsSubsetOf(new HashSet<string>(fresh, StringComparer.OrdinalIgnoreCase));
}
