using Microsoft.EntityFrameworkCore;
using YasPortal.Domain.Workflows;

namespace YasPortal.Infrastructure.Persistence;

/// <summary>
/// Position change protection (spec §19, §22.2, §26.3): before a position is deactivated or re-parented,
/// every active request it affects must be resolved first. This finds them so the admin can be shown the
/// blocking list. It also holds the structure rules for saving a position (parent and organisation). Nothing here changes data.
/// </summary>
public static class PositionChangeGuard
{
    /// <summary>A request that blocks a position change, with why.</summary>
    public sealed record Blocker(Guid RequestId, WorkflowTypeCode Type, string Reason)
    {
        public string ShortId => RequestId.ToString("N")[..8];
    }

    /// <summary>
    /// Active requests (pending approval or returned to the requester) that touch any of the given
    /// positions: the position is the one that must approve a step still to be decided in the current round,
    /// or it is the requester's own position (their approval path is resolved from it).
    /// </summary>
    public static async Task<IReadOnlyList<Blocker>> ActiveRequestsTouchingAsync(ApplicationDbContext db, IReadOnlyCollection<Guid> positionIds, CancellationToken ct = default)
    {
        // Nothing to check when no positions were given.
        if (positionIds.Count == 0)
            return [];

        // Active requests that are either submitted from one of these positions or have a step in the current round
        // still waiting for one of them to decide. At most 200 are listed.
        var rows = await db.WorkflowRequests.AsNoTracking().Active()
            .Where(r => positionIds.Contains(r.RequesterPositionId)
                        || r.Steps.Any(s => s.Round == r.CurrentRound && s.Status == WorkflowStepStatus.Pending && positionIds.Contains(s.ApproverPositionId)))
            .OrderBy(r => r.CreatedAtUtc)
            .Select(r => new
            {
                r.Id,
                r.WorkflowType,
                AsRequester = positionIds.Contains(r.RequesterPositionId),
            })
            .Take(200)
            .ToListAsync(ct);

        // Each blocker gets a short reason: submitted from this position, or waiting for this position to decide.
        return rows.Select(r => new Blocker(r.Id, r.WorkflowType, r.AsRequester ? "ثبت‌شده از این سمت" : "در انتظار تصمیم این سمت")).ToList();
    }

    /// <summary>Workflow steps (by "type — step name") that name the position as a fixed approver.</summary>
    public static async Task<IReadOnlyList<string>> WorkflowStepsUsingAsync(ApplicationDbContext db, Guid positionId, CancellationToken ct = default)
    {
        var steps = await db.WorkflowStepDefinitions.AsNoTracking()
            .Where(d => d.ApproverPositionId == positionId)
            .Select(d => new { d.WorkflowType, d.Name })
            .ToListAsync(ct);
        return steps.Select(s => $"{WorkflowFieldCatalog.GetDisplayName(s.WorkflowType)} — {s.Name}").ToList();
    }

    /// <summary>The position plus all of its descendants (a re-parent moves the whole branch).</summary>
    public static async Task<HashSet<Guid>> SubtreeAsync(ApplicationDbContext db, Guid positionId, CancellationToken ct = default)
    {
        // Load every position with its parent, then keep adding children of positions already collected until none is new.
        var parents = await db.Positions.AsNoTracking().Select(p => new { p.Id, p.ParentPositionId }).ToListAsync(ct);
        var result = new HashSet<Guid> { positionId };
        var added = true;
        while (added)
        {
            added = false;
            foreach (var p in parents)
                if (p.ParentPositionId is Guid parent && result.Contains(parent) && result.Add(p.Id))
                    added = true;
        }
        return result;
    }

