using Xunit;
using YasPortal.Application.Authorization;
using YasPortal.Domain.Organization;
using YasPortal.Domain.Security;

namespace YasPortal.Tests;

// Password policy tests: the administrator-configurable rules (length, digits, character types, username and common passwords), the text that describes them, avatars, and the permissions that guard the policy page.
public class PasswordPolicyTests
{
    private static PasswordPolicy Make(int min = 8, int max = 128, bool upper = false, bool lower = false, bool digit = false,
        bool symbol = false, bool username = false, bool common = false)
    {
        var p = PasswordPolicy.CreateDefault();
        p.Update(min, max, upper, lower, digit, symbol, username, common, true);
        return p;
    }

    [Fact]
    public void Default_policy_needs_eight_characters_and_a_digit()
    {
        var p = PasswordPolicy.CreateDefault();
        Assert.Equal(8, p.MinLength);
        Assert.NotEmpty(p.Validate("abcdefgh"));
        Assert.NotEmpty(p.Validate("a1"));
        Assert.Empty(p.Validate("abcdefg1"));
    }

    [Fact]
    public void Length_limits_are_enforced()
    {
        var p = Make(min: 6, max: 10);
        Assert.NotEmpty(p.Validate("12345"));
        Assert.Empty(p.Validate("123456"));
        Assert.Empty(p.Validate("1234567890"));
        Assert.NotEmpty(p.Validate("12345678901"));
    }

    [Fact]
    public void Character_classes_are_required_only_when_enabled()
    {
        var p = Make(min: 4, upper: true, lower: true, digit: true, symbol: true);
        Assert.Equal(3, p.Validate("aaaa").Count); // no upper, no digit, no symbol
        Assert.Empty(p.Validate("aB3!"));
        Assert.Single(p.Validate("aB3x"));
        Assert.Empty(Make(min: 4).Validate("aaaa"));
    }

    [Fact]
    public void Username_and_common_passwords_can_be_rejected()
    {
        var p = Make(min: 4, username: true, common: true);
        Assert.NotEmpty(p.Validate("xxAliceXX", "alice"));
        Assert.Empty(p.Validate("xxBobXX", "alice"));
        Assert.NotEmpty(p.Validate("Password123"));
        Assert.Empty(Make(min: 4).Validate("password123"));
    }

    [Fact]
    public void Update_rejects_impossible_limits()
    {
        var p = PasswordPolicy.CreateDefault();
        Assert.Throws<ArgumentOutOfRangeException>(() => p.Update(2, 20, false, false, false, false, false, false, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.Update(10, 9, false, false, false, false, false, false, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.Update(8, 500, false, false, false, false, false, false, false));
    }

    [Fact]
    public void Login_lock_settings_have_defaults_and_refuse_values_outside_the_limits()
    {
        var p = PasswordPolicy.CreateDefault();
        Assert.Equal(5, p.MaxFailedLogins);
        Assert.Equal(10, p.LockoutMinutes);

        p.UpdateLoginLock(0, 30);   // 0 wrong passwords switches the lock off
        Assert.Equal(0, p.MaxFailedLogins);
        Assert.Equal(30, p.LockoutMinutes);

        Assert.Throws<ArgumentOutOfRangeException>(() => p.UpdateLoginLock(-1, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.UpdateLoginLock(PasswordPolicy.HighestMaxFailedLogins + 1, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.UpdateLoginLock(5, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.UpdateLoginLock(5, PasswordPolicy.HighestLockoutMinutes + 1));
    }

    [Fact]
    public void Generated_temporary_passwords_follow_the_policy()
    {
        var strict = Make(min: 20, upper: true, lower: true, digit: true, symbol: true);
        for (var i = 0; i < 50; i++)
        {
            var password = strict.GenerateTemporary("ali.rezaei");
            Assert.Empty(strict.Validate(password, "ali.rezaei"));
            Assert.True(password.Length >= 20);
        }

        var normal = PasswordPolicy.CreateDefault();
        Assert.Empty(normal.Validate(normal.GenerateTemporary("reza"), "reza"));
        Assert.NotEqual(normal.GenerateTemporary(), normal.GenerateTemporary());   // random every time
    }

    [Fact]
    public void Describe_lists_the_active_rules()
    {
        var lines = Make(min: 10, digit: true, symbol: true).Describe();
        Assert.Contains(lines, x => x.Contains("10"));
        Assert.Contains(lines, x => x.Contains("رقم"));
        Assert.Contains(lines, x => x.Contains("نماد"));
        Assert.DoesNotContain(lines, x => x.Contains("حرف بزرگ"));
    }

    [Fact]
    public void Employee_avatar_can_be_set_and_cleared()
    {
        var e = new Employee("E1", "u1", "Name", Guid.NewGuid());
        Assert.Null(e.AvatarKey);
        e.SetAvatar(" rocket ");
        Assert.Equal("rocket", e.AvatarKey);
        e.SetAvatar(null);
        Assert.Null(e.AvatarKey);
        Assert.Throws<ArgumentException>(() => e.SetAvatar(new string('x', 41)));
    }

    [Fact]
    public void The_password_permissions_are_in_the_catalog_once_and_manage_implies_view()
    {
        foreach (var code in new[] { Perm.AdminPasswordPolicyView, Perm.AdminPasswordPolicyManage, Perm.AdminUsersPasswordSet })
            Assert.Single(PermissionCatalog.All, x => x.Code == code);
        Assert.Equal(Perm.AdminPasswordPolicyManage, Perm.ManageFor(Perm.AdminPasswordPolicyView));
        Assert.Equal(PermissionCatalog.All.Count, PermissionCatalog.Codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
