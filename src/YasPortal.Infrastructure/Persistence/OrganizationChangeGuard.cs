using Microsoft.EntityFrameworkCore;

namespace YasPortal.Infrastructure.Persistence;

/// <summary>Rules for switching an organisation off. Nothing here changes data.</summary>
public static class OrganizationChangeGuard
{
    /// <summary>
    /// A Persian reason the organisation may not be deactivated, or null when it may.
    /// It is refused while any employee or any position still belongs to it, so nobody is left in an inactive organisation.
    /// </summary>
    public static async Task<string?> DeactivationProblemAsync(ApplicationDbContext db, Guid organizationId, CancellationToken ct = default)
    {
        if (await db.Employees.AnyAsync(x => x.OrganizationId == organizationId, ct))
            return "این سازمان دارای کارمند است و قابل غیرفعال‌سازی نیست.";

        if (await db.Positions.AnyAsync(x => x.OrganizationId == organizationId, ct))
            return "این سازمان دارای سمت است و قابل غیرفعال‌سازی نیست.";

        return null;
    }
}
