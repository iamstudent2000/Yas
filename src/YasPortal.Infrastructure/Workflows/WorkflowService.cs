using Microsoft.EntityFrameworkCore;
using YasPortal.Domain.Delegations;
using YasPortal.Domain.Notifications;
using YasPortal.Domain.Organization;
using YasPortal.Domain.Workflows;
using YasPortal.Infrastructure.Notifications;
using YasPortal.Infrastructure.Persistence;

namespace YasPortal.Infrastructure.Workflows;

// The five things an approver can do with a request.
public enum WorkflowAction { Approve, Reject, ReturnToRequester, ReturnToPreviousStep, ReturnToSpecificStep }

// How a decision ended. Only Saved means something was written; the page shows its own wording for each of the others.
public enum DecisionOutcome
{
    Saved,
    NoLongerPending,   // the request is not waiting for a decision any more
    NotYourStep,       // no waiting step belongs to this person (or their delegation) any more
    NeedsFormPart,     // approving this step needs a form part filled in, and none was given
    FormPartInvalid,   // the form part was given but has mistakes (the text is in the result)
    NotDecidable,      // the request's rules refused the action
    ChangedMeanwhile,  // the request changed after the approver's page loaded (or at the same moment), so nothing was written
}

public sealed record DecisionResult(DecisionOutcome Outcome, string? Message = null)
{
    public bool Saved => Outcome == DecisionOutcome.Saved;
}

// Workflow service: works out WHO has to approve a new request (turning the configured steps into real positions),
// and decides who may act on a step now, either as the position holder or through a delegation.
// It also answers the "how many items are waiting" questions behind the badges, and the team-history lookups.
// And it saves an approver's decision (approve, reject, return) in one place, for the inbox page and for bulk decisions.
// Remember: authority belongs to positions, and a position may be covered by a delegate while its holder is away.
// Service = the class that holds the logic for one area.
/// <summary>Resolves a workflow request's approval path and applies approver actions to it.</summary>
public sealed class WorkflowService(IDbContextFactory<ApplicationDbContext> dbFactory, NotificationService notifications)
{
    public sealed record ResolvedStep(Guid StepDefinitionId, int Order, string Name, Guid ApproverPositionId, ParallelApprovalMode Mode = ParallelApprovalMode.All, ParallelRejectPolicy RejectPolicy = ParallelRejectPolicy.Immediate, int? FillsPart = null)
    {
        /// <summary>The domain form of this step, for creating or resubmitting a request.</summary>
        public WorkflowResolvedStep ToDomain() => new(StepDefinitionId, Order, Name, ApproverPositionId, Mode, RejectPolicy, FillsPart);
    }
    public sealed record ResolveResult(bool Success, string? Error, IReadOnlyList<ResolvedStep> Steps);

