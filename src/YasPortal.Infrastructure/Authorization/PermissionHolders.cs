using Microsoft.EntityFrameworkCore;
using YasPortal.Application.Authorization;
using YasPortal.Infrastructure.Persistence;

namespace YasPortal.Infrastructure.Authorization;

// One person who really holds a permission, and how (directly, through a group, or through the matching Manage permission).
// PositionName is empty for a system administrator, because administrators hold no position.
public sealed record PermissionHolder(Guid EmployeeId, string FullName, string Username, bool IsAdmin, string PositionName, string Via);

// Answers "who holds this permission?" with the same rules the sign-in uses (see PermissionSnapshot):
// - an administrator holds what was given to the account directly or through a group;
// - everyone else holds what was given to a position they currently hold, directly or through a group;
// - inactive people and ended position assignments do not count;
// - the Manage permission of an area also gives its View permission.
public static class PermissionHolders
{
    // The people holding the permission, one row per person and position, with all the ways they hold it in one text.
    public static async Task<List<PermissionHolder>> ListAsync(ApplicationDbContext db, Guid permissionId, CancellationToken ct = default)
    {
        var code = await db.Permissions.AsNoTracking().Where(x => x.Id == permissionId).Select(x => x.Code).SingleOrDefaultAsync(ct);
        if (code is null)
            return [];

        // The permission itself, plus its Manage permission when it is a View permission.
        var manageCode = PermissionCatalog.ManageFor(code);
        var wanted = await db.Permissions.AsNoTracking().Where(x => x.Code == code || x.Code == manageCode).Select(x => x.Id).ToListAsync(ct);
        var groups = await db.PermissionGroupPermissions.AsNoTracking().Where(x => wanted.Contains(x.PermissionId))
            .Select(x => new { x.GroupId, x.PermissionId, GroupName = x.Group.Name }).ToListAsync(ct);
        var groupIds = groups.Select(x => x.GroupId).Distinct().ToList();

        // How the person got it, in words: directly or through a group, and a note when it came from the Manage permission.
        string Note(Guid grantedPermissionId) => grantedPermissionId == permissionId ? "" : " (از طریق مجوز مدیریت)";
        IEnumerable<string> GroupVias(Guid groupId) => groups.Where(x => x.GroupId == groupId).Select(x => "گروه «" + x.GroupName + "»" + Note(x.PermissionId));

        var rows = new List<PermissionHolder>();

        // Everyone else: grants made to a position the person still holds.
        var positionDirect = await db.UserPositionPermissions.AsNoTracking()
            .Where(x => wanted.Contains(x.PermissionId) && x.Employee.IsActive && !x.Employee.IsAdmin
                && db.EmployeePositions.Any(p => p.EmployeeId == x.EmployeeId && p.PositionId == x.PositionId && p.EndedAt == null))
            .Select(x => new { x.EmployeeId, x.Employee.FullName, x.Employee.Username, PositionName = x.Position.Name, x.PermissionId }).ToListAsync(ct);
        rows.AddRange(positionDirect.Select(x => new PermissionHolder(x.EmployeeId, x.FullName, x.Username, false, x.PositionName, "مستقیم" + Note(x.PermissionId))));

        var positionGroups = await db.UserPositionPermissionGroups.AsNoTracking()
            .Where(x => groupIds.Contains(x.GroupId) && x.Employee.IsActive && !x.Employee.IsAdmin
                && db.EmployeePositions.Any(p => p.EmployeeId == x.EmployeeId && p.PositionId == x.PositionId && p.EndedAt == null))
            .Select(x => new { x.EmployeeId, x.Employee.FullName, x.Employee.Username, PositionName = x.Position.Name, x.GroupId }).ToListAsync(ct);
        foreach (var x in positionGroups)
            rows.AddRange(GroupVias(x.GroupId).Select(via => new PermissionHolder(x.EmployeeId, x.FullName, x.Username, false, x.PositionName, via)));

        // System administrators: grants made to the account itself.
        var adminDirect = await db.EmployeePermissions.AsNoTracking()
            .Where(x => wanted.Contains(x.PermissionId) && x.Employee.IsActive && x.Employee.IsAdmin)
            .Select(x => new { x.EmployeeId, x.Employee.FullName, x.Employee.Username, x.PermissionId }).ToListAsync(ct);
        rows.AddRange(adminDirect.Select(x => new PermissionHolder(x.EmployeeId, x.FullName, x.Username, true, "", "مستقیم" + Note(x.PermissionId))));

        var adminGroups = await db.EmployeePermissionGroups.AsNoTracking()
            .Where(x => groupIds.Contains(x.GroupId) && x.Employee.IsActive && x.Employee.IsAdmin)
            .Select(x => new { x.EmployeeId, x.Employee.FullName, x.Employee.Username, x.GroupId }).ToListAsync(ct);
        foreach (var x in adminGroups)
            rows.AddRange(GroupVias(x.GroupId).Select(via => new PermissionHolder(x.EmployeeId, x.FullName, x.Username, true, "", via)));

        // One row per person and position, with every way of holding it joined into one text.
        return rows
            .GroupBy(x => (x.EmployeeId, x.PositionName))
            .Select(g => g.First() with { Via = string.Join("، ", g.Select(x => x.Via).Distinct().OrderBy(v => v)) })
            .OrderBy(x => x.FullName)
            .ThenBy(x => x.PositionName)
            .ToList();
    }
}
