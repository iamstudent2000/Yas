using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using YasPortal.Domain.Store;
using YasPortal.Infrastructure.Persistence;
using YasPortal.Infrastructure.Store;
using Xunit;

namespace YasPortal.Tests;

// Tests for the store rules kept in StoreService: group names, item codes and units, the stock ledger (never below zero,
// whole numbers for counted units) and what may be deleted. The test database ignores database transactions, so these tests
// check the rules, not the protection against two people taking the last unit at the same moment.
public sealed class StoreServiceTests
{
    private readonly StoreService _store;
    private readonly DbContextOptions<ApplicationDbContext> _options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options;

    public StoreServiceTests() => _store = new StoreService(new Factory(_options));

    // Creates a group and one item in it (with the given first stock) and returns the item.
    private async Task<StoreItem> AddItemAsync(string code = "A-1", string unit = "عدد", decimal stock = 0)
    {
        var categories = await _store.ListCategoriesAsync(includeInactive: true);
        var category = categories.FirstOrDefault();
        if (category is null)
        {
            Assert.True((await _store.SaveCategoryAsync(null, "لوازم اداری", 1)).Ok);
            category = (await _store.ListCategoriesAsync(includeInactive: true)).Single();
        }
        var saved = await _store.SaveItemAsync(null, code, "کالا " + code, category.Id, unit, null, 0, null, null, false, stock, null);
        Assert.True(saved.Ok, saved.Error);
        await using var db = new ApplicationDbContext(_options);
        return await db.StoreItems.SingleAsync(x => x.Code == code);
    }

    [Fact]
    public async Task Group_name_is_required_and_must_be_unique()
    {
        Assert.False((await _store.SaveCategoryAsync(null, "  ", 1)).Ok);
        Assert.True((await _store.SaveCategoryAsync(null, "لوازم اداری", 1)).Ok);
        Assert.False((await _store.SaveCategoryAsync(null, "لوازم اداری", 2)).Ok);
    }

    [Fact]
    public async Task Item_code_must_be_unique_and_unit_must_come_from_the_list()
    {
        var first = await AddItemAsync("A-1");
        Assert.False((await _store.SaveItemAsync(null, "A-1", "کالای دیگر", first.CategoryId, "عدد", null, 0, null, null, false, 0, null)).Ok);
        Assert.False((await _store.SaveItemAsync(null, "A-2", "کالای دیگر", first.CategoryId, "واحد ساختگی", null, 0, null, null, false, 0, null)).Ok);
    }

    [Fact]
    public async Task First_stock_is_written_to_the_ledger_and_cannot_be_negative()
    {
        var item = await AddItemAsync("A-1", stock: 5);
        Assert.Equal(5m, await _store.StockOfAsync(item.Id));
        var negative = await _store.SaveItemAsync(null, "A-2", "کالا", item.CategoryId, "عدد", null, 0, null, null, false, -1, null);
        Assert.False(negative.Ok);
    }

    [Fact]
    public async Task Issue_is_refused_when_it_would_take_the_stock_below_zero()
    {
        var item = await AddItemAsync(stock: 5);
        Assert.False((await _store.RecordMovementAsync(item.Id, StockMovementKind.Issue, 6, null, null, null)).Ok);
        Assert.Equal(5m, await _store.StockOfAsync(item.Id));
        Assert.True((await _store.RecordMovementAsync(item.Id, StockMovementKind.Issue, 5, null, null, null)).Ok);
        Assert.Equal(0m, await _store.StockOfAsync(item.Id));
    }

    [Fact]
    public async Task Negative_correction_is_refused_below_zero_but_a_return_adds_stock()
    {
        var item = await AddItemAsync(stock: 2);
        Assert.False((await _store.RecordMovementAsync(item.Id, StockMovementKind.Adjustment, -3, null, null, null)).Ok);
        Assert.True((await _store.RecordMovementAsync(item.Id, StockMovementKind.Adjustment, -2, null, null, null)).Ok);
        Assert.True((await _store.RecordMovementAsync(item.Id, StockMovementKind.Return, 4, null, null, null)).Ok);
        Assert.Equal(4m, await _store.StockOfAsync(item.Id));
    }

    [Fact]
    public async Task Counted_units_need_whole_numbers_but_measured_units_may_have_decimals()
    {
        var counted = await AddItemAsync("A-1", "عدد");
        Assert.False((await _store.RecordMovementAsync(counted.Id, StockMovementKind.Receive, 1.5m, null, null, null)).Ok);
        var measured = await AddItemAsync("A-2", "کیلوگرم");
        Assert.True((await _store.RecordMovementAsync(measured.Id, StockMovementKind.Receive, 1.5m, null, null, null)).Ok);
        Assert.Equal(1.5m, await _store.StockOfAsync(measured.Id));
    }

    [Fact]
    public async Task Movement_for_an_unknown_item_or_with_quantity_zero_is_refused()
    {
        Assert.False((await _store.RecordMovementAsync(Guid.NewGuid(), StockMovementKind.Receive, 1, null, null, null)).Ok);
        var item = await AddItemAsync();
        Assert.False((await _store.RecordMovementAsync(item.Id, StockMovementKind.Receive, 0, null, null, null)).Ok);
    }

    [Fact]
    public async Task Group_with_items_and_item_with_history_cannot_be_deleted()
    {
        var item = await AddItemAsync(stock: 3);                                         // has a first-stock row in the ledger
        Assert.False((await _store.DeleteCategoryAsync(item.CategoryId)).Ok);
        Assert.False((await _store.DeleteItemAsync(item.Id)).Ok);

        var empty = await AddItemAsync("A-2");                                           // no stock rows at all
        Assert.True((await _store.DeleteItemAsync(empty.Id)).Ok);
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