    /// <summary>
    /// Loads the active step definitions for <paramref name="type"/> and resolves each one's
    /// approver position for <paramref name="requesterPositionId"/> using the strict
    /// <see cref="WorkflowStepResolver"/>: the configured path is followed exactly or the
    /// submission is refused with every reason listed. It never clamps an unreachable manager
    /// level to a lower manager, and never skips a step — see the resolver for why (spec §23/§24).
    /// Steps landing on the requester's own position, or on the same position twice, are allowed.
    /// </summary>
    public async Task<ResolveResult> ResolveStepsAsync(WorkflowTypeCode type, Guid requesterPositionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Load the approval steps the administrator configured for this kind of request.
        var definitions = await db.WorkflowStepDefinitions.AsNoTracking()
            .Where(x => x.WorkflowType == type)
            .ToListAsync(ct);
        var parents = await db.Positions.AsNoTracking().Select(x => new { x.Id, x.ParentPositionId }).ToDictionaryAsync(x => x.Id, x => x.ParentPositionId, ct);

        // Turn each configured step into a concrete approver position for the requester; any failure refuses the submission.
        var resolution = WorkflowStepResolver.Resolve(definitions, requesterPositionId, parents);
        if (!resolution.Success)
            return new ResolveResult(false, DescribeErrors(resolution.Errors), []);

        // A deactivated position (§3.3) cannot approve anything: refuse the submission rather than park the request on it.
        var stepPositionIds = resolution.Steps.Select(x => x.ApproverPositionId).Distinct().ToList();
        var inactive = await db.Positions.AsNoTracking().Where(p => stepPositionIds.Contains(p.Id) && !p.IsActive).Select(p => p.Name).ToListAsync(ct);
        if (inactive.Count > 0)
            return new ResolveResult(false, "مسیر تایید از سمت غیرفعال عبور می‌کند: " + string.Join("، ", inactive) + ". مدیر سامانه باید گردش‌کار را اصلاح یا سمت را فعال کند.", []);

        // Every part after the first needs exactly one single-approver step assigned to it; refuse rather than start a request that can never complete its form.
        var unfillable = WorkflowFieldCatalog.UnfillableParts(type, resolution.Steps);
        if (unfillable.Count > 0)
            return new ResolveResult(false,
                string.Join(" ", unfillable.Select(p => $"بخش «{p.Title}» این فرم باید در یک مرحله‌ی تایید (با یک تاییدکننده، یا گروه موازی با شرط «تایید یکی کافی است»؛ نه پله‌به‌پله) تکمیل شود، اما در مسیر تعریف‌شده به هیچ مرحله‌ای اختصاص داده نشده، به بیش از یک مرحله اختصاص یافته یا مرحله‌ی آن شرایط را ندارد. مدیر سامانه باید در ویرایشگر گردش‌کار تعیین کند کدام مرحله این بخش را تکمیل می‌کند.")),
                []);

        return new ResolveResult(true, null,
            resolution.Steps.Select(x => new ResolvedStep(x.StepDefinitionId, x.Order, x.Name, x.ApproverPositionId, x.Mode, x.RejectPolicy, x.FillsPart)).ToList());
    }

    /// <summary>User-facing (Persian) explanation of why a path could not be resolved, one sentence per problem.</summary>
    public static string DescribeErrors(IReadOnlyList<WorkflowResolutionError> errors)
    {
        var lines = errors.Select(e => e.Kind switch
        {
            WorkflowResolutionErrorKind.NoActiveSteps =>
                "برای این نوع گردش‌کار هیچ مرحله تاییدی فعال تعریف نشده است. با مدیر سامانه تماس بگیرید.",
            WorkflowResolutionErrorKind.ManagerLevelUnavailable =>
                $"مرحله «{e.StepName}» به مدیری {e.ManagerLevel} سطح بالاتر از سمت شما نیاز دارد، اما در ساختار سازمانی چنین سمتی وجود ندارد. مدیر سامانه باید مسیر گردش‌کار یا ساختار سازمانی را اصلاح کند.",
            WorkflowResolutionErrorKind.ParallelEscalationNotAllowed =>
                $"مرحله‌های موازی «{e.StepName}» شامل ارجاع تا سطح درخت سازمانی است؛ ارجاع چندمرحله‌ای نمی‌تواند هم‌زمان با مرحله‌ای دیگر باشد. مدیر سامانه باید مسیر گردش‌کار را اصلاح کند.",
            WorkflowResolutionErrorKind.ParallelPolicyMismatch =>
                $"مرحله‌های موازی «{e.StepName}» حالت تایید یا سیاست رد یکسانی ندارند. مدیر سامانه باید مسیر گردش‌کار را اصلاح کند.",
            WorkflowResolutionErrorKind.ParallelDuplicatePosition =>
                $"در مرحله‌های موازی «{e.StepName}» یک سمت بیش از یک بار برای شما تعیین شده است. مدیر سامانه باید مسیر گردش‌کار را اصلاح کند.",
            WorkflowResolutionErrorKind.TreeLevelUnavailable =>
                $"مرحله «{e.StepName}» باید تا سطح {e.TreeLevel} درخت سازمانی بالا برود، اما سمت شما بالاتر از آن سطح قرار دارد و تاییدکننده‌ای برای ارجاع وجود ندارد. مدیر سامانه باید مسیر گردش‌کار را اصلاح کند.",
            _ => "مسیر تایید این درخواست قابل تعیین نیست.",
        });
        return string.Join(" ", lines);
    }

