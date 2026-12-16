using Microsoft.EntityFrameworkCore;
using Xunit;
using YasPortal.Domain.Auditing;
using YasPortal.Infrastructure.Persistence;

namespace YasPortal.Tests;

/// <summary>The "most used pages" of one person are counted from the page-view events.</summary>
public class FrequentPagesTests
{
    [Fact]
    public void Pages_are_counted_without_case_and_closing_slash_and_ordered_by_views()
    {
        var rows = new string?[]
        {
            "{\"path\":\"/store\"}", "{\"path\":\"/Store/\"}", "{\"Path\":\"/requests/mine\"}", "{\"path\":\"/store\"}",
            null, "", "not json", "{\"other\":1}", "{\"path\":5}",
        };
        var ranked = FrequentPages.Rank(rows);
        Assert.Equal(2, ranked.Count);
        Assert.Equal(new FrequentPages.PageCount("/store", 3), ranked[0]);
        Assert.Equal(new FrequentPages.PageCount("/requests/mine", 1), ranked[1]);
    }

    [Fact]
    public async Task Only_the_persons_own_recent_page_views_are_counted()
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var me = Guid.NewGuid();
        var other = Guid.NewGuid();
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        db.AuditEntries.Add(new AuditEntry(me, null, AuditActions.PageViewed, AuditEntityTypes.Access, null, null, "{\"path\":\"/store\"}", now.AddDays(-1)));
        db.AuditEntries.Add(new AuditEntry(me, null, AuditActions.PageViewed, AuditEntityTypes.Access, null, null, "{\"path\":\"/store\"}", now.AddDays(-2)));
        db.AuditEntries.Add(new AuditEntry(me, null, AuditActions.PageViewed, AuditEntityTypes.Access, null, null, "{\"path\":\"/old\"}", now.AddDays(-200)));
        db.AuditEntries.Add(new AuditEntry(other, null, AuditActions.PageViewed, AuditEntityTypes.Access, null, null, "{\"path\":\"/phone-book\"}", now.AddDays(-1)));
        db.AuditEntries.Add(new AuditEntry(me, null, AuditActions.Searched, AuditEntityTypes.Report, "/x", null, "{\"path\":\"/x\"}", now.AddDays(-1)));
        await db.SaveChangesAsync();

        var ranked = await FrequentPages.ForEmployeeAsync(db, me, now.AddDays(-90));
        Assert.Single(ranked);
        Assert.Equal(new FrequentPages.PageCount("/store", 2), ranked[0]);
    }
}
