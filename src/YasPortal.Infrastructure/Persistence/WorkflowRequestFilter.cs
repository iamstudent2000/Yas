using YasPortal.Domain.PhoneBook;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasPortal.Domain.Workflows;

namespace YasPortal.Infrastructure.Persistence;

/// <summary>
/// The request-list filters of spec §25.2 (status, request type, requester, date range, current
/// step) plus the request-ID search of §25.3, applied in the database so a list never loads more
/// than one page. Every field is optional; blank means "no filter".
/// </summary>
public sealed class WorkflowRequestFilter
{
    /// <summary>Who ended a cancelled request: the requester withdrew it, or an administrator force-closed it.</summary>
    public enum CancelKind { ByRequester, ByAdmin }

    /// <summary>Only cancelled requests of this kind (implies the Cancelled status).</summary>
    public CancelKind? CancelledBy { get; set; }

    public WorkflowRequestStatus? Status { get; set; }

    /// <summary>Only requests of this priority rank (1 = کم … 4 = بحرانی, see <see cref="WorkflowPriority"/>).</summary>
    public int? PriorityRank { get; set; }
    public WorkflowTypeCode? Type { get; set; }

    /// <summary>Part of the requester's full name.</summary>
    public string? RequesterName { get; set; }

    /// <summary>Exactly this requester (picked from a list).</summary>
    public Guid? RequesterEmployeeId { get; set; }

    /// <summary>Part of the name of the step the request is currently at.</summary>
    public string? StepName { get; set; }

    /// <summary>
    /// The request ID, or the first characters of it. The short ID shown on request cards and in
    /// notifications is the first 8 characters, so that works here too; a leading '#' is ignored.
    /// </summary>
    public string? IdText { get; set; }

    /// <summary>The position the requester submitted from.</summary>
    public Guid? RequesterPositionId { get; set; }

    /// <summary>The requester belongs to this organization.</summary>
    public Guid? RequesterOrganizationId { get; set; }

    /// <summary>The request is currently waiting at this approver position (open requests only).</summary>
    public Guid? WaitingAtPositionId { get; set; }

    /// <summary>This employee approved, rejected or otherwise decided on a step of the request at some point.</summary>
    public Guid? ActedByEmployeeId { get; set; }

    /// <summary>Text to look for inside the filled-in form fields (case-insensitive, any part of a value).</summary>
    public string? Text { get; set; }

    /// <summary>Only requests an administrator submitted on the requester's behalf.</summary>
    public bool CreatedByAdminOnly { get; set; }

    /// <summary>First day to include (the whole day).</summary>
    public DateTime? From { get; set; }

    /// <summary>Last day to include (the whole day).</summary>
    public DateTime? To { get; set; }

    // True when no filter is set at all.
    public bool IsEmpty =>
        Status is null && PriorityRank is null && CancelledBy is null && Type is null && From is null && To is null && RequesterEmployeeId is null && RequesterOrganizationId is null && WaitingAtPositionId is null && ActedByEmployeeId is null && string.IsNullOrWhiteSpace(Text) && RequesterPositionId is null && !CreatedByAdminOnly
        && string.IsNullOrWhiteSpace(RequesterName) && string.IsNullOrWhiteSpace(StepName) && string.IsNullOrWhiteSpace(IdText);

    // Resets every filter to 'no filter'.
    public void Clear()
    {
        Status = null;
        PriorityRank = null;
        CancelledBy = null;
        Type = null;
        RequesterName = null;
        StepName = null;
        IdText = null;
        RequesterEmployeeId = null;
        RequesterOrganizationId = null;
        WaitingAtPositionId = null;
        ActedByEmployeeId = null;
        Text = null;
        RequesterPositionId = null;
        CreatedByAdminOnly = false;
        From = null;
        To = null;
    }

    // Copies every filter value from another filter object (used when the search button is pressed).
    public void CopyFrom(WorkflowRequestFilter other)
    {
        Status = other.Status;
        PriorityRank = other.PriorityRank;
        CancelledBy = other.CancelledBy;
        Type = other.Type;
        RequesterName = other.RequesterName;
        RequesterEmployeeId = other.RequesterEmployeeId;
        RequesterOrganizationId = other.RequesterOrganizationId;
        WaitingAtPositionId = other.WaitingAtPositionId;
        ActedByEmployeeId = other.ActedByEmployeeId;
        Text = other.Text;
        RequesterPositionId = other.RequesterPositionId;
        CreatedByAdminOnly = other.CreatedByAdminOnly;
        StepName = other.StepName;
        IdText = other.IdText;
        From = other.From;
        To = other.To;
    }