    /// <summary>
    /// Verifies (fresh from the database) that <paramref name="employeeId"/> currently holds
    /// <paramref name="positionId"/> as an active assignment. Used to re-check the acting
    /// employee's authority to act on a step right before applying the action, rather than
    /// trusting a cookie claim.
    /// </summary>
    // An assignment with no end date means the person holds the position today.
    public async Task<bool> HoldsActivePositionAsync(Guid employeeId, Guid? positionId, CancellationToken ct = default)
    {
        if (positionId is not Guid pid)
            return false;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.EmployeePositions.AsNoTracking().AnyAsync(x => x.EmployeeId == employeeId && x.PositionId == pid && x.EndedAt == null, ct);
    }

    /// <summary>
    /// Maps each of the given positions to the full name of whoever currently, actively
    /// holds it — a position with nobody currently assigned is simply absent from the result,
    /// so callers can show "position is vacant" for anything missing from the dictionary.
    /// </summary>
    public async Task<Dictionary<Guid, string>> GetCurrentHolderNamesAsync(IReadOnlyCollection<Guid> positionIds, CancellationToken ct = default)
    {
        if (positionIds.Count == 0)
            return [];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.EmployeePositions.AsNoTracking()
            .Where(x => x.EndedAt == null && positionIds.Contains(x.PositionId))
            .Join(db.Employees.AsNoTracking(), ep => ep.EmployeeId, e => e.Id, (ep, e) => new { ep.PositionId, e.FullName })
            .ToDictionaryAsync(x => x.PositionId, x => x.FullName, ct);
    }

    // Subordinates are everything below a position in the organization chart, at any depth.
    public sealed record SubordinatePosition(Guid Id, string Name);

    /// <summary>
    /// Every position below <paramref name="positionId"/> in the organization tree (direct reports and all
    /// levels under them, active or not — history stays visible), by name. Computed fresh from the tree on
    /// every call, so a re-parented branch moves in or out of someone's view at once. The position itself is
    /// not included. This is what "the viewer's subordinates" means for the team history pages.
    /// </summary>
    public async Task<IReadOnlyList<SubordinatePosition>> GetSubordinatePositionsAsync(Guid positionId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var parents = await db.Positions.AsNoTracking().Select(x => new { x.Id, x.ParentPositionId }).ToDictionaryAsync(x => x.Id, x => x.ParentPositionId, ct);
        var ids = PositionHierarchy.GetDescendantPositionIds(positionId, parents);
        if (ids.Count == 0)
            return [];
        return await db.Positions.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .OrderBy(x => x.Name)
            .Select(x => new SubordinatePosition(x.Id, x.Name))
            .ToListAsync(ct);
    }

    public sealed record SubordinateHolder(Guid EmployeeId, Guid PositionId, string EmployeeName, string PositionName);

    /// <summary>
    /// The people who today hold a position below <paramref name="positionId"/> (all levels): active, non-administrator employees only.
    /// This is who a manager may register a request for. Computed fresh from the tree and the current assignments on every call.
    /// </summary>
    public async Task<IReadOnlyList<SubordinateHolder>> GetSubordinateHoldersAsync(Guid positionId, CancellationToken ct = default)
    {
        var positions = await GetSubordinatePositionsAsync(positionId, ct);
        if (positions.Count == 0)
            return [];
        var ids = positions.Select(x => x.Id).ToList();
        var names = positions.ToDictionary(x => x.Id, x => x.Name);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Keep only active employees who are not administrators, since administrators never file requests themselves.
        var holders = await db.EmployeePositions.AsNoTracking()
            .Where(x => x.EndedAt == null && ids.Contains(x.PositionId))
            .Join(db.Employees.AsNoTracking().Where(e => e.IsActive && !e.IsAdmin), ep => ep.EmployeeId, e => e.Id, (ep, e) => new { ep.PositionId, EmployeeId = e.Id, e.FullName })
            .ToListAsync(ct);
        return holders.Select(x => new SubordinateHolder(x.EmployeeId, x.PositionId, x.FullName, names[x.PositionId]))
            .OrderBy(x => x.EmployeeName).ThenBy(x => x.PositionName).ToList();
    }