    /// <summary>
    /// The structure rules for saving a position (spec §3.2): a Persian reason it may not be saved with this parent and organisation, or null when it is fine.
    /// A position cannot be its own parent or sit under one of its own branch; a newly chosen parent must be active and in the same
    /// organisation; and when the organisation of an existing position changes, its children must not be left in another organisation.
    /// <paramref name="positionId"/> is null for a new position.
    /// </summary>
    public static async Task<string?> StructureProblemAsync(ApplicationDbContext db, Guid? positionId, Guid? parentId, Guid? organizationId, CancellationToken ct = default)
    {
        // What the position looks like now (nothing for a new position).
        Guid? currentParentId = null;
        Guid? currentOrganizationId = null;
        if (positionId is Guid existingId)
        {
            var current = await db.Positions.AsNoTracking().Where(x => x.Id == existingId)
                .Select(x => new { x.ParentPositionId, x.OrganizationId }).FirstOrDefaultAsync(ct);
            currentParentId = current?.ParentPositionId;
            currentOrganizationId = current?.OrganizationId;
        }

        if (parentId is Guid parent)
        {
            if (positionId is Guid id)
            {
                if (parent == id)
                    return "یک سمت نمی‌تواند بالادست خودش باشد.";
                // The whole branch under the position (the position itself included) cannot hold it.
                if ((await SubtreeAsync(db, id, ct)).Contains(parent))
                    return "یک سمت نمی‌تواند زیرمجموعه یکی از فرزندان خودش قرار بگیرد.";
            }

            var parentRow = await db.Positions.AsNoTracking().Where(x => x.Id == parent)
                .Select(x => new { x.IsActive, x.OrganizationId }).FirstOrDefaultAsync(ct);
            if (parentRow is null)
                return "سمت بالادست پیدا نشد.";
            // A parent that is switched off can stay for a position already under it, but cannot be chosen newly.
            if (!parentRow.IsActive && parent != currentParentId)
                return "سمت بالادست غیرفعال است.";
            if (parentRow.OrganizationId is not null && parentRow.OrganizationId != organizationId)
                return "سمت باید در همان سازمان سمت بالادست خود باشد.";
        }

        // Moving an existing position to another organisation must not leave its children behind in the old one.
        if (positionId is Guid movingId && organizationId != currentOrganizationId
            && await db.Positions.AsNoTracking().AnyAsync(x => x.ParentPositionId == movingId && x.OrganizationId != null && x.OrganizationId != organizationId, ct))
            return "این سمت زیرمجموعه‌ای در سازمان دیگر دارد؛ ابتدا آن‌ها را جابه‌جا کنید.";

        return null;
    }

    /// <summary>Whether the position is in a delegation that is not revoked and not yet ended (given away or received).</summary>
    public static Task<bool> HasOpenDelegationAsync(ApplicationDbContext db, Guid positionId, DateTime today, CancellationToken ct = default)
    {
        return db.PositionDelegations.AsNoTracking()
            .AnyAsync(x => (x.PositionId == positionId || x.DelegatePositionId == positionId) && x.RevokedAtUtc == null && x.EndDate >= today.Date, ct);
    }

    /// <summary>Whether the position has ever been used (spec §3.4): assignments, permissions, workflow steps, requests, steps, decisions, delegations.</summary>
    public static async Task<string?> HistoricalUsageAsync(ApplicationDbContext db, Guid positionId, CancellationToken ct = default)
    {
        // Each check below looks for one kind of record that mentions the position and returns a short label for the
        // first kind found: assignment, permission, workflow step, request, approval step or delegation. None means unused.
        if (await db.EmployeePositions.AnyAsync(x => x.PositionId == positionId, ct)) return "تخصیص کارمند";
        if (await db.UserPositionPermissions.AnyAsync(x => x.PositionId == positionId, ct)) return "مجوز";
        if (await db.WorkflowStepDefinitions.AnyAsync(x => x.ApproverPositionId == positionId, ct)) return "گردش‌کار";
        if (await db.WorkflowRequests.AnyAsync(x => x.RequesterPositionId == positionId, ct)) return "سابقه درخواست";
        if (await db.WorkflowRequestSteps.AnyAsync(x => x.ApproverPositionId == positionId, ct)) return "سابقه تایید";
        if (await db.UserPositionPermissionGroups.AnyAsync(x => x.PositionId == positionId, ct)) return "گروه مجوز";
        if (await db.PositionDelegations.AnyAsync(x => x.PositionId == positionId || x.DelegatePositionId == positionId, ct)) return "تفویض اختیار";
        return null;
    }
}
