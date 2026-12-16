using Microsoft.EntityFrameworkCore;
using Xunit;
using YasPortal.Domain.Delegations;
using YasPortal.Domain.Organization;
using YasPortal.Infrastructure.Persistence;

namespace YasPortal.Tests;

/// <summary>The parent and organisation rules for saving a position, and the open-delegation check for deactivating it (spec §3.2, §3.3).</summary>
public class PositionStructureTests
{
    private static ApplicationDbContext Create() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    // A position saved in the given organisation (and under the given parent, when there is one).
    private static async Task<Position> AddAsync(ApplicationDbContext db, string code, Guid? parentId, Guid? organizationId)
    {
        var position = new Position(code, "سمت " + code, parentId);
        position.ChangeOrganization(organizationId);
        db.Positions.Add(position);
        await db.SaveChangesAsync();
        return position;
    }

    [Fact]
    public async Task A_position_cannot_be_its_own_parent_or_sit_under_its_own_branch()
    {
        await using var db = Create();
        var org = Guid.NewGuid();
        var top = await AddAsync(db, "A", null, org);
        var child = await AddAsync(db, "B", top.Id, org);
        var grandchild = await AddAsync(db, "C", child.Id, org);

        Assert.NotNull(await PositionChangeGuard.StructureProblemAsync(db, top.Id, top.Id, org));
        Assert.NotNull(await PositionChangeGuard.StructureProblemAsync(db, top.Id, grandchild.Id, org));
        Assert.Null(await PositionChangeGuard.StructureProblemAsync(db, grandchild.Id, top.Id, org));
    }

    [Fact]
    public async Task A_new_parent_must_be_active_but_an_existing_switched_off_parent_may_stay()
    {
        await using var db = Create();
        var org = Guid.NewGuid();
        var off = await AddAsync(db, "OFF", null, org);
        var child = await AddAsync(db, "KID", off.Id, org);
        var other = await AddAsync(db, "OTHER", null, org);
        off.Deactivate();
        await db.SaveChangesAsync();

        // Staying under the switched-off parent is fine; choosing it newly is not.
        Assert.Null(await PositionChangeGuard.StructureProblemAsync(db, child.Id, off.Id, org));
        Assert.NotNull(await PositionChangeGuard.StructureProblemAsync(db, other.Id, off.Id, org));
        Assert.NotNull(await PositionChangeGuard.StructureProblemAsync(db, null, off.Id, org));
    }

    [Fact]
    public async Task A_position_must_share_the_organisation_of_its_parent_and_its_children()
    {
        await using var db = Create();
        var orgA = Guid.NewGuid();
        var orgB = Guid.NewGuid();
        var parent = await AddAsync(db, "P", null, orgA);
        var child = await AddAsync(db, "K", parent.Id, orgA);

        Assert.NotNull(await PositionChangeGuard.StructureProblemAsync(db, null, parent.Id, orgB));
        Assert.Null(await PositionChangeGuard.StructureProblemAsync(db, null, parent.Id, orgA));
        // Moving the parent to another organisation would leave its child behind.
        Assert.NotNull(await PositionChangeGuard.StructureProblemAsync(db, parent.Id, null, orgB));
        Assert.Null(await PositionChangeGuard.StructureProblemAsync(db, child.Id, parent.Id, orgA));
    }

    [Fact]
    public async Task An_open_delegation_blocks_but_a_revoked_or_ended_one_does_not()
    {
        await using var db = Create();
        var a = await AddAsync(db, "A", null, null);
        var b = await AddAsync(db, "B", null, null);
        var creator = Guid.NewGuid();
        var today = new DateTime(2026, 12, 16);

        Assert.False(await PositionChangeGuard.HasOpenDelegationAsync(db, a.Id, today));

        var open = new PositionDelegation(a.Id, null, b.Id, today.AddDays(-1), today.AddDays(5), creator, true);
        db.PositionDelegations.Add(open);
        await db.SaveChangesAsync();
        Assert.True(await PositionChangeGuard.HasOpenDelegationAsync(db, a.Id, today));
        Assert.True(await PositionChangeGuard.HasOpenDelegationAsync(db, b.Id, today));   // the receiving position too

        open.Revoke(creator);
        await db.SaveChangesAsync();
        Assert.False(await PositionChangeGuard.HasOpenDelegationAsync(db, a.Id, today));

        db.PositionDelegations.Add(new PositionDelegation(a.Id, null, b.Id, today.AddDays(-9), today.AddDays(-2), creator, true));
        await db.SaveChangesAsync();
        Assert.False(await PositionChangeGuard.HasOpenDelegationAsync(db, a.Id, today));
    }
}