    /// <summary>
    /// How many active requests of <paramref name="type"/> are still in flight (spec §18, §22.2).
    /// While this is above zero the type's approval steps must not be changed: the SuperAdmin
    /// has to resolve those requests first (force-close them from the Active Requests page).
    /// </summary>
    public async Task<int> CountBlockingRequestsAsync(WorkflowTypeCode type, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.WorkflowRequests.AsNoTracking().Active().CountAsync(x => x.WorkflowType == type, ct);
    }

    /// <summary>A delegation that gives an employee authority over a position right now.</summary>
    // Delegation = temporary permission for another person's position to act on this position's approval steps.
    public sealed record ActiveDelegation(Guid DelegationId, Guid PositionId, Guid? DelegatorEmployeeId, bool ArrangedByAdmin);

    /// <summary>What lets an employee act on a step: nothing, their own position, or a delegation.</summary>
    public sealed record ActingResult(bool Allowed, WorkflowActingAuthority? Authority)
    {
        public static ActingResult Denied { get; } = new(false, null);
        public static ActingResult AsHolder { get; } = new(true, null);
    }

    /// <summary>
    /// The delegations that are in effect today for <paramref name="employeeId"/> as delegate (spec §15, §16):
    /// not revoked, inside their dates, and — for a normal delegation — the delegator still holds the
    /// position. A SuperAdmin-arranged replacement does not depend on who holds the position.
    /// </summary>
    public async Task<IReadOnlyList<ActiveDelegation>> GetActiveDelegationsAsync(Guid? employeeId, DateTime today, CancellationToken ct = default)
    {
        if (employeeId is not Guid id)
            return [];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var day = today.Date;
        // A delegation counts today when the delegate holds their position, it is not revoked, today is inside its dates,
        // and (unless an administrator arranged it) the delegator still holds the position being covered.
        var rows = await db.PositionDelegations.AsNoTracking()
            .Where(d => db.EmployeePositions.Any(ep => ep.EmployeeId == id && ep.PositionId == d.DelegatePositionId && ep.EndedAt == null)
                        && d.RevokedAtUtc == null
                        && d.StartDate <= day && d.EndDate >= day
                        && (d.ArrangedByAdmin
                            || db.EmployeePositions.Any(ep => ep.EmployeeId == d.DelegatorEmployeeId && ep.PositionId == d.PositionId && ep.EndedAt == null)))
            .Select(d => new { d.Id, d.PositionId, d.DelegatorEmployeeId, d.ArrangedByAdmin })
            .ToListAsync(ct);
        return rows.Select(d => new ActiveDelegation(d.Id, d.PositionId, d.DelegatorEmployeeId, d.ArrangedByAdmin)).ToList();
    }

    /// <summary>
    /// Requests currently waiting at a step this approver may decide: steps of their own position, plus
    /// steps of positions delegated to them (admin arrangements on any step, normal delegations only on
    /// steps that allow delegation).
    /// </summary>
    // The inbox query: requests waiting at the current step of a position the person holds or is covering.
    // Administrator-arranged delegations work on any step; ordinary delegations only on steps that allow delegation.
    public static IQueryable<WorkflowRequest> PendingFor(ApplicationDbContext db, Guid? ownPositionId, IReadOnlyList<ActiveDelegation> delegations)
    {
        var anyStep = delegations.Where(d => d.ArrangedByAdmin).Select(d => d.PositionId).Distinct().ToList();
        var allowedSteps = delegations.Where(d => !d.ArrangedByAdmin).Select(d => d.PositionId).Distinct().ToList();
        var own = ownPositionId ?? Guid.Empty;
        return db.WorkflowRequests.Where(x => x.Status == WorkflowRequestStatus.PendingApproval
            && x.Steps.Any(s => s.Round == x.CurrentRound
                                && s.Order == x.CurrentStepOrder
                                && s.Status == WorkflowStepStatus.Pending
                                && (s.ApproverPositionId == own
                                    || anyStep.Contains(s.ApproverPositionId)
                                    || (allowedSteps.Contains(s.ApproverPositionId)
                                        && db.WorkflowStepDefinitions.Any(d => d.Id == s.StepDefinitionId && d.AllowDelegation)))));
    }

