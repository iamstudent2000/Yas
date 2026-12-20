using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using YasPortal.Domain.Organization;
using YasPortal.Domain.Store;
using YasPortal.Domain.Workflows;
using YasPortal.Infrastructure.Notifications;
using YasPortal.Infrastructure.Persistence;
using YasPortal.Infrastructure.Store;
using YasPortal.Infrastructure.Workflows;
using Xunit;

namespace YasPortal.Tests;

// Tests for the store ordering rules in StoreOrderService: what a cart line may ask for (stock, per-person limit, request period,
// lottery items, whole numbers), the wording helpers, and the hand-over / undo of an order (stock goes down and comes back, never below zero).
// The test database ignores database transactions, so these check the rules, not two people taking the last unit at the same moment.
public sealed class StoreOrderServiceTests
{
    private static readonly DateTime Today = new(2026, 6, 15);
    private readonly StoreService _store;
    private readonly StoreOrderService _orders;
    private readonly WorkflowService _workflows;
    private readonly DbContextOptions<ApplicationDbContext> _options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options;

    private readonly Guid _employee = Guid.NewGuid();
    private readonly Guid _approverPosition = Guid.NewGuid();
    private readonly Employee _approver = new("EMP-9", "approver", "تاییدکننده", Guid.NewGuid());

    public StoreOrderServiceTests()
    {
        var factory = new Factory(_options);
        var notifications = new NotificationService(factory, null!);
        _workflows = new WorkflowService(factory, notifications);
        _store = new StoreService(factory);
        _orders = new StoreOrderService(factory, _workflows, notifications);
    }

    // Creates one item (with its group, made on first use) and returns it.
    private async Task<StoreItem> AddItemAsync(string code, string unit = "عدد", decimal stock = 0, decimal max = 0, DateTime? opens = null, DateTime? closes = null, bool lottery = false, decimal? price = null)
    {
        var category = (await _store.ListCategoriesAsync(includeInactive: true)).FirstOrDefault();
        if (category is null)
        {
            Assert.True((await _store.SaveCategoryAsync(null, "لوازم", 1)).Ok);
            category = (await _store.ListCategoriesAsync(includeInactive: true)).Single();
        }
        var saved = await _store.SaveItemAsync(null, code, "کالا " + code, category.Id, unit, null, max, opens, closes, lottery, stock, null, price);
        Assert.True(saved.Ok, saved.Error);
        await using var db = new ApplicationDbContext(_options);
        return await db.StoreItems.SingleAsync(x => x.Code == code);
    }

    // The problem text for one wanted line (null = the line is fine).
    private async Task<string?> ProblemAsync(StoreItem item, decimal quantity)
    {
        var result = await _orders.CheckAsync(_employee, new[] { (item.Id, quantity) }, Today);
        return result[item.Id].Problem;
    }

    // Saves an order of the given lines whose approval request is already approved (or left waiting), ready for hand-over.
    private async Task<Guid> AddOrderAsync(bool approved, params (StoreItem Item, decimal Quantity)[] lines)
    {
        var request = new WorkflowRequest(WorkflowTypeCode.StoreOrder, _employee, Guid.NewGuid(), "{}",
            new[] { new WorkflowResolvedStep(Guid.NewGuid(), 1, "تایید", _approverPosition) });
        var total = lines.Sum(l => (l.Item.Price ?? 0) * l.Quantity);
        var order = new StoreOrder(request.Id, _employee, Guid.NewGuid(), null,
            lines.Select(l => new StoreOrderLine(l.Item.Id, l.Item.Code, l.Item.Name, l.Item.Unit, l.Quantity, l.Item.Price)),
            total > 0 ? _employee : null, total > 0 ? DateTime.UtcNow : null);
        await using (var db = new ApplicationDbContext(_options))
        {
            db.WorkflowRequests.Add(request);
            db.StoreOrders.Add(order);
            if (!await db.Employees.AnyAsync(x => x.Id == _approver.Id))
            {
                db.Employees.Add(_approver);
                db.EmployeePositions.Add(new EmployeePosition(_approver.Id, _approverPosition));
            }
            await db.SaveChangesAsync();
        }
        if (approved) Assert.True((await _workflows.DecideAsync(request.Id, WorkflowAction.Approve, _approver.Id, _approverPosition, null)).Saved);
        return order.Id;
    }

