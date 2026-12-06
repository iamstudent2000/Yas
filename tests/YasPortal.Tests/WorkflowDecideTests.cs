using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using YasPortal.Domain.Organization;
using YasPortal.Domain.Workflows;
using YasPortal.Infrastructure.Notifications;
using YasPortal.Infrastructure.Persistence;
using YasPortal.Infrastructure.Workflows;
using Xunit;

namespace YasPortal.Tests;

// Tests for WorkflowService.DecideAsync, the one place that saves an approver's decision (approve, reject, return).
// They check who may decide, that a finished request cannot be decided again, the form-part rule when approving,
// that a request changed after the approver's page loaded is refused, and that the decision and its notifications are saved together.
public sealed class WorkflowDecideTests
{
    private const string HelpdeskJson = "{\"subject\":\"چاپگر\",\"category\":\"چاپگر و اسکنر\",\"priority\":\"زیاد\",\"description\":\"خطا\"}";

    private readonly WorkflowService _service;
    private readonly DbContextOptions<ApplicationDbContext> _options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options;

    private readonly Guid _approverPosition = Guid.NewGuid();
    // The approver is a real, active employee, because the database refuses a position assignment for an unknown one.
    private readonly Employee _employee = new("EMP-1", "approver", "تاییدکننده", Guid.NewGuid());
    private Guid _approver => _employee.Id;

    public WorkflowDecideTests()
    {
        var factory = new Factory(_options);
        // Permissions are not needed for staging notifications, so none is given here.
        _service = new WorkflowService(factory, new NotificationService(factory, null!));
    }

    // Saves a request with one step for the approver's position; the approver holds that position.
    private async Task<Guid> AddRequestAsync(int? fillsPart = null)
    {
        var request = new WorkflowRequest(WorkflowTypeCode.Helpdesk, Guid.NewGuid(), Guid.NewGuid(), HelpdeskJson,
            new[] { new WorkflowResolvedStep(Guid.NewGuid(), 1, "تایید", _approverPosition, FillsPart: fillsPart) });
        await using var db = new ApplicationDbContext(_options);
        db.WorkflowRequests.Add(request);
        if (!await db.Employees.AnyAsync(x => x.Id == _approver))
        {
            db.Employees.Add(_employee);
            db.EmployeePositions.Add(new EmployeePosition(_approver, _approverPosition));
        }
        await db.SaveChangesAsync();
        return request.Id;
    }

    private async Task<WorkflowRequestStatus> StatusOfAsync(Guid requestId)
    {
        await using var db = new ApplicationDbContext(_options);
        return (await db.WorkflowRequests.SingleAsync(x => x.Id == requestId)).Status;
    }