    /// <summary>
    /// Decides, fresh from the database, whether <paramref name="employeeId"/> may act on
    /// <paramref name="step"/>: as the holder of its position (their active position), or through a
    /// delegation that covers it (spec §15.1: a normal delegation only if the step allows it).
    /// </summary>
    // Checked in this order: first the person's own active position, then any delegation that covers the step.
    public async Task<ActingResult> ResolveActingAsync(Guid employeeId, Guid? activePositionId, WorkflowRequestStep step, DateTime today, CancellationToken ct = default)
    {
        if (activePositionId is Guid own && own == step.ApproverPositionId && await HoldsActivePositionAsync(employeeId, own, ct))
            return ActingResult.AsHolder;

        var delegations = await GetActiveDelegationsAsync(employeeId, today, ct);
        var candidates = delegations.Where(d => d.PositionId == step.ApproverPositionId).ToList();
        if (candidates.Count == 0)
            return ActingResult.Denied;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var allowsDelegation = await db.WorkflowStepDefinitions.AsNoTracking().Where(d => d.Id == step.StepDefinitionId).Select(d => d.AllowDelegation).SingleOrDefaultAsync(ct);
        // Prefer an administrator-arranged delegation when several apply.
        var match = candidates.OrderBy(d => d.ArrangedByAdmin).FirstOrDefault(d => d.ArrangedByAdmin || allowsDelegation);
        return match is null ? ActingResult.Denied : new ActingResult(true, new WorkflowActingAuthority(match.DelegatorEmployeeId, match.DelegationId));
    }

    /// <summary>Number of requests waiting for this approver, counting delegated positions — drives the inbox badge.</summary>
    public async Task<int> CountInboxAsync(Guid? employeeId, Guid? activePositionId, DateTime today, CancellationToken ct = default)
    {
        var delegations = await GetActiveDelegationsAsync(employeeId, today, ct);
        var holds = employeeId is Guid id && await HoldsActivePositionAsync(id, activePositionId, ct);
        if (!holds && delegations.Count == 0)
            return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await PendingFor(db, holds ? activePositionId : null, delegations).AsNoTracking().CountAsync(ct);
    }

    /// <summary>Number of requests currently sitting at a step assigned to this position — drives the inbox badge.</summary>
    public async Task<int> CountInboxAsync(Guid? approverPositionId, CancellationToken ct = default)
    {
        if (approverPositionId is not Guid positionId)
            return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.WorkflowRequests.AsNoTracking()
            .CountAsync(x => x.Status == WorkflowRequestStatus.PendingApproval
                              && x.Steps.Any(s => s.Round == x.CurrentRound
                                                  && s.Order == x.CurrentStepOrder
                                                  && s.Status == WorkflowStepStatus.Pending
                                                  && s.ApproverPositionId == positionId), ct);
    }

    /// <summary>Number of the employee's own requests with a decision they haven't looked at yet — drives the "my requests" badge.</summary>
    public async Task<int> CountUnseenForRequesterAsync(Guid? employeeId, CancellationToken ct = default)
    {
        if (employeeId is not Guid id)
            return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.WorkflowRequests.AsNoTracking().CountAsync(x => x.RequesterEmployeeId == id && !x.RequesterHasSeenLatestUpdate, ct);
    }

