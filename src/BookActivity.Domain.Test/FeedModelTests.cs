using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;

namespace BookActivity.Domain.Test;

public class FeedModelTests
{
    [Test]
    public void ViewIdentityDistinguishesUserTypeAndItem()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["DbProvider"] = "PostgresSQL",
            ["UseSqlLogs"] = "false",
            ["ConnectionStrings:PostgresSQL"] = "Host=localhost;Database=test;Username=test;Password=test"
        }).Build();
        using var context = new BookActivityContext(Mock.Of<IMediatorHandler>(), configuration);
        var view = context.Model.FindEntityType(typeof(FeedView))!;
        var post = context.Model.FindEntityType(typeof(Post))!;

        Assert.Multiple(() =>
        {
            Assert.That(view.FindPrimaryKey()!.Properties.Select(p => p.Name),
                Is.EqualTo(new[] { nameof(FeedView.UserId), nameof(FeedView.ItemType), nameof(FeedView.ItemId) }));
            Assert.That(post.FindProperty(nameof(Post.Content))!.GetMaxLength(), Is.EqualTo(30000));
        });
    }
}
