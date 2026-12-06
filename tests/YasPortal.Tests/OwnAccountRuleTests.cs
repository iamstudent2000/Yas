using YasPortal.Domain.Organization;
using Xunit;

namespace YasPortal.Tests;

// Nobody may deactivate their own account or remove their own administrator flag.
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
}