    /// <summary>
    /// Applies one approver decision to a request and saves it together with its notifications.
    /// It re-checks everything fresh from the database: the request is still waiting, the person still holds a waiting step
    /// (their own position or a delegation), and an approval of a step with a form part has valid values.
    /// When the page says which version of the request it showed (seenRevision), a request that changed since then is refused,
    /// so nobody approves content they have not seen.
    /// It does not check permissions or the person's active position; the caller does that first.
    /// </summary>
    // partValues = the form part typed by the approver (null when none was given, as in a bulk decision).
    // returnTargetOrder = the step to go back to, only used by ReturnToSpecificStep.
    // seenRevision = the request's Revision number as the approver's page showed it (null = do not check).
    public async Task<DecisionResult> DecideAsync(Guid requestId, WorkflowAction action, Guid employeeId, Guid positionId, string? comment,
        IReadOnlyDictionary<string, string?>? partValues = null, int returnTargetOrder = 0, int? seenRevision = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await db.WorkflowRequests.Include(x => x.Steps).SingleOrDefaultAsync(x => x.Id == requestId, ct);
        if (request is null || request.Status != WorkflowRequestStatus.PendingApproval)
            return new DecisionResult(DecisionOutcome.NoLongerPending);

        // The request was edited or moved on after the approver's page loaded: they must look again before deciding.
        if (seenRevision is int seen && seen != request.Revision)
            return new DecisionResult(DecisionOutcome.ChangedMeanwhile);

        // A parallel group has several waiting steps; the person decides only the one that is theirs.
        var stepOrderBefore = request.CurrentStepOrder;
        WorkflowRequestStep? currentStep = null;
        var acting = ActingResult.Denied;
        foreach (var candidate in request.CurrentSteps.Where(x => x.Status == WorkflowStepStatus.Pending))
        {
            var result = await ResolveActingAsync(employeeId, positionId, candidate, DateTime.Now, ct);
            if (!result.Allowed)
                continue;
            currentStep = candidate;
            acting = result;
            break;
        }
        if (currentStep is null)
            return new DecisionResult(DecisionOutcome.NotYourStep);

        // Approving a step that owns a form part needs that part filled in and valid. Reject and the return actions do not.
        if (action == WorkflowAction.Approve && WorkflowFieldCatalog.GetStepPart(request.WorkflowType, currentStep.FillsPart) is { } ownedPart)
        {
            if (partValues is null)
                return new DecisionResult(DecisionOutcome.NeedsFormPart);
            var partErrors = WorkflowFieldCatalog.ValidatePartValues(request.WorkflowType, ownedPart.Part, partValues);
            if (partErrors.Count > 0)
                return new DecisionResult(DecisionOutcome.FormPartInvalid, string.Join(" ", partErrors.Select(e => $"{e.Label}: {e.Message}")));
        }

        try
        {
            switch (action)
            {
                case WorkflowAction.Approve: request.Approve(currentStep.Id, employeeId, comment, acting.Authority, partValues); break;
                case WorkflowAction.Reject: request.Reject(currentStep.Id, employeeId, comment, acting.Authority); break;
                case WorkflowAction.ReturnToRequester: request.ReturnToRequester(currentStep.Id, employeeId, comment, acting.Authority); break;
                case WorkflowAction.ReturnToPreviousStep: request.ReturnToPreviousStep(currentStep.Id, employeeId, comment, acting.Authority); break;
                case WorkflowAction.ReturnToSpecificStep: request.ReturnToSpecificStep(currentStep.Id, employeeId, returnTargetOrder, comment, acting.Authority); break;
            }
        }
        catch (InvalidOperationException)
        {
            // The request's rules are in English and internal; the page shows its own Persian message.
            return new DecisionResult(DecisionOutcome.NotDecidable);
        }

        // The notifications are added to the same save, so either both are written or neither.
        await notifications.StageAsync(db, request, action switch
        {
            WorkflowAction.Approve => WorkflowNotificationEvent.StepApproved,
            WorkflowAction.Reject => WorkflowNotificationEvent.Rejected,
            WorkflowAction.ReturnToRequester => WorkflowNotificationEvent.ReturnedToRequester,
            _ => WorkflowNotificationEvent.ReturnedToPreviousStep,
        }, stepOrderBefore, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new DecisionResult(DecisionOutcome.ChangedMeanwhile);
        }
        return new DecisionResult(DecisionOutcome.Saved);
    }
}
