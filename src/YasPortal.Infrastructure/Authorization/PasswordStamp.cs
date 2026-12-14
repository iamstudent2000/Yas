using System.Security.Cryptography;
using System.Text;
using YasPortal.Domain.Organization;

namespace YasPortal.Infrastructure.Authorization;

/// <summary>
/// A short fingerprint of a person's current password. It is stored in the sign-in cookie; when the password is changed or reset
/// the fingerprint no longer matches, so every older sign-in of that person ends. The password itself is never stored in the cookie.
/// </summary>
public static class PasswordStamp
{
    // The fingerprint for the person's stored password (empty text when there is no person).
    public static string Of(Employee? employee)
    {
        if (employee is null)
            return "";

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(employee.PasswordHash ?? ""));
        return Convert.ToHexString(bytes)[..16];
    }
}
