using Xunit;
using YasPortal.Domain.Workflows;

namespace YasPortal.Tests;

// Dashboard waiting figures: which positions are slowest, and which pending requests have waited longest.
public class DashboardWaitsTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Guid P1 = Guid.NewGuid();
    private static readonly Guid P2 = Guid.NewGuid();
    private static readonly Guid P3 = Guid.NewGuid();

    private static ApprovalTime Approval(Guid request, int round, int order, Guid position, double hoursAfterStart) =>
        new(request, round, order, position, T0.AddHours(hoursAfterStart), T0);

    [Fact]
    public void Each_approval_is_measured_from_the_previous_stage_or_from_creation()
    {
        var r = Guid.NewGuid();

        var slow = DashboardWaits.SlowestPositions([Approval(r, 1, 1, P1, 2), Approval(r, 1, 2, P2, 5)], 8);

        // P1 waited 2h since creation, P2 waited 3h since P1 approved; the slowest comes first.
        Assert.Equal(P2, slow[0].Position);
        Assert.Equal(3, slow[0].AverageHours, 6);
        Assert.Equal(P1, slow[1].Position);
        Assert.Equal(2, slow[1].AverageHours, 6);
    }

    [Fact]
    public void Parallel_approvers_of_one_stage_are_both_measured_from_the_stage_before()
    {
        var r = Guid.NewGuid();

        var slow = DashboardWaits.SlowestPositions([Approval(r, 1, 1, P1, 2), Approval(r, 1, 2, P2, 5), Approval(r, 1, 2, P3, 6)], 8);

        Assert.Equal(3, slow.Single(x => x.Position == P2).AverageHours, 6);
        Assert.Equal(4, slow.Single(x => x.Position == P3).AverageHours, 6);
    }

    [Fact]
    public void The_first_stage_of_a_later_round_is_skipped_but_the_next_stage_is_measured()
    {
        var r = Guid.NewGuid();

        var slow = DashboardWaits.SlowestPositions([Approval(r, 2, 1, P1, 20), Approval(r, 2, 2, P2, 23)], 8);

        Assert.DoesNotContain(slow, x => x.Position == P1);
        Assert.Equal(3, slow.Single(x => x.Position == P2).AverageHours, 6);
    }

    [Fact]
    public void A_negative_time_is_ignored_and_only_the_slowest_few_are_kept()
    {
        var r = Guid.NewGuid();

        // The approval before creation would be negative: skipped.
        Assert.Empty(DashboardWaits.SlowestPositions([Approval(r, 1, 1, P1, -1)], 8));

        var slow = DashboardWaits.SlowestPositions([Approval(r, 1, 1, P1, 1), Approval(r, 1, 2, P2, 4), Approval(r, 1, 3, P3, 5)], 2);
        Assert.Equal(2, slow.Count);
        Assert.Equal(P2, slow[0].Position);
    }

    private static WorkflowRequest NewRequest() =>
        new(WorkflowTypeCode.Purchase, Guid.NewGuid(), Guid.NewGuid(), "{}", new[] { (Guid.NewGuid(), 1, "مدیر", P1) });

    [Fact]
    public void A_resubmitted_request_waits_from_its_resubmission_not_from_its_creation()
    {
        var resent = NewRequest();
        Thread.Sleep(30);
        var untouched = NewRequest();
        Thread.Sleep(30);
        resent.ReturnToRequester(resent.CurrentStep.Id, Guid.NewGuid(), "ناقص");
        resent.Resubmit("{}", new[] { (Guid.NewGuid(), 1, "مدیر", P1) });

        var longest = DashboardWaits.LongestWaiting([resent, untouched], 2);

        // The untouched request has waited longer, even though the resubmitted one was created first.
        Assert.Same(untouched, longest[0].Request);
        Assert.Same(resent, longest[1].Request);
    }

    [Fact]
    public void Only_the_requested_number_of_longest_waiting_requests_is_returned()
    {
        var first = NewRequest();
        Thread.Sleep(30);
        var second = NewRequest();

        var longest = DashboardWaits.LongestWaiting([second, first], 1);

        Assert.Same(first, Assert.Single(longest).Request);
    }
}