    private async Task<decimal> StockOfAsync(StoreItem item)
    {
        await using var db = new ApplicationDbContext(_options);
        return await db.StoreStockMovements.Where(m => m.ItemId == item.Id).SumAsync(m => m.Delta);
    }

    [Fact]
    public async Task A_line_within_stock_is_fine_and_more_than_stock_is_refused()
    {
        var item = await AddItemAsync("S-1", stock: 5);

        Assert.Null(await ProblemAsync(item, 5));
        Assert.NotNull(await ProblemAsync(item, 6));
        var check = (await _orders.CheckAsync(_employee, new[] { (item.Id, 1m) }, Today))[item.Id];
        Assert.Equal(5, check.Stock);
    }

    [Fact]
    public async Task Quantity_must_be_positive_with_three_decimals_at_most_and_whole_for_counted_units()
    {
        var counted = await AddItemAsync("Q-1", "عدد", stock: 10);
        var measured = await AddItemAsync("Q-2", "کیلوگرم", stock: 10);

        Assert.NotNull(await ProblemAsync(counted, 0));
        Assert.NotNull(await ProblemAsync(counted, -1));
        Assert.NotNull(await ProblemAsync(counted, 1.5m));
        Assert.Null(await ProblemAsync(measured, 1.5m));
        Assert.NotNull(await ProblemAsync(measured, 1.2345m));
    }

    [Fact]
    public async Task The_per_person_limit_counts_what_was_asked_for_but_not_yet_received()
    {
        var item = await AddItemAsync("L-1", stock: 10, max: 3);

        Assert.Null(await ProblemAsync(item, 3));
        Assert.NotNull(await ProblemAsync(item, 4));

        // two units are already on a waiting order: only one more fits under the limit
        await AddOrderAsync(approved: false, (item, 2));
        Assert.NotNull(await ProblemAsync(item, 2));
        Assert.Null(await ProblemAsync(item, 1));
        // a different person is not held back by it
        var other = await _orders.CheckAsync(Guid.NewGuid(), new[] { (item.Id, 3m) }, Today);
        Assert.Null(other[item.Id].Problem);
    }

    [Fact]
    public async Task The_request_period_must_be_open_and_lottery_items_cannot_be_ordered_directly()
    {
        var future = await AddItemAsync("W-1", stock: 5, opens: Today.AddDays(5));
        var past = await AddItemAsync("W-2", stock: 5, closes: Today.AddDays(-5));
        var open = await AddItemAsync("W-3", stock: 5, opens: Today.AddDays(-5), closes: Today.AddDays(5));
        // a lottery item must have an end date for its request period
        var lottery = await AddItemAsync("W-4", stock: 5, closes: Today.AddDays(5), lottery: true);

        Assert.NotNull(await ProblemAsync(future, 1));
        Assert.NotNull(await ProblemAsync(past, 1));
        Assert.Null(await ProblemAsync(open, 1));
        Assert.NotNull(await ProblemAsync(lottery, 1));
    }

    [Fact]
    public async Task An_unknown_item_is_refused_and_the_current_price_is_reported()
    {
        var priced = await AddItemAsync("P-1", stock: 5, price: 1000);
        var checks = await _orders.CheckAsync(_employee, new[] { (priced.Id, 1m), (Guid.NewGuid(), 1m) }, Today);

        Assert.Equal(1000, checks[priced.Id].UnitPrice);
        Assert.Equal(2, checks.Count);
        Assert.Single(checks.Values, c => c.Problem is not null);
    }

