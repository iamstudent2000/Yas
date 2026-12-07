using Microsoft.EntityFrameworkCore;
using Xunit;
using YasPortal.Infrastructure.Persistence;
using YasPortal.Infrastructure.Store;

namespace YasPortal.Tests;

// A store search typed with Arabic letters (ي, ك) or with the other kind of digits finds items saved with the Persian letters or the other digits.
public sealed class SearchNormalisationTests
{
    // A store with one item whose name has Persian digits and whose code has Latin digits.
    private static async Task<StoreService> StoreWithItemAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var store = new StoreService(new Factory(options));
        Assert.True((await store.SaveCategoryAsync(null, "لوازم", 1)).Ok);
        var category = (await store.ListCategoriesAsync(includeInactive: true)).Single();
        var saved = await store.SaveItemAsync(null, "K-1", "کیف دستی ۲", category.Id, "عدد", null, 0, null, null, false, 5, null);
        Assert.True(saved.Ok, saved.Error);
        return store;
    }

    [Fact]
    public async Task Store_item_search_typed_with_Arabic_letters_finds_the_Persian_name()
    {
        var store = await StoreWithItemAsync();
        // «كيف» is typed with the Arabic ك and ي; the item name has the Persian ک and ی.
        Assert.Single(await store.AllItemsAsync(new StoreItemFilter { Search = "كيف" }));
    }

    [Fact]
    public async Task Store_item_search_finds_digits_typed_in_the_other_form()
    {
        var store = await StoreWithItemAsync();
        // The code is saved with a Latin 1; the search is typed with the Persian ۱.
        Assert.Single(await store.AllItemsAsync(new StoreItemFilter { Search = "K-۱" }));
        // The name is saved with a Persian ۲; the search is typed with a Latin 2.
        Assert.Single(await store.AllItemsAsync(new StoreItemFilter { Search = "دستی 2" }));
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
