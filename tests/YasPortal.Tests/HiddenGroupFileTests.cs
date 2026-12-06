using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using YasPortal.Domain.Gallery;
using YasPortal.Domain.Guides;
using YasPortal.Domain.Landing;
using YasPortal.Infrastructure.Gallery;
using YasPortal.Infrastructure.Guides;
using YasPortal.Infrastructure.Landing;
using YasPortal.Infrastructure.Persistence;
using Xunit;

namespace YasPortal.Tests;

// A switched-off group must hide its content from the direct addresses too (guide page and files, picture, link file), not only from the lists.
public sealed class HiddenGroupFileTests
{
    private readonly Factory _factory = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString(), new InMemoryDatabaseRoot()).Options);

    [Fact]
    public async Task A_guide_and_its_file_in_a_switched_off_group_are_only_for_previewers_and_the_author()
    {
        var author = Guid.NewGuid();
        var group = new UserGuideGroup("گروه", 1);
        group.Deactivate();
        var guide = new UserGuide("راهنما", null, "<p>متن</p>", GuideVisibility.Public, 1, author, group.Id);
        var file = new UserGuideAttachment(guide.Id, "a.pdf", [1]);
        await using (var db = _factory.CreateDbContext())
        {
            db.AddRange(group, guide, file);
            await db.SaveChangesAsync();
        }

        var guides = new GuideProvider(_factory, NullLogger<GuideProvider>.Instance);
        Assert.Null(await guides.GetAsync(guide.Id, true, false, null));
        Assert.Null(await guides.GetAttachmentAsync(file.Id, true, false, null));
        Assert.NotNull(await guides.GetAsync(guide.Id, true, true, null));
        Assert.NotNull(await guides.GetAttachmentAsync(file.Id, true, false, author));
    }

    [Fact]
    public async Task A_picture_in_a_switched_off_group_is_only_for_gallery_admins()
    {
        var group = new GalleryGroup("گروه", 1);
        group.Deactivate();
        var image = new GalleryImage("الف", null, 1, "a.png", 10, group.Id);
        await using (var db = _factory.CreateDbContext())
        {
            db.AddRange(group, image);
            await db.SaveChangesAsync();
        }

        var gallery = new GalleryProvider(_factory, NullLogger<GalleryProvider>.Instance);
        Assert.Null(await gallery.GetImageAsync(image.Id, false));
        Assert.NotNull(await gallery.GetImageAsync(image.Id, true));
    }

    [Fact]
    public async Task A_link_file_under_a_switched_off_parent_group_cannot_be_downloaded()
    {
        var parent = new LinkGroup("بالا", null, 1);
        var child = new LinkGroup("زیر", parent.Id, 1);
        var link = new PortalLink("پیوند", "/guides", null, child.Id, 1, false, 0);
        await using (var db = _factory.CreateDbContext())
        {
            db.AddRange(parent, child, link, new PortalLinkFile(link.Id, "a.pdf", [1]));
            await db.SaveChangesAsync();
        }

        var links = new PortalLinkProvider(_factory, NullLogger<PortalLinkProvider>.Instance);
        Assert.NotNull(await links.GetFileAsync(link.Id));
        await using (var db = _factory.CreateDbContext())
        {
            (await db.LinkGroups.SingleAsync(x => x.Id == parent.Id)).Deactivate();
            await db.SaveChangesAsync();
        }
        Assert.Null(await links.GetFileAsync(link.Id));
    }

    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationDbContext(options));
    }
}
