using YasPortal.Domain.Organization;
using YasPortal.Infrastructure.Authorization;
using Xunit;

namespace YasPortal.Tests;

// Tests for the check that decides whether a signed-in cookie still matches the database (active person, same admin flag, still holding the chosen position, same password, same permissions).
public sealed class IdentitySnapshotValidatorTests
{
    // A person with one position; the position is added to the person's list the way the database would load it.
    private static (Employee Employee, EmployeePosition Assignment) PersonWithPosition(bool isAdmin = false)
    {
        var employee = new Employee("EMP-1", "user1", "User One", Guid.NewGuid(), isAdmin);
        var assignment = new EmployeePosition(employee.Id, Guid.NewGuid());
        employee.Positions.Add(assignment);
        return (employee, assignment);
    }

    [Fact]
    public void Active_person_holding_the_chosen_position_is_valid()
    {
        var (employee, assignment) = PersonWithPosition();
        Assert.True(IdentitySnapshotValidator.IsStillValid(employee, false, assignment.PositionId, PasswordStamp.Of(employee)));
    }

    [Fact]
    public void Missing_person_is_not_valid()
        => Assert.False(IdentitySnapshotValidator.IsStillValid(null, false, Guid.NewGuid(), PasswordStamp.Of(null)));

    [Fact]
    public void Deactivated_person_is_not_valid()
    {
        var (employee, assignment) = PersonWithPosition();
        employee.Deactivate();
        Assert.False(IdentitySnapshotValidator.IsStillValid(employee, false, assignment.PositionId, PasswordStamp.Of(employee)));
    }

    [Fact]
    public void Changed_admin_flag_is_not_valid_in_either_direction()
    {
        var (normal, assignment) = PersonWithPosition();
        normal.SetAdmin(true);                                                         // became admin after sign-in
        Assert.False(IdentitySnapshotValidator.IsStillValid(normal, false, assignment.PositionId, PasswordStamp.Of(normal)));

        var (admin, _) = PersonWithPosition(isAdmin: true);
        admin.SetAdmin(false);                                                         // lost admin after sign-in
        Assert.False(IdentitySnapshotValidator.IsStillValid(admin, true, null, PasswordStamp.Of(admin)));
    }

    [Fact]
    public void Ended_or_unknown_position_is_not_valid_for_a_non_admin()
    {
        var (employee, assignment) = PersonWithPosition();
        Assert.False(IdentitySnapshotValidator.IsStillValid(employee, false, Guid.NewGuid(), PasswordStamp.Of(employee)));   // never held
        Assert.False(IdentitySnapshotValidator.IsStillValid(employee, false, null, PasswordStamp.Of(employee)));             // none chosen
        assignment.End();
        Assert.False(IdentitySnapshotValidator.IsStillValid(employee, false, assignment.PositionId, PasswordStamp.Of(employee)));
    }

    [Fact]
    public void Admin_needs_no_position()
    {
        var (admin, _) = PersonWithPosition(isAdmin: true);
        Assert.True(IdentitySnapshotValidator.IsStillValid(admin, true, null, PasswordStamp.Of(admin)));
    }

    [Fact]
    public void A_changed_password_ends_the_older_sign_in()
    {
        var (employee, assignment) = PersonWithPosition();
        employee.SetPasswordHash("hash-one");
        var stampAtSignIn = PasswordStamp.Of(employee);
        Assert.True(IdentitySnapshotValidator.IsStillValid(employee, false, assignment.PositionId, stampAtSignIn));

        employee.SetPasswordHash("hash-two");   // an administrator resets the password
        Assert.False(IdentitySnapshotValidator.IsStillValid(employee, false, assignment.PositionId, stampAtSignIn));
    }

    [Fact]
    public void A_cookie_without_a_password_stamp_is_not_valid()
    {
        var (employee, assignment) = PersonWithPosition();
        employee.SetPasswordHash("hash-one");
        Assert.False(IdentitySnapshotValidator.IsStillValid(employee, false, assignment.PositionId, null));
    }

    [Fact]
    public void A_removed_permission_is_noticed_but_a_granted_one_is_ignored()
    {
        Assert.True(IdentitySnapshotValidator.AnyPermissionRemoved(["A.View", "B.Manage"], ["A.View"]));                 // one was taken away
        Assert.False(IdentitySnapshotValidator.AnyPermissionRemoved(["A.View"], ["A.View", "B.Manage"]));                // one was only granted
        Assert.False(IdentitySnapshotValidator.AnyPermissionRemoved(["A.View", "B.Manage"], ["b.manage", "a.view"]));    // order and capitals do not matter
    }

    [Fact]
    public void Each_problem_gets_its_own_reason_and_a_valid_sign_in_gets_none()
    {
        var (employee, assignment) = PersonWithPosition();
        employee.SetPasswordHash("hash-one");
        var stamp = PasswordStamp.Of(employee);
        Assert.Null(IdentitySnapshotValidator.InvalidReason(employee, false, assignment.PositionId, stamp));

        Assert.Contains("غیرفعال", IdentitySnapshotValidator.InvalidReason(null, false, assignment.PositionId, stamp));
        Assert.Contains("نقش", IdentitySnapshotValidator.InvalidReason(employee, true, assignment.PositionId, stamp));
        Assert.Contains("رمز عبور", IdentitySnapshotValidator.InvalidReason(employee, false, assignment.PositionId, "old"));
        Assert.Contains("سمت", IdentitySnapshotValidator.InvalidReason(employee, false, Guid.NewGuid(), stamp));
    }
}
