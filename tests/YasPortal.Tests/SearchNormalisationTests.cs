using Microsoft.EntityFrameworkCore;
using Xunit;
using YasPortal.Infrastructure.Persistence;
using YasPortal.Infrastructure.Store;

namespace YasPortal.Tests;

// A store search typed with Arabic letters (ي, ك) finds items saved with the Persian ones (ی, ک).
public sealed class SearchNormalisationTests
{
    [Fact]
    public async Task Store_item_search_typed_with_Arabic_letters_finds_the_Persian_name()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var store = new StoreService(new Factory(options));
        Assert.True((await store.SaveCategoryAsync(null, "لوازم", 1)).Ok);
        var category = (await store.ListCategoriesAsync(includeInactive: true)).Single();
        var saved = await store.SaveItemAsync(null, "K-1", "کیف دستی", category.Id, "عدد", null, 0, null, null, false, 5, null);
        Assert.True(saved.Ok, saved.Error);

        // «كيف» is typed with the Arabic ك and ي; the item name has the Persian ک and ی.
        var found = await store.AllItemsAsync(new StoreItemFilter { Search = "كيف" });

        Assert.Single(found);
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
