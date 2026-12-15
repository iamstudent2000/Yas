using System.Security.Cryptography;

namespace YasPortal.Domain.Security;

// Business meaning: the administrator decides how strong passwords must be (length, character kinds, banned words)
// on the password policy admin page. Everyone's new password is checked against this single shared rule set.
// The same row also holds the sign-in lock settings (wrong passwords allowed and lock time in minutes).
/// <summary>
/// The system-wide password rules an administrator can configure. There is exactly one row
/// (<see cref="SingletonId"/>); it is created with the defaults the first time it is read.
/// The rules apply whenever a password is set or changed (admin-set and self-service).
/// Existing passwords are not re-checked until they are next changed.
/// </summary>
public sealed class PasswordPolicy
{
    // Fixed limits the administrator cannot go beyond when editing the rules.
    public const int SingletonId = 1;
    public const int LowestMinLength = 4;
    public const int HighestMinLength = 64;
    public const int HardMaxLength = 128;
    // Fixed limits for the sign-in lock: how many wrong passwords may be configured, and how many minutes a lock may last.
    public const int HighestMaxFailedLogins = 20;
    public const int HighestLockoutMinutes = 1440;

    // Instances are created only through CreateDefault, or loaded from the database; nothing else can build one.
    private PasswordPolicy()
    {
    }

    public static PasswordPolicy CreateDefault() => new();

    // The stored settings. Each rule below can be switched on or off by the administrator.
    public int Id { get; private set; } = SingletonId;
    public int MinLength { get; private set; } = 8;
    public int MaxLength { get; private set; } = HardMaxLength;
    public bool RequireUppercase { get; private set; }
    public bool RequireLowercase { get; private set; }
    public bool RequireDigit { get; private set; } = true;
    public bool RequireSymbol { get; private set; }
    /// <summary>Reject a password that contains the user's username.</summary>
    public bool DisallowUsername { get; private set; } = true;
    /// <summary>Reject a handful of very common passwords and simple keyboard runs.</summary>
    public bool DisallowCommonPasswords { get; private set; } = true;
    /// <summary>Reject a new password that is identical to the current one (change-password only).</summary>
    public bool DisallowReuseOfCurrent { get; private set; } = true;
    /// <summary>How many wrong passwords in a row lock a username. 0 switches the lock off.</summary>
    public int MaxFailedLogins { get; private set; } = 5;
    /// <summary>How many minutes a locked username must wait (also the time in which the wrong passwords are counted).</summary>
    public int LockoutMinutes { get; private set; } = 10;
    public DateTime UpdatedAtUtc { get; private set; } = DateTime.UtcNow;

    // Saves the sign-in lock settings from the admin form, refusing values outside the fixed limits.
    public void UpdateLoginLock(int maxFailedLogins, int lockoutMinutes)
    {
        if (maxFailedLogins < 0 || maxFailedLogins > HighestMaxFailedLogins)
            throw new ArgumentOutOfRangeException(nameof(maxFailedLogins), $"Wrong passwords before a lock must be between 0 and {HighestMaxFailedLogins}.");
        if (lockoutMinutes < 1 || lockoutMinutes > HighestLockoutMinutes)
            throw new ArgumentOutOfRangeException(nameof(lockoutMinutes), $"Lock time must be between 1 and {HighestLockoutMinutes} minutes.");
        MaxFailedLogins = maxFailedLogins;
        LockoutMinutes = lockoutMinutes;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    // Saves new rules from the admin form, refusing impossible values such as a maximum shorter than the minimum.
    public void Update(int minLength, int maxLength, bool requireUppercase, bool requireLowercase, bool requireDigit,
        bool requireSymbol, bool disallowUsername, bool disallowCommonPasswords, bool disallowReuseOfCurrent)
    {
        if (minLength < LowestMinLength || minLength > HighestMinLength)
            throw new ArgumentOutOfRangeException(nameof(minLength), $"Minimum length must be between {LowestMinLength} and {HighestMinLength}.");
        if (maxLength < minLength || maxLength > HardMaxLength)
            throw new ArgumentOutOfRangeException(nameof(maxLength), "Maximum length must be at least the minimum length and at most " + HardMaxLength + ".");
        MinLength = minLength;
        MaxLength = maxLength;
        RequireUppercase = requireUppercase;
        RequireLowercase = requireLowercase;
        RequireDigit = requireDigit;
        RequireSymbol = requireSymbol;
        DisallowUsername = disallowUsername;
        DisallowCommonPasswords = disallowCommonPasswords;
        DisallowReuseOfCurrent = disallowReuseOfCurrent;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    // A short built-in list of very common passwords that are refused when the "common passwords" rule is on.
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "password1", "password123", "passw0rd", "123456", "1234567", "12345678", "123456789", "1234567890",
        "qwerty", "qwerty123", "qwertyuiop", "abc123", "abcd1234", "letmein", "welcome", "admin", "admin123", "iloveyou",
        "111111", "000000", "123123", "654321", "1q2w3e4r", "asdfghjkl", "changeme", "yasportal"
    };

    /// <summary>Persian bullet lines describing the active rules, for showing next to a password field.</summary>
    // Builds the human-readable checklist shown beside a password box, listing only the rules currently switched on.
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string> { $"حداقل {MinLength} و حداکثر {MaxLength} نویسه" };
        if (RequireUppercase) lines.Add("حداقل یک حرف بزرگ انگلیسی (A-Z)");
        if (RequireLowercase) lines.Add("حداقل یک حرف کوچک انگلیسی (a-z)");
        if (RequireDigit) lines.Add("حداقل یک رقم");
        if (RequireSymbol) lines.Add("حداقل یک نماد (مثل ! @ # $)");
        if (DisallowUsername) lines.Add("شامل نام کاربری نباشد");
        if (DisallowCommonPasswords) lines.Add("از رمزهای رایج و ساده نباشد");
        return lines;
    }