    [Fact]
    public async Task Approving_the_only_step_finishes_the_request_and_saves_a_notification()
    {
        var id = await AddRequestAsync();

        var result = await _service.DecideAsync(id, WorkflowAction.Approve, _approver, _approverPosition, "ok");

        Assert.True(result.Saved);
        Assert.Equal(WorkflowRequestStatus.Approved, await StatusOfAsync(id));
        await using var db = new ApplicationDbContext(_options);
        Assert.NotEmpty(await db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task Rejecting_and_returning_to_the_requester_change_the_status()
    {
        var rejected = await AddRequestAsync();
        var returned = await AddRequestAsync();

        Assert.True((await _service.DecideAsync(rejected, WorkflowAction.Reject, _approver, _approverPosition, "no")).Saved);
        Assert.True((await _service.DecideAsync(returned, WorkflowAction.ReturnToRequester, _approver, _approverPosition, "fix")).Saved);

        Assert.Equal(WorkflowRequestStatus.Rejected, await StatusOfAsync(rejected));
        Assert.Equal(WorkflowRequestStatus.ReturnedToRequester, await StatusOfAsync(returned));
    }

    [Fact]
    public async Task A_person_who_does_not_hold_the_step_cannot_decide_it()
    {
        var id = await AddRequestAsync();

        var result = await _service.DecideAsync(id, WorkflowAction.Approve, Guid.NewGuid(), _approverPosition, null);

        Assert.Equal(DecisionOutcome.NotYourStep, result.Outcome);
        Assert.Equal(WorkflowRequestStatus.PendingApproval, await StatusOfAsync(id));
    }

    [Fact]
    public async Task A_request_that_is_already_decided_or_missing_cannot_be_decided_again()
    {
        var id = await AddRequestAsync();
        Assert.True((await _service.DecideAsync(id, WorkflowAction.Approve, _approver, _approverPosition, null)).Saved);

        Assert.Equal(DecisionOutcome.NoLongerPending, (await _service.DecideAsync(id, WorkflowAction.Reject, _approver, _approverPosition, null)).Outcome);
        Assert.Equal(DecisionOutcome.NoLongerPending, (await _service.DecideAsync(Guid.NewGuid(), WorkflowAction.Approve, _approver, _approverPosition, null)).Outcome);
        Assert.Equal(WorkflowRequestStatus.Approved, await StatusOfAsync(id));
    }

    [Fact]
    public async Task Approving_a_step_with_a_form_part_needs_valid_values_but_rejecting_does_not()
    {
        var id = await AddRequestAsync(fillsPart: 2);

        // No values at all (as in a bulk decision): refused, nothing saved.
        Assert.Equal(DecisionOutcome.NeedsFormPart, (await _service.DecideAsync(id, WorkflowAction.Approve, _approver, _approverPosition, null)).Outcome);
        // Values with a required field missing: refused with the reason.
        var invalid = await _service.DecideAsync(id, WorkflowAction.Approve, _approver, _approverPosition, null, new Dictionary<string, string?>());
        Assert.Equal(DecisionOutcome.FormPartInvalid, invalid.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(invalid.Message));
        Assert.Equal(WorkflowRequestStatus.PendingApproval, await StatusOfAsync(id));

        // Valid values: saved. A reject of another such request needs no form values.
        Assert.True((await _service.DecideAsync(id, WorkflowAction.Approve, _approver, _approverPosition, null, new Dictionary<string, string?> { ["resolution"] = "انجام شد" })).Saved);
        var other = await AddRequestAsync(fillsPart: 2);
        Assert.True((await _service.DecideAsync(other, WorkflowAction.Reject, _approver, _approverPosition, "no")).Saved);
    }

    [Fact]
    public async Task A_decision_on_a_request_that_changed_after_the_page_loaded_is_refused()
    {
        var id = await AddRequestAsync();
        int seen;
        await using (var db = new ApplicationDbContext(_options))
            seen = (await db.WorkflowRequests.SingleAsync(x => x.Id == id)).Revision;

        // Someone changes the request after the approver's page loaded (here: the requester cancels, which raises the Revision).
        await using (var db = new ApplicationDbContext(_options))
        {
            var request = await db.WorkflowRequests.Include(x => x.Steps).SingleAsync(x => x.Id == id);
            request.Cancel();
            await db.SaveChangesAsync();
        }
        Assert.Equal(DecisionOutcome.NoLongerPending, (await _service.DecideAsync(id, WorkflowAction.Approve, _approver, _approverPosition, null, seenRevision: seen)).Outcome);

        // A request that is still waiting but moved to a newer Revision is refused too, and nothing is written.
        var second = await AddRequestAsync();
        var result = await _service.DecideAsync(second, WorkflowAction.Approve, _approver, _approverPosition, null, seenRevision: -1);
        Assert.Equal(DecisionOutcome.ChangedMeanwhile, result.Outcome);
        Assert.Equal(WorkflowRequestStatus.PendingApproval, await StatusOfAsync(second));

        // With the Revision the page really saw, the decision is saved.
        int current;
        await using (var db = new ApplicationDbContext(_options))
            current = (await db.WorkflowRequests.SingleAsync(x => x.Id == second)).Revision;
        Assert.True((await _service.DecideAsync(second, WorkflowAction.Approve, _approver, _approverPosition, null, seenRevision: current)).Saved);
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
