using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using YasPortal.Domain.Auditing;
using YasPortal.Infrastructure.Authorization;
using YasPortal.Infrastructure.Notifications;
using YasPortal.Infrastructure.Persistence;

namespace YasPortal.Tests;

// Opening the notification list is written to the audit log, but the silent background refresh of an open list is not.
public sealed class NotificationViewAuditTests
{
    [Fact]
    public async Task Opening_the_list_writes_one_audit_row()
    {
        var (options, service) = Create();
        var employeeId = Guid.NewGuid();

        await service.ListAsync(employeeId, false, 1, 20);

        await using var db = new ApplicationDbContext(options);
        var entry = Assert.Single(db.AuditEntries);
        Assert.Equal(AuditActions.NotificationsViewed, entry.Action);
    }

    [Fact]
    public async Task The_silent_refresh_writes_no_audit_row()
    {
        var (options, service) = Create();
        var employeeId = Guid.NewGuid();

        await service.ListAsync(employeeId, false, 1, 20, recordView: false);

        await using var db = new ApplicationDbContext(options);
        Assert.Empty(db.AuditEntries);
    }

    // A notification service wired to a fresh in-memory database and a real audit writer.
    private static (DbContextOptions<ApplicationDbContext> Options, NotificationService Service) Create()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), new InMemoryDatabaseRoot())
            .Options;
        var factory = new Factory(options);
        var writer = new AuditEventWriter(factory, new AuditActorContext(), NullLogger<AuditEventWriter>.Instance);
        return (options, new NotificationService(factory, null!, writer));
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
