using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Extensions.Logging;

namespace YasPortal.Infrastructure.Gallery;

/// <summary>
/// Makes the small copy (thumbnail) of a gallery picture, so lists and grids do not have to download the full file (up to 5 MB).
/// It uses the built-in Windows picture tools, so it only works on Windows; elsewhere, and for pictures Windows cannot read (WebP, damaged files),
/// it makes no copy and the page shows the original instead.
/// </summary>
public static class GalleryThumbnail
{
    /// <summary>The longest side of the small copy, in pixels.</summary>
    public const int MaxSide = 400;

    /// <summary>The same as <see cref="TryMake"/>, but done on a background thread so the page does not freeze while a big picture is shrunk.</summary>
    public static Task<byte[]?> TryMakeAsync(byte[] content, ILogger? logger = null) => Task.Run(() => TryMake(content, logger));

    /// <summary>Returns the small copy as JPEG bytes (never larger than the original size), or null when none could be made.</summary>
    public static byte[]? TryMake(byte[] content, ILogger? logger = null)
    {
        // The picture tools need Windows 7 or newer (version 6.1); the check also tells the compiler that the calls below are safe.
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            return null;
        try
        {
            using var input = new MemoryStream(content);
            using var source = Image.FromStream(input);
            // Shrink to fit the limit, keep the shape, and never enlarge a picture that is already small.
            var scale = Math.Min(1.0, (double)MaxSide / Math.Max(source.Width, source.Height));
            var width = Math.Max(1, (int)Math.Round(source.Width * scale));
            var height = Math.Max(1, (int)Math.Round(source.Height * scale));
            using var small = new Bitmap(width, height);
            using (var canvas = Graphics.FromImage(small))
            {
                // A white background, because JPEG has no see-through areas.
                canvas.Clear(Color.White);
                // Bilinear is much faster than bicubic for shrinking and looks the same at this size.
                canvas.InterpolationMode = InterpolationMode.HighQualityBilinear;
                canvas.CompositingQuality = CompositingQuality.HighSpeed;
                canvas.DrawImage(source, 0, 0, width, height);
            }
            using var output = new MemoryStream();
            small.Save(output, ImageFormat.Jpeg);
            return output.ToArray();
        }
        catch (Exception ex)
        {
            // Not a picture Windows can read: no small copy, the original is used. The reason goes to the server log for the developer.
            logger?.LogWarning(ex, "Gallery thumbnail not made");
            return null;
        }
    }
}
