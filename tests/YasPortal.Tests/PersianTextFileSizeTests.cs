using YasPortal.Infrastructure.Formatting;
using Xunit;

namespace YasPortal.Tests;

// A file size is shown in Persian digits with Persian units: kilobytes below one megabyte, megabytes above.
public sealed class PersianTextFileSizeTests
{
    [Fact]
    public void Small_files_are_shown_in_kilobytes_with_at_least_one()
    {
        Assert.Equal("۱ کیلوبایت", PersianText.FileSize(10));
        Assert.Equal("۲ کیلوبایت", PersianText.FileSize(2048));
    }

    [Fact]
    public void Files_from_one_megabyte_are_shown_in_megabytes_with_one_decimal()
    {
        Assert.Equal("۱ مگابایت", PersianText.FileSize(1024 * 1024));
        Assert.Equal("۲.۵ مگابایت", PersianText.FileSize(2_621_440));
    }
}
