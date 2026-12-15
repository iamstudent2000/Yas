using YasPortal.Infrastructure.Authorization;
using Xunit;

namespace YasPortal.Tests;

// Tests for the lock on wrong passwords: the allowed number and the lock time come from the administrator's settings.
public sealed class LoginThrottleTests
{
    private const int Max = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(10);

    // A clock the test moves by hand.
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Records the given number of wrong passwords for a username.
    private static void Fail(LoginThrottle throttle, string username, int times)
    {
        for (var i = 0; i < times; i++)
            throttle.RecordFailure(username, Max, LockTime);
    }

    [Fact]
    public void Username_is_locked_after_the_allowed_number_of_wrong_passwords()
    {
        var throttle = new LoginThrottle(new ManualTime());
        Fail(throttle, "ali", Max - 1);
        Assert.False(throttle.IsLocked("ali"));

        Fail(throttle, "ali", 1);

        Assert.True(throttle.IsLocked("ali"));
        Assert.True(throttle.IsLocked("ALI"));      // capital letters do not matter
        Assert.False(throttle.IsLocked("reza"));    // other usernames are not affected
    }

    [Fact]
    public void Recording_a_failure_tells_how_many_wrong_passwords_are_counted()
    {
        var throttle = new LoginThrottle(new ManualTime());
        var lockTime = TimeSpan.FromMinutes(10);
        Assert.Equal(1, throttle.RecordFailure("ali", 3, lockTime));
        Assert.Equal(2, throttle.RecordFailure("ali", 3, lockTime));
        Assert.Equal(3, throttle.RecordFailure("ali", 3, lockTime));   // reaches the limit: locked
        Assert.True(throttle.IsLocked("ali"));
        Assert.Equal(0, throttle.RecordFailure("reza", 0, lockTime));   // lock switched off: nothing counted
    }

    [Fact]
    public void Lock_ends_when_the_lock_time_has_passed()
    {
        var time = new ManualTime();
        var throttle = new LoginThrottle(time);
        Fail(throttle, "ali", Max);
        Assert.True(throttle.IsLocked("ali"));

        time.Now += LockTime + TimeSpan.FromSeconds(1);

        Assert.False(throttle.IsLocked("ali"));
        Assert.Empty(throttle.LockedAccounts());
    }

    [Fact]
    public void Old_wrong_passwords_do_not_count_towards_a_lock()
    {
        var time = new ManualTime();
        var throttle = new LoginThrottle(time);
        Fail(throttle, "ali", Max - 1);

        time.Now += LockTime + TimeSpan.FromSeconds(1);   // the earlier failures are now too old
        Fail(throttle, "ali", 1);

        Assert.False(throttle.IsLocked("ali"));
    }

    [Fact]
    public void An_administrator_can_unlock_a_username()
    {
        var throttle = new LoginThrottle(new ManualTime());
        Fail(throttle, "ali", Max);

        Assert.True(throttle.Unlock("ali"));

        Assert.False(throttle.IsLocked("ali"));
        Assert.False(throttle.Unlock("ali"));   // nothing left to unlock
    }

    [Fact]
    public void A_successful_sign_in_clears_the_count()
    {
        var throttle = new LoginThrottle(new ManualTime());
        Fail(throttle, "ali", Max - 1);

        throttle.Unlock("ali");   // what a successful sign-in does
        Fail(throttle, "ali", 1);

        Assert.False(throttle.IsLocked("ali"));
    }

    [Fact]
    public void Zero_allowed_wrong_passwords_switches_the_lock_off()
    {
        var throttle = new LoginThrottle(new ManualTime());
        for (var i = 0; i < 50; i++)
            throttle.RecordFailure("ali", 0, LockTime);

        Assert.False(throttle.IsLocked("ali"));
    }

    [Fact]
    public void The_list_shows_who_is_locked_until_when_and_after_how_many_wrong_passwords()
    {
        var time = new ManualTime();
        var throttle = new LoginThrottle(time);
        Fail(throttle, "ali", Max);
        Fail(throttle, "reza", Max - 1);   // not locked, so not listed

        var locked = Assert.Single(throttle.LockedAccounts());

        Assert.Equal("ali", locked.Username);
        Assert.Equal(Max, locked.FailedAttempts);
        Assert.Equal(time.Now + LockTime, locked.LockedUntil);
    }

    [Fact]
    public void A_shorter_lock_time_from_the_settings_is_used()
    {
        var time = new ManualTime();
        var throttle = new LoginThrottle(time);
        for (var i = 0; i < 3; i++)
            throttle.RecordFailure("ali", 3, TimeSpan.FromMinutes(1));
        Assert.True(throttle.IsLocked("ali"));

        time.Now += TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1);

        Assert.False(throttle.IsLocked("ali"));
    }
}