    // Narrows the list of requests, adding one condition per filter that is set. Everything runs in the database.
    public IQueryable<WorkflowRequest> Apply(IQueryable<WorkflowRequest> query, ApplicationDbContext db)
    {
        if (Status is WorkflowRequestStatus status)
            query = query.Where(x => x.Status == status);
        if (PriorityRank is int rank)
            query = query.Where(x => x.PriorityRank == rank);
        // A cancelled request was either withdrawn by the requester or closed by an administrator (the latter records who closed it).
        if (CancelledBy is CancelKind kind)
            query = query.Where(x => x.Status == WorkflowRequestStatus.Cancelled
                && (kind == CancelKind.ByAdmin ? x.ForceClosedByEmployeeId != null : x.ForceClosedByEmployeeId == null));
        if (Type is WorkflowTypeCode type)
            query = query.Where(x => x.WorkflowType == type);
        if (RequesterEmployeeId is Guid requesterId)
            query = query.Where(x => x.RequesterEmployeeId == requesterId);
        // Requester organization is looked up through the requester's employee record.
        if (RequesterOrganizationId is Guid organizationId)
            query = query.Where(x => db.Employees.Any(e => e.Id == x.RequesterEmployeeId && e.OrganizationId == organizationId));
        // Waiting at a position: the request is pending approval and its current step is waiting for that approver position.
        if (WaitingAtPositionId is Guid waitingId)
            query = query.Where(x => x.Status == WorkflowRequestStatus.PendingApproval
                && x.Steps.Any(s => s.Round == x.CurrentRound && s.Order == x.CurrentStepOrder && s.Status == WorkflowStepStatus.Pending && s.ApproverPositionId == waitingId));
        // Decided by a person: that employee made a decision on any step of the request.
        if (ActedByEmployeeId is Guid actorId)
            query = query.Where(x => x.StepDecisions.Any(d => d.ActedByEmployeeId == actorId));
        if (!string.IsNullOrWhiteSpace(Text))
        {
            // Field values are stored as JSON with non-ASCII characters escaped (\u0645…), so match the escaped form as well as the plain one.
            // Digits may be stored as Latin or as Persian digits, so both forms are searched (each plain and escaped).
            var raw = PhoneBookText.ForDatabase(Text).Trim();
            var rawPersian = PhoneBookText.ForDatabasePersian(Text).Trim();
            var escaped = JsonSerializer.Serialize(raw)[1..^1];
            var escapedPersian = JsonSerializer.Serialize(rawPersian)[1..^1];
            query = query.Where(x => x.FieldValuesJson.Contains(raw) || x.FieldValuesJson.Contains(escaped)
                || x.FieldValuesJson.Contains(rawPersian) || x.FieldValuesJson.Contains(escapedPersian));
        }
        if (RequesterPositionId is Guid positionId)
            query = query.Where(x => x.RequesterPositionId == positionId);
        // Created by an administrator on someone's behalf: the request records who actually created it.
        if (CreatedByAdminOnly)
            query = query.Where(x => x.CreatedByEmployeeId != null);
        // The date range covers the whole first and whole last day.
        if (From is DateTime from)
        {
            var start = from.Date;
            query = query.Where(x => x.CreatedAtUtc >= start);
        }
        if (To is DateTime to)
        {
            var end = to.Date.AddDays(1);
            query = query.Where(x => x.CreatedAtUtc < end);
        }
        // Requester name is part of the full name found through the requester's employee record.
        if (!string.IsNullOrWhiteSpace(RequesterName))
        {
            var name = PhoneBookText.ForDatabase(RequesterName).Trim();
            var name2 = PhoneBookText.ForDatabasePersian(RequesterName).Trim();
            query = query.Where(x => db.Employees.Any(e => e.Id == x.RequesterEmployeeId && (e.FullName.Contains(name) || e.FullName.Contains(name2))));
        }
        if (!string.IsNullOrWhiteSpace(StepName))
        {
            var step = StepName.Trim();
            // "Current step" only means something while the request is waiting at a step; finished and returned requests keep their last step number.
            query = query.Where(x => x.Status == WorkflowRequestStatus.PendingApproval
                && x.Steps.Any(s => s.Round == x.CurrentRound && s.Order == x.CurrentStepOrder && s.Status == WorkflowStepStatus.Pending && s.Name.Contains(step)));
        }
        if (!string.IsNullOrWhiteSpace(IdText))
        {
            // Keep only hex digits so '#', spaces, dashes and invisible right-to-left marks pasted from the UI never break the match,
            // then lay them out like the stored GUID text (8-4-4-4-12) so a full ID still matches as a prefix.
            var hex = new string(IdText.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
            if (hex.Length == 0)
                return query.Where(_ => false);
            var id = new System.Text.StringBuilder();
            for (var n = 0; n < hex.Length && n < 32; n++)
            {
                if (n is 8 or 12 or 16 or 20)
                    id.Append('-');
                id.Append(hex[n]);
            }
            var prefix = id.ToString();
            // SQL LIKE on the ID text (hex digits only, so no wildcard can sneak in); case-insensitive in SQL Server's default collation.
            var pattern = "%" + prefix + "%";
            query = query.Where(x => EF.Functions.Like(x.Id.ToString(), pattern));
        }
        return query;
    }
}
