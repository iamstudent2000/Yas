namespace YasPortal.Infrastructure.Authorization;

// One username that is locked right now: when the lock ends and how many wrong passwords caused it.
public sealed record LockedAccount(string Username, DateTimeOffset LockedUntil, int FailedAttempts);

/// <summary>
/// Slows down password guessing: after too many wrong passwords for one username within the lock time, that username
/// is locked (even the right password is refused) until the lock time has passed or an administrator unlocks it.
/// How many wrong passwords and how long the lock lasts are chosen by the administrator and passed in by the caller.
/// The counts live in memory only, so they start fresh when the application restarts. Unknown usernames are counted
/// too, so the sign-in page never reveals which usernames exist.
/// </summary>
public sealed class LoginThrottle(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, State> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    // What is remembered about one username: the recent wrong passwords and, once locked, until when.
    private sealed class State
    {
        public string Username = "";
        public Queue<DateTimeOffset> Failures = new();
        public DateTimeOffset? LockedUntil;
        public int FailedAttempts;
    }

    // True when this username is locked right now.
    public bool IsLocked(string username)
    {
        lock (_gate)
        {
            return CurrentLock(username) is not null;
        }
    }

    // Remembers one wrong password; when the allowed number is reached inside the lock time, the username is locked for the lock time.
    // maxFailures of 0 (or less) means the lock is switched off and nothing is remembered.
    // Returns how many wrong passwords are counted now (the allowed number when the username has just been locked, 0 when the lock is off).
    public int RecordFailure(string username, int maxFailures, TimeSpan lockTime)
    {
        if (maxFailures <= 0)
            return 0;

        lock (_gate)
        {
            if (CurrentLock(username) is not null)
                return maxFailures;

            if (!_states.TryGetValue(username, out var state))
            {
                state = new State { Username = username };
                _states[username] = state;
            }

            var now = _time.GetUtcNow();
            while (state.Failures.Count > 0 && state.Failures.Peek() < now - lockTime)
                state.Failures.Dequeue();

            state.Failures.Enqueue(now);
            if (state.Failures.Count >= maxFailures)
            {
                state.LockedUntil = now + lockTime;
                state.FailedAttempts = state.Failures.Count;
                state.Failures.Clear();
                return maxFailures;
            }

            return state.Failures.Count;
        }
    }

    // Forgets everything about this username (after a successful sign-in, or when an administrator unlocks it).
    // Returns true when the username was locked at that moment.
    public bool Unlock(string username)
    {
        lock (_gate)
        {
            var wasLocked = CurrentLock(username) is not null;
            _states.Remove(username);
            return wasLocked;
        }
    }

    // The usernames locked right now, the ones locked longest ago first.
    public IReadOnlyList<LockedAccount> LockedAccounts()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return _states.Values
                .Where(x => x.LockedUntil is DateTimeOffset until && until > now)
                .Select(x => new LockedAccount(x.Username, x.LockedUntil!.Value, x.FailedAttempts))
                .OrderBy(x => x.LockedUntil)
                .ToList();
        }
    }

    // The end of the current lock of this username, or null when it is not locked (an ended lock is cleaned up here).
    private DateTimeOffset? CurrentLock(string username)
    {
        if (!_states.TryGetValue(username, out var state) || state.LockedUntil is null)
            return null;

        if (state.LockedUntil > _time.GetUtcNow())
            return state.LockedUntil;

        _states.Remove(username);
        return null;
    }
}
