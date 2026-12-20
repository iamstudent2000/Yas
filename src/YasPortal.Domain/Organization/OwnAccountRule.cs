namespace YasPortal.Domain.Organization;

/// <summary>What a person may not do to their own account, so nobody locks themselves out of the portal by mistake.</summary>
public static class OwnAccountRule
{
    /// <summary>
    /// A Persian reason the change is refused, or null when it is allowed. <paramref name="actorId"/> is the person making the change,
    /// <paramref name="targetId"/> the account being changed.
    /// </summary>
    public static string? Refusal(Guid? actorId, Guid targetId, bool deactivating, bool removingAdmin)
    {
        if (actorId != targetId) return null;
        if (deactivating) return "نمی‌توانید حساب خودتان را غیرفعال کنید.";
        return removingAdmin ? "نمی‌توانید دسترسی مدیر سامانه را از خودتان بردارید." : null;
    }

    /// <summary>
    /// A Persian reason the "system administrator" tick may not be changed, or null when it is allowed.
    /// Only a system administrator may make someone an administrator or take that away; a user manager who is not an administrator may not.
    /// </summary>
    public static string? AdminFlagRefusal(bool actorIsAdmin, bool currentlyAdmin, bool wantsAdmin)
    {
        if (actorIsAdmin || currentlyAdmin == wantsAdmin) return null;
        return "فقط مدیر سامانه می‌تواند مدیر سامانه تعیین کند یا بردارد.";
    }

    /// <summary>
    /// A Persian reason a password may not be changed, or null when it is allowed.
    /// The password of a system administrator can only be changed by a system administrator; otherwise a user manager
    /// could take over an administrator's account.
    /// </summary>
    public static string? PasswordResetRefusal(bool actorIsAdmin, bool targetIsAdmin)
    {
        if (actorIsAdmin || !targetIsAdmin) return null;
        return "فقط مدیر سامانه می‌تواند رمز عبور یک مدیر سامانه را تغییر دهد.";
    }

    /// <summary>
    /// A Persian reason an access change is refused, or null when it is allowed.
    /// Nobody may take the access-management right away from their own account (they could no longer undo it).
    /// </summary>
    public static string? AccessManageLossRefusal(Guid? actorId, Guid targetId, bool hadAccessManage, bool willHaveAccessManage)
    {
        if (actorId != targetId) return null;
        return hadAccessManage && !willHaveAccessManage ? "نمی‌توانید مجوز مدیریت دسترسی را از خودتان بردارید." : null;
    }
}
