using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using YasPortal.Application.Authorization;
using YasPortal.Domain.Authorization;
using YasPortal.Domain.Notifications;
using YasPortal.Domain.Organization;
using YasPortal.Domain.Store;
using YasPortal.Domain.Workflows;
using YasPortal.Infrastructure.Notifications;
using YasPortal.Infrastructure.Persistence;
using YasPortal.Infrastructure.Store;
using YasPortal.Infrastructure.Workflows;

namespace YasPortal.Tests;

// Tests for two "who is still valid" rules in the store:
// the lottery leaves out people who were deactivated or left their position (the summary shows them; a draw with nobody able to win
// finishes only when the storekeeper chooses to end it without winners), and the "order ready" notice
// goes only to storekeepers who still hold the position their hand-over permission was given on.
public sealed class StorePeopleTests
{
    private readonly DbContextOptions<ApplicationDbContext> _options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options;

    [Fact]
    public async Task Lottery_shows_an_invalid_applicant_and_only_finishes_without_winners_when_the_storekeeper_chooses()
    {
        var factory = new Factory(_options);
        var notifications = new NotificationService(factory, null!);
        var lottery = new StoreLotteryService(factory, new WorkflowService(factory, notifications), notifications);
        var store = new StoreService(factory);

        Assert.True((await store.SaveCategoryAsync(null, "لوازم", 1)).Ok);
        var category = (await store.ListCategoriesAsync(includeInactive: true)).Single();
        // A lottery item whose request period ended two days ago, with stock to give out.
        var saved = await store.SaveItemAsync(null, "L-1", "کالای قرعه‌کشی", category.Id, "عدد", null, 0, null, DateTime.Today.AddDays(-2), true, 5, null);
        Assert.True(saved.Ok, saved.Error);

        // The only applicant applied while active, and was deactivated afterwards (which also ends their position assignment).
        var person = new Employee("E-1", "gone", "رفته", Guid.NewGuid());
        var position = Guid.NewGuid();
        Guid itemId;
        await using (var db = new ApplicationDbContext(_options))
        {
            itemId = (await db.StoreItems.SingleAsync(x => x.Code == "L-1")).Id;
            db.Employees.Add(person);
            db.EmployeePositions.Add(new EmployeePosition(person.Id, position));
            db.StoreLotteryEntries.Add(new StoreLotteryEntry(itemId, person.Id, position, 1));
            await db.SaveChangesAsync();
        }
        await using (var db = new ApplicationDbContext(_options))
        {
            var loaded = await db.Employees.Include(x => x.Positions).SingleAsync(x => x.Id == person.Id);
            loaded.Deactivate();
            await db.SaveChangesAsync();
        }

        // The summary shows the application as invalid, with a reason.
        Assert.NotNull((await lottery.ApplicantsAsync(itemId)).Single().InvalidReason);
        var waiting = (await lottery.WaitingItemsAsync(DateTime.Today)).Single();
        Assert.Equal((1, 0), (waiting.Applicants, waiting.ValidApplicants));

        // Without the storekeeper's choice the draw is refused and nothing changes.
        Assert.False((await lottery.DrawAsync(itemId, Guid.NewGuid(), DateTime.Today)).Ok);
        await using (var before = new ApplicationDbContext(_options))
            Assert.Equal(LotteryEntryStatus.Applied, (await before.StoreLotteryEntries.SingleAsync()).Status);

        // When the storekeeper chooses to finish without winners, nobody wins and the application is closed as lost.
        var result = await lottery.DrawAsync(itemId, Guid.NewGuid(), DateTime.Today, allowNoWinners: true);
        Assert.True(result.Ok, result.Error);
        Assert.Equal(0, result.Winners);
        Assert.Single(result.InvalidNames!);
        await using var check = new ApplicationDbContext(_options);
        Assert.Equal(LotteryEntryStatus.Lost, (await check.StoreLotteryEntries.SingleAsync()).Status);
    }

    [Fact]
    public async Task Order_ready_notice_skips_a_storekeeper_who_left_the_position_the_permission_was_given_on()
    {
        var permission = new Permission(Perm.StoreOrdersIssue, "تحویل سفارش");
        var stays = new Employee("K-1", "stays", "انباردار فعلی", Guid.NewGuid());
        var left = new Employee("K-2", "left", "انباردار سابق", Guid.NewGuid());
        var stayPosition = Guid.NewGuid();
        var oldPosition = Guid.NewGuid();
        var approverPosition = Guid.NewGuid();

        var request = new WorkflowRequest(WorkflowTypeCode.StoreOrder, Guid.NewGuid(), Guid.NewGuid(), "{}",
            new[] { (Guid.NewGuid(), 1, "مدیر", approverPosition) });

        await using var db = new ApplicationDbContext(_options);
        db.Permissions.Add(permission);
        db.Employees.AddRange(stays, left);
        db.EmployeePositions.Add(new EmployeePosition(stays.Id, stayPosition));
        var ended = new EmployeePosition(left.Id, oldPosition);
        ended.End();
        db.EmployeePositions.Add(ended);
        db.UserPositionPermissions.Add(new UserPositionPermission(stays.Id, stayPosition, permission.Id));
        db.UserPositionPermissions.Add(new UserPositionPermission(left.Id, oldPosition, permission.Id));
        // The request's last approval is what tells the storekeepers.
        db.WorkflowRequests.Add(request);
        request.Approve(request.Steps.Single().Id, Guid.NewGuid(), null);
        await db.SaveChangesAsync();

        await new NotificationService(new Factory(_options), null!).StageAsync(db, request, WorkflowNotificationEvent.StepApproved);
        await db.SaveChangesAsync();

        var told = await db.Notifications.Where(n => n.Kind == NotificationKind.StoreOrderReady).Select(n => n.RecipientEmployeeId).ToListAsync();
        Assert.Equal([stays.Id], told);
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
