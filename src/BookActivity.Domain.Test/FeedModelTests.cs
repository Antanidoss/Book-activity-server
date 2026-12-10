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
            Assert.That(post.FindProperty(nameof(Post.Content))!.IsNullable, Is.False);
            Assert.That(post.FindProperty(nameof(Post.CoverContentType))!.GetMaxLength(), Is.EqualTo(10));
            Assert.That(context.Model.GetEntityTypes().Any(e => e.ClrType.Name == "BookNoteDislike"), Is.False);
            Assert.That(post.GetTableName(), Is.EqualTo("posts"));
            Assert.That(context.Model.FindEntityType(typeof(PostBook))!.GetTableName(), Is.EqualTo("post_books"));
            var activeBook = context.Model.FindEntityType(typeof(ActiveBook))!;
            Assert.That(activeBook.FindProperty("TotalNumberPages"), Is.Null);
            Assert.That(activeBook.FindProperty("NumberPagesRead"), Is.Null);
            Assert.That(context.Model.FindEntityType(typeof(ReaderFile))!.FindProperty("PageCount"), Is.Not.Null);
            Assert.That(context.Model.FindEntityType(typeof(AppUser))!.GetTableName(), Is.EqualTo("users"));
            Assert.That(context.Model.FindEntityType(typeof(AppRole))!.GetTableName(), Is.EqualTo("roles"));
            Assert.That(context.Model.FindEntityType(typeof(Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>))!.GetTableName(), Is.EqualTo("user_roles"));
            Assert.That(context.Model.FindEntityType(typeof(Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid>))!.GetTableName(), Is.EqualTo("user_claims"));
            Assert.That(context.Model.FindEntityType(typeof(Microsoft.AspNetCore.Identity.IdentityRoleClaim<Guid>))!.GetTableName(), Is.EqualTo("role_claims"));
            Assert.That(context.Model.FindEntityType("AppUserCategory")!.GetTableName(), Is.EqualTo("user_favorite_categories"));
            Assert.That(context.Model.FindEntityType(typeof(Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>))!.GetTableName(), Is.EqualTo("user_logins"));
            Assert.That(context.Model.FindEntityType(typeof(Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>)), Is.Null);
            Assert.That(context.Model.GetEntityTypes().Select(e => e.GetTableName()).Where(n => n != null),
                Has.All.Matches<string>(n => System.Text.RegularExpressions.Regex.IsMatch(n, "^[a-z][a-z0-9_]*$")));
        });
    }
}
