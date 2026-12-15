using Xunit;
using YasPortal.Infrastructure.Formatting;

namespace YasPortal.Tests;

public class ArgumentMessageTests
{
    [Fact]
    public void The_english_parameter_note_is_removed()
    {
        var ex = new ArgumentException("نام فایل معتبر نیست.", "fileName");
        Assert.Equal("نام فایل معتبر نیست.", ArgumentMessage.ForPerson(ex));
    }

    [Fact]
    public void A_message_without_the_note_is_kept()
    {
        var ex = new ArgumentException("متن بدون یادداشت");
        Assert.Equal("متن بدون یادداشت", ArgumentMessage.ForPerson(ex));
    }
}
