using YasPortal.Application.Authorization;
using Xunit;

namespace YasPortal.Tests;

// Every permission must be listed under a Persian area heading on the permission pages (never an English first word).
public sealed class PermissionAreaNameTests
{
    [Fact]
    public void Every_catalog_permission_has_a_persian_area_name()
    {
        foreach (var code in PermissionCatalog.Codes)
        {
            var name = PermissionCatalog.AreaName(code);
            var firstWord = code.Split('.', 2)[0];
            Assert.True(name != firstWord, $"The area of {code} has no Persian name.");
        }
    }

    [Fact]
    public void An_unknown_area_shows_its_own_first_word()
    {
        Assert.Equal("Unknown", PermissionCatalog.AreaName("Unknown.Thing.View"));
    }
}
