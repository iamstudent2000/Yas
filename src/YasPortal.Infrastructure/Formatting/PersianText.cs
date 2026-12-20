using System.Globalization;

namespace YasPortal.Infrastructure.Formatting;

// Persian text helpers shared by the pages and the services: dates in the Persian (Jalali) calendar, Persian digits and waiting times.
/// <summary>Shows dates, times, durations and numbers in Persian (calendar and digits).</summary>
public static class PersianText
{
    // Converts a normal date to the Persian calendar (year/month/day) and swaps in Persian digits.
    public static string ToPersianDate(DateTime date)
    {
        var calendar = new PersianCalendar();
        var text = $"{calendar.GetYear(date):0000}/{calendar.GetMonth(date):00}/{calendar.GetDayOfMonth(date):00}";
        return ToPersianDigits(text);
    }

    /// <summary>Persian date plus the local time, all in Persian digits (۱۴۰۵/۰۷/۲۷ ۱۴:۳۲).</summary>
    public static string ToPersianDateTime(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return ToPersianDate(local) + " " + ToPersianDigits(local.ToString("HH:mm", CultureInfo.InvariantCulture));
    }

    /// <summary>A waiting time in Persian words and digits: «۲ روز و ۳ ساعت»، «۴ ساعت و ۱۰ دقیقه»، «۱۲ دقیقه».</summary>
    public static string FormatDuration(TimeSpan span)
    {
        var text = span.TotalDays >= 1 ? $"{(int)span.TotalDays} روز و {span.Hours} ساعت"
            : span.TotalHours >= 1 ? $"{(int)span.TotalHours} ساعت و {span.Minutes} دقیقه"
            : span.TotalMinutes >= 1 ? $"{(int)span.TotalMinutes} دقیقه"
            : "کمتر از یک دقیقه";
        return ToPersianDigits(text);
    }

    public static string ToPersianDigits(string value)
    {
        const string digits = "۰۱۲۳۴۵۶۷۸۹";
        var chars = value.Select(c => c is >= '0' and <= '9' ? digits[c - '0'] : c).ToArray();
        return new string(chars);
    }

    // A file size as short Persian text: kilobytes below one megabyte, megabytes above, with Persian digits.
    public static string FileSize(long bytes)
    {
        var text = bytes >= 1024 * 1024
            ? $"{(bytes / 1024d / 1024d).ToString("0.#", CultureInfo.InvariantCulture)} مگابایت"
            : $"{Math.Max(1, bytes / 1024)} کیلوبایت";
        return ToPersianDigits(text);
    }
}
