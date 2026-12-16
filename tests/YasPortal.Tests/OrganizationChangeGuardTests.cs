using Microsoft.EntityFrameworkCore;
using Xunit;
using YasPortal.Domain.Organization;
using YasPortal.Infrastructure.Persistence;

namespace YasPortal.Tests;

/// <summary>An organisation with employees or positions cannot be switched off.</summary>
public class OrganizationChangeGuardTests
{
    private static ApplicationDbContext Create() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task An_empty_organisation_may_be_deactivated()
    {
        await using var db = Create();
        Assert.Null(await OrganizationChangeGuard.DeactivationProblemAsync(db, Guid.NewGuid()));
    }

    [Fact]
    public async Task An_organisation_with_a_position_may_not_be_deactivated()
    {
        await using var db = Create();
        var organizationId = Guid.NewGuid();
        var position = new Position("P1", "سمت", null);
        position.ChangeOrganization(organizationId);
        db.Positions.Add(position);
        await db.SaveChangesAsync();

        Assert.NotNull(await OrganizationChangeGuard.DeactivationProblemAsync(db, organizationId));
        Assert.Null(await OrganizationChangeGuard.DeactivationProblemAsync(db, Guid.NewGuid()));
    }
}
