using System.Text;

namespace YasPortal.Domain.PhoneBook;

// Search helpers used by the phone book and by the list searches in the admin and store pages. People type Persian or Arabic
// digits and letters in mixed ways, so text is first made uniform before comparing (in memory: Normalize and ContainsAllWords;
// in database searches: ForDatabase and ForDatabasePersian, because the database may hold digits in either form).
/// <summary>Makes text comparable for searching: Persian and Arabic digits become Latin digits and the Arabic ي and ك become ی and ک.</summary>
public static class PhoneBookText
{
    // Makes digits and look-alike letters uniform, and turns the half-space into a normal space.
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                'ي' or 'ى' => 'ی',
                'ك' => 'ک',
                '‌' => ' ', // zero-width non-joiner: «می‌خواهم» is found by «می خواهم»
                _ => c,
            });
        }
        return sb.ToString();
    }

    // For searches that run in the database: the look-alike letters are made uniform (ي and ك become ی and ک) and digits are written with Latin
    // digits. Stored text may hold digits either way, so a search asks for both forms: this one and ForDatabasePersian.
    /// <summary>A text typed into a database search, with the Arabic ي and ك made Persian and every digit written as a Latin digit.</summary>
    public static string ForDatabase(string? text) => MakeUniform(text, persianDigits: false);

    /// <summary>The same as <see cref="ForDatabase"/>, but with every digit written as a Persian digit.</summary>
    public static string ForDatabasePersian(string? text) => MakeUniform(text, persianDigits: true);

    // Shared by the two database variants: letters first, then the digits in the wanted form. Half-spaces stay as typed.
    private static string MakeUniform(string? text, bool persianDigits)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            var digit = c switch
            {
                >= '۰' and <= '۹' => c - '۰',
                >= '٠' and <= '٩' => c - '٠',
                >= '0' and <= '9' => c - '0',
                _ => -1,
            };
            sb.Append(digit >= 0
                ? (persianDigits ? (char)('۰' + digit) : (char)('0' + digit))
                : c switch { 'ي' or 'ى' => 'ی', 'ك' => 'ک', _ => c });
        }
        return sb.ToString();
    }

    // A search matches when every word typed is found somewhere in the text, in any order.
    /// <summary>True when every word of <paramref name="query"/> appears somewhere in <paramref name="haystack"/> (both normalized, case-insensitive).</summary>
    public static bool ContainsAllWords(string? haystack, string? query)
    {
        var words = Normalize(query).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return true;
        var text = Normalize(haystack);
        return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
