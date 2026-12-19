namespace YasPortal.Domain.Workflows;

// The waiting-time figures of the administrator dashboard. No database access here: the dashboard reads the rows
// and these rules work out the numbers, so they can be explained and tested.

/// <summary>One approval, with the time the request was created (what the "slowest positions" figure needs).</summary>
public sealed record ApprovalTime(Guid RequestId, int Round, int Order, Guid ApproverPositionId, DateTime ActedAtUtc, DateTime CreatedAtUtc);

/// <summary>How long one position took on average per approval, and over how many approvals.</summary>
public sealed record PositionWait(Guid Position, int Count, double AverageHours);

/// <summary>The rules behind the dashboard's "slowest positions" and "longest waiting requests".</summary>
public static class DashboardWaits
{
    /// <summary>
    /// How long each approval waited: from the previous stage's last approval in the same round, or, for the first
    /// stage of the first round, from the request's creation. A first-stage approval in a later round is skipped, because
    /// the start of that round is not part of these rows. Approvals that would give a negative time are skipped too.
    /// Returns the positions with the highest average first, at most <paramref name="take"/>.
    /// </summary>
    public static List<PositionWait> SlowestPositions(IEnumerable<ApprovalTime> approvals, int take)
    {
        var waits = new List<(Guid Position, double Hours)>();
        foreach (var group in approvals.GroupBy(d => (d.RequestId, d.Round)))
        {
            var ordered = group.OrderBy(d => d.Order).ThenBy(d => d.ActedAtUtc).ToList();
            foreach (var d in ordered)
            {
                // The latest approval of any earlier stage of this round (parallel approvers share one stage).
                var previous = ordered.Where(p => p.Order < d.Order).Select(p => (DateTime?)p.ActedAtUtc).Max();
                var start = previous ?? (d.Round == 1 ? d.CreatedAtUtc : null);
                if (start is DateTime since && d.ActedAtUtc >= since)
                    waits.Add((d.ApproverPositionId, (d.ActedAtUtc - since).TotalHours));
            }
        }

        return waits.GroupBy(w => w.Position)
            .Select(g => new PositionWait(g.Key, g.Count(), g.Average(w => w.Hours)))
            .OrderByDescending(x => x.AverageHours)
            .Take(take)
            .ToList();
    }

    /// <summary>
    /// The pending requests that have waited longest at their current step, longest first, at most <paramref name="take"/>.
    /// The waiting time is the one the reminders use (<see cref="WaitingReminders.WaitingSince"/>): it starts at the
    /// latest submit or resubmit of the current round, so a request sent back and resubmitted does not count its old time.
    /// The requests need their RequesterActions and StepDecisions loaded.
    /// </summary>
    public static List<(WorkflowRequest Request, DateTime Since)> LongestWaiting(IEnumerable<WorkflowRequest> pending, int take) =>
        pending
            .Select(r => (Request: r, Since: WaitingReminders.WaitingSince(r)))
            .OrderBy(x => x.Since)
            .Take(take)
            .ToList();
}