    [Fact]
    public void Wording_helpers_show_the_total_and_refuse_a_changed_amount()
    {
        var lines = new[] { new StoreOrderLineView("A-1", "کالا", "عدد", 2, 1000m), new StoreOrderLineView("A-2", "رایگان", "عدد", 1) };
        var text = StoreOrderService.Summarize(lines);
        Assert.Contains("کالا", text);
        Assert.Contains("مبلغ نهایی", text);
        // an order that costs nothing has no final-price line
        Assert.DoesNotContain("مبلغ نهایی", StoreOrderService.Summarize(new[] { new StoreOrderLineView("A-2", "رایگان", "عدد", 1) }));

        Assert.Null(StoreOrderService.ChangedAmountMessage(2000, 2000));
        Assert.Null(StoreOrderService.ChangedAmountMessage(2000, null));
        Assert.NotNull(StoreOrderService.ChangedAmountMessage(2500, 2000));

        Assert.Equal("تحویل داده شد", StoreOrderService.StatusText(WorkflowRequestStatus.Approved, true));
        Assert.Equal("تایید شده، در انتظار تحویل", StoreOrderService.StatusText(WorkflowRequestStatus.Approved, false));
    }

    [Fact]
    public async Task Hand_over_takes_stock_out_once_and_undo_puts_it_back()
    {
        var item = await AddItemAsync("H-1", stock: 10);
        var orderId = await AddOrderAsync(approved: true, (item, 4));

        Assert.True((await _orders.IssueAsync(orderId, _approver.Id, null)).Ok);
        Assert.Equal(6, await StockOfAsync(item));
        // handing over twice is refused and takes nothing more
        Assert.False((await _orders.IssueAsync(orderId, _approver.Id, null)).Ok);
        Assert.Equal(6, await StockOfAsync(item));

        // undo needs a reason, then returns the quantities and the order can be handed over again
        Assert.False((await _orders.UndoIssueAsync(orderId, _approver.Id, "  ")).Ok);
        Assert.True((await _orders.UndoIssueAsync(orderId, _approver.Id, "اشتباه بود")).Ok);
        Assert.Equal(10, await StockOfAsync(item));
        Assert.False((await _orders.UndoIssueAsync(orderId, _approver.Id, "دوباره")).Ok);
        Assert.True((await _orders.IssueAsync(orderId, _approver.Id, null)).Ok);
        Assert.Equal(6, await StockOfAsync(item));
    }

    [Fact]
    public async Task Hand_over_is_refused_when_not_approved_or_when_any_line_is_short()
    {
        var item = await AddItemAsync("H-2", stock: 3);
        var waiting = await AddOrderAsync(approved: false, (item, 1));
        Assert.False((await _orders.IssueAsync(waiting, _approver.Id, null)).Ok);

        // stock fell short after the order was approved: nothing is written
        var big = await AddOrderAsync(approved: true, (item, 5));
        var result = await _orders.IssueAsync(big, _approver.Id, null);
        Assert.False(result.Ok);
        Assert.Equal(3, await StockOfAsync(item));
        Assert.False((await _orders.IssueAsync(Guid.NewGuid(), _approver.Id, null)).Ok);
    }

    [Fact]
    public async Task An_order_that_costs_money_is_not_handed_over_without_a_matching_deduction_agreement()
    {
        var item = await AddItemAsync("H-3", stock: 5, price: 1000);
        var orderId = await AddOrderAsync(approved: true, (item, 2));
        // the agreement on record is for another amount (as if the price changed afterwards): hand-over is refused
        await using (var db = new ApplicationDbContext(_options))
        {
            var order = await db.StoreOrders.Include(x => x.Lines).SingleAsync(x => x.Id == orderId);
            db.Entry(order).Property(x => x.SalaryDeductionAcceptedAmount).CurrentValue = 1m;
            await db.SaveChangesAsync();
        }

        Assert.False((await _orders.IssueAsync(orderId, _approver.Id, null)).Ok);
        Assert.Equal(5, await StockOfAsync(item));
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }

    // The database keeps an amount of 1 as 1.000; sending the same order again must still be recognised as a duplicate.
    [Fact]
    public async Task The_same_order_sent_again_is_refused_even_when_the_stored_amount_has_trailing_zeros()
    {
        var item = await AddItemAsync("DUP-1", stock: 10);
        await AddOrderAsync(false, (item, 1.000m));
        var result = await _orders.PlaceAsync(_employee, Guid.NewGuid(), new[] { (item.Id, 1m) }, null, Today);
        Assert.False(result.Ok);
        Assert.Contains("همین سفارش", result.Error);
    }
}