    /// <summary>Returns the Persian reason for every rule the password breaks; empty when it is acceptable.</summary>
    // Checks a proposed password against every active rule and collects all the problems, so the user sees them at once.
    // The username rule only applies when the username is at least three characters, to avoid false alarms on short names.
    public IReadOnlyList<string> Validate(string? password, string? username = null)
    {
        var errors = new List<string>();
        password ??= "";
        if (password.Length < MinLength)
            errors.Add($"رمز عبور باید حداقل {MinLength} نویسه باشد.");
        if (password.Length > MaxLength)
            errors.Add($"رمز عبور باید حداکثر {MaxLength} نویسه باشد.");
        if (RequireUppercase && !password.Any(c => c is >= 'A' and <= 'Z'))
            errors.Add("رمز عبور باید حداقل یک حرف بزرگ انگلیسی داشته باشد.");
        if (RequireLowercase && !password.Any(c => c is >= 'a' and <= 'z'))
            errors.Add("رمز عبور باید حداقل یک حرف کوچک انگلیسی داشته باشد.");
        if (RequireDigit && !password.Any(char.IsDigit))
            errors.Add("رمز عبور باید حداقل یک رقم داشته باشد.");
        if (RequireSymbol && !password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
            errors.Add("رمز عبور باید حداقل یک نماد داشته باشد.");
        if (DisallowUsername && !string.IsNullOrWhiteSpace(username) && username.Trim().Length >= 3
            && password.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase))
            errors.Add("رمز عبور نباید شامل نام کاربری باشد.");
        if (DisallowCommonPasswords && Common.Contains(password))
            errors.Add("این رمز عبور بسیار رایج است؛ رمز دیگری انتخاب کنید.");
        return errors;
    }

    /// <summary>
    /// Makes a random temporary password that follows every active rule (length, required kinds of characters, not containing
    /// the username). Easily confused characters (such as 0 and O) are left out so it can be read out or typed without mistakes.
    /// </summary>
    // Builds a candidate from the required kinds of characters plus random filler, shuffles it, and keeps the first one that passes
    // Validate; a candidate that happens to contain the username is simply replaced by a new one.
    public string GenerateTemporary(string? username = null)
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%&*?";
        var pool = upper + lower + digits + (RequireSymbol ? symbols : "");
        var length = Math.Clamp(12, MinLength, MaxLength);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            // One of each kind first (a symbol only when required), then random characters up to the length.
            var chars = new List<char> { Pick(upper), Pick(lower), Pick(digits) };
            if (RequireSymbol)
                chars.Add(Pick(symbols));
            while (chars.Count < length)
                chars.Add(Pick(pool));
            // Shuffle so the required characters are not always at the start.
            for (var i = chars.Count - 1; i > 0; i--)
            {
                var j = RandomNumberGenerator.GetInt32(i + 1);
                (chars[i], chars[j]) = (chars[j], chars[i]);
            }
            var candidate = new string(chars.ToArray());
            if (Validate(candidate, username).Count == 0)
                return candidate;
        }

        throw new InvalidOperationException("Could not make a temporary password that follows the password policy.");
    }

    // One random character from the given set (using a secure random source).
    private static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];
}
