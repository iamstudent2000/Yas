using Microsoft.EntityFrameworkCore;
using YasPortal.Domain.Authorization;
using YasPortal.Domain.Organization;
using YasPortal.Infrastructure.Authorization;
using YasPortal.Infrastructure.Persistence;
using Xunit;

namespace YasPortal.Tests;

// Tests for "who holds this permission": the same rules as the sign-in snapshot, but read from the people's side.
public sealed class PermissionHoldersTests : IAsyncDisposable
{
    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Position _position = new("POS-A", "Position A");
    private readonly Guid _organizationId = Guid.NewGuid();

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    // A permission in the database.
    private Permission AddPermission(string code)
    {
        var permission = new Permission(code, code);
        _db.Permissions.Add(permission);
        return permission;
    }

    // A person; a non-admin also holds the test position right now.
    private Employee AddPerson(string username, bool isAdmin = false, bool holdsPosition = true)
    {
        var employee = new Employee("EMP-" + username, username, "Name " + username, _organizationId, isAdmin);
        _db.Employees.Add(employee);
        if (!isAdmin && holdsPosition)
            _db.EmployeePositions.Add(new EmployeePosition(employee.Id, _position.Id));
        return employee;
    }

    [Fact]
    public async Task Position_holder_is_listed_once_with_every_way_of_holding_it()
    {
        var permission = AddPermission("Requests.Own.View");
        var group = new PermissionGroup("GRP-1", "Group One");
        _db.PermissionGroups.Add(group);
        _db.PermissionGroupPermissions.Add(new PermissionGroupPermission(group.Id, permission.Id));
        var person = AddPerson("ali");
        _db.UserPositionPermissions.Add(new UserPositionPermission(person.Id, _position.Id, permission.Id));
        _db.UserPositionPermissionGroups.Add(new UserPositionPermissionGroup(person.Id, _position.Id, group.Id));
        await _db.SaveChangesAsync();

        var holder = Assert.Single(await PermissionHolders.ListAsync(_db, permission.Id));

        Assert.Equal(person.Id, holder.EmployeeId);
        Assert.Equal("Position A", holder.PositionName);
        Assert.Contains("مستقیم", holder.Via);
        Assert.Contains("Group One", holder.Via);
    }

    [Fact]
    public async Task Administrator_counts_only_through_the_account_not_through_a_position()
    {
        var permission = AddPermission("Admin.Users.View");
        var admin = AddPerson("root", isAdmin: true);
        _db.EmployeePermissions.Add(new EmployeePermission(admin.Id, permission.Id));
        var otherAdmin = AddPerson("root2", isAdmin: true);
        _db.UserPositionPermissions.Add(new UserPositionPermission(otherAdmin.Id, _position.Id, permission.Id));   // must not count
        await _db.SaveChangesAsync();

        var holder = Assert.Single(await PermissionHolders.ListAsync(_db, permission.Id));

        Assert.Equal(admin.Id, holder.EmployeeId);
        Assert.True(holder.IsAdmin);
        Assert.Equal("", holder.PositionName);
    }

    [Fact]
    public async Task Inactive_people_and_ended_positions_do_not_count()
    {
        var permission = AddPermission("Requests.Own.View");
        var inactive = AddPerson("inactive");
        inactive.Deactivate();
        var notHolding = AddPerson("gone", holdsPosition: false);   // still has the grant, but no longer holds the position
        _db.UserPositionPermissions.Add(new UserPositionPermission(inactive.Id, _position.Id, permission.Id));
        _db.UserPositionPermissions.Add(new UserPositionPermission(notHolding.Id, _position.Id, permission.Id));
        await _db.SaveChangesAsync();

        Assert.Empty(await PermissionHolders.ListAsync(_db, permission.Id));
    }

    [Fact]
    public async Task The_manage_permission_also_gives_the_view_permission()
    {
        var view = AddPermission("Admin.Users.View");
        var manage = AddPermission("Admin.Users.Manage");
        var person = AddPerson("boss", isAdmin: true);
        _db.EmployeePermissions.Add(new EmployeePermission(person.Id, manage.Id));
        await _db.SaveChangesAsync();

        var holder = Assert.Single(await PermissionHolders.ListAsync(_db, view.Id));

        Assert.Contains("مدیریت", holder.Via);
        Assert.Empty(await PermissionHolders.ListAsync(_db, Guid.NewGuid()));   // an unknown permission has no holders
    }
}
