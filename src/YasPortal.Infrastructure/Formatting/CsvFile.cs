using System.Globalization;
using System.Text;

namespace YasPortal.Infrastructure.Formatting;

/// <summary>Builds the CSV files of every export. UTF-8 with a byte-order mark keeps the Persian text intact in Excel.</summary>
public static class CsvFile
{
    /// <summary>The header line, then one line per row.</summary>
    public static byte[] Build(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        // First line is the header, then one line per row.
        var text = new StringBuilder();
        text.AppendJoin(',', headers.Select(Cell)).Append("\r\n");
        foreach (var row in rows)
        {
            text.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        }

        // The byte-order mark at the start tells Excel the file is UTF-8, so Persian letters display correctly.
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
    }

    /// <summary>Quotes a cell, and defuses text that a spreadsheet would run as a formula (a leading = + - or @ that is not a plain number).</summary>
    public static string Cell(string? value)
    {
        value ??= "";
        // Text starting with a formula character gets a leading apostrophe so a spreadsheet shows it as text instead of running it.
        // A plain number such as -3 is left alone.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !IsPlainNumber(value))
        {
            value = "'" + value;
        }

        // Cells containing a comma, quote or line break are wrapped in quotes (quotes inside are doubled).
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    // True for a number written without anything else, such as -3 or +2.5.
    private static bool IsPlainNumber(string value)
    {
        return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);
    }
}
