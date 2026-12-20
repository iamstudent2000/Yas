using YasPortal.Domain.Organization;
using Xunit;

namespace YasPortal.Tests;

// Nobody may deactivate their own account or remove their own administrator flag; only an administrator may change the flag of others.
public sealed class OwnAccountRuleTests
{
    [Fact]
    public void Only_deactivating_or_demoting_yourself_is_refused()
    {
        var me = Guid.NewGuid();
        var other = Guid.NewGuid();
        Assert.NotNull(OwnAccountRule.Refusal(me, me, deactivating: true, removingAdmin: false));
        Assert.NotNull(OwnAccountRule.Refusal(me, me, deactivating: false, removingAdmin: true));
        Assert.Null(OwnAccountRule.Refusal(me, me, deactivating: false, removingAdmin: false));
        Assert.Null(OwnAccountRule.Refusal(me, other, deactivating: true, removingAdmin: true));
    }

    [Fact]
    public void Only_a_system_administrator_may_change_the_administrator_tick()
    {
        // a user manager who is not an administrator cannot promote or demote anyone
        Assert.NotNull(OwnAccountRule.AdminFlagRefusal(actorIsAdmin: false, currentlyAdmin: false, wantsAdmin: true));
        Assert.NotNull(OwnAccountRule.AdminFlagRefusal(actorIsAdmin: false, currentlyAdmin: true, wantsAdmin: false));
        // leaving the tick as it is is always fine
        Assert.Null(OwnAccountRule.AdminFlagRefusal(actorIsAdmin: false, currentlyAdmin: false, wantsAdmin: false));
        Assert.Null(OwnAccountRule.AdminFlagRefusal(actorIsAdmin: false, currentlyAdmin: true, wantsAdmin: true));
        // an administrator may change it
        Assert.Null(OwnAccountRule.AdminFlagRefusal(actorIsAdmin: true, currentlyAdmin: false, wantsAdmin: true));
        Assert.Null(OwnAccountRule.AdminFlagRefusal(actorIsAdmin: true, currentlyAdmin: true, wantsAdmin: false));
    }

    [Fact]
    public void Only_a_system_administrator_may_change_the_password_of_a_system_administrator()
    {
        Assert.NotNull(OwnAccountRule.PasswordResetRefusal(actorIsAdmin: false, targetIsAdmin: true));
        Assert.Null(OwnAccountRule.PasswordResetRefusal(actorIsAdmin: false, targetIsAdmin: false));
        Assert.Null(OwnAccountRule.PasswordResetRefusal(actorIsAdmin: true, targetIsAdmin: true));
        Assert.Null(OwnAccountRule.PasswordResetRefusal(actorIsAdmin: true, targetIsAdmin: false));
    }

    [Fact]
    public void Nobody_may_remove_their_own_access_management_right()
    {
        var me = Guid.NewGuid();
        var other = Guid.NewGuid();
        // losing the right from your own account is refused
        Assert.NotNull(OwnAccountRule.AccessManageLossRefusal(me, me, hadAccessManage: true, willHaveAccessManage: false));
        // keeping it, or never having had it, is fine
        Assert.Null(OwnAccountRule.AccessManageLossRefusal(me, me, hadAccessManage: true, willHaveAccessManage: true));
        Assert.Null(OwnAccountRule.AccessManageLossRefusal(me, me, hadAccessManage: false, willHaveAccessManage: false));
        // changing someone else is fine
        Assert.Null(OwnAccountRule.AccessManageLossRefusal(me, other, hadAccessManage: true, willHaveAccessManage: false));
    }
}
