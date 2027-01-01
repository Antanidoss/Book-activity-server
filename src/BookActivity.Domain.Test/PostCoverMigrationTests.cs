using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class PostCoverMigrationTests : BaseTest
{
    [Test]
    [Category("FreshDatabase")]
    public async Task MovesTheSelectedCoverAndAppendsLegacyImagesInOrder()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var post = new Post { UserId = _currentUser.Id, Content = "[{\"text\":\"Body\"}]\t\r\n" };
            db.Posts.Add(post);
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync("20261209144600_AddPostPresentation");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO post_images ("PostId", "Position", "Data", "ContentType")
                VALUES ({post.Id}, 1, decode('02','hex'), 'image/jpeg'), ({post.Id}, 0, decode('01','hex'), 'image/png');
                UPDATE posts SET "CoverIndex" = 1 WHERE "Id" = {post.Id};
                """);
            await db.Database.MigrateAsync();

            var migrated = await db.Posts.AsNoTracking().SingleAsync(p => p.Id == post.Id);
            Assert.That(migrated.CoverContentType, Is.EqualTo("image/jpeg"));
            Assert.That(migrated.CoverData, Is.EqualTo(new byte[] { 2 }));
            using var content = JsonDocument.Parse(migrated.Content);
            Assert.That(content.RootElement[0].GetProperty("text").GetString(), Is.EqualTo("Body"));
            Assert.That(content.RootElement[1].GetProperty("imageIndex").GetInt32(), Is.Zero);
            Assert.That(content.RootElement[2].GetProperty("imageIndex").GetInt32(), Is.EqualTo(1));
        });
    }
}
