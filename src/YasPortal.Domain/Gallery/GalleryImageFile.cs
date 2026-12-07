namespace YasPortal.Domain.Gallery;

/// <summary>
/// The bytes of a gallery picture, kept in their own table (one row per picture, removed together with it) so that listing pictures
/// never loads the files. It also keeps a small copy (thumbnail, JPEG) for lists and grids; it is empty when none could be made.
/// </summary>
public sealed class GalleryImageFile
{
    private GalleryImageFile()
    {
    }

    public GalleryImageFile(Guid imageId, byte[] content, byte[]? thumbnail = null)
    {
        ImageId = imageId;
        Content = content;
        Thumbnail = thumbnail;
    }

    public Guid ImageId { get; private set; }
    public byte[] Content { get; private set; } = [];

    /// <summary>The small copy of the picture (JPEG), or null when none could be made (then the original is shown).</summary>
    public byte[]? Thumbnail { get; private set; }

    // Puts the bytes of another picture (and its small copy) in place of the old ones.
    public void Replace(byte[] content, byte[]? thumbnail = null)
    {
        Content = content;
        Thumbnail = thumbnail;
    }
}
