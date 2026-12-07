using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using Xunit;
using YasPortal.Infrastructure.Gallery;

namespace YasPortal.Tests;

// Tests for the small copy (thumbnail) of a gallery picture: a big picture is shrunk to fit, a small one is not enlarged,
// and something that is not a picture gives no copy (the page then shows the original). It uses the Windows picture tools, so it is skipped elsewhere.
// Marked as Windows-only so the compiler does not warn; each test also returns early on other systems.
[SupportedOSPlatform("windows6.1")]
public sealed class GalleryThumbnailTests
{
    // A plain test picture of the given size, saved as PNG bytes.
    private static byte[] Png(int width, int height)
    {
        using var bitmap = new Bitmap(width, height);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    // The width and height of picture bytes.
    private static (int Width, int Height) SizeOf(byte[] bytes)
    {
        using var image = Image.FromStream(new MemoryStream(bytes));
        return (image.Width, image.Height);
    }

    [Fact]
    public void A_big_picture_is_shrunk_to_fit_and_keeps_its_shape()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        var thumbnail = GalleryThumbnail.TryMake(Png(1200, 800));
        Assert.NotNull(thumbnail);
        Assert.Equal((GalleryThumbnail.MaxSide, 267), SizeOf(thumbnail!));
    }

    [Fact]
    public void A_small_picture_is_not_enlarged()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        var thumbnail = GalleryThumbnail.TryMake(Png(100, 50));
        Assert.Equal((100, 50), SizeOf(thumbnail!));
    }

    [Fact]
    public void Something_that_is_not_a_picture_gives_no_small_copy()
    {
        Assert.Null(GalleryThumbnail.TryMake([1, 2, 3, 4]));
    }
}
