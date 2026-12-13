using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookNoteCommands;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class SocialNotificationTests : BaseTest
{
    [Test]
    public async Task RepliesNotifyPostAndCommentAuthorsOnceWithCommentAndLink()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Author", "author@example.test");
            var commenter = new AppUser("Commenter", "commenter@example.test");
            var post = new Post { User = author, Content = "Post" };
            var parent = new PostComment { Post = post, User = commenter, Text = "Parent" };
            db.PostComments.Add(parent);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, parent.Id, " Reply text ")), Is.True);
            var reply = await db.PostComments.SingleAsync(c => c.ParentId == parent.Id);
            var notices = await db.Notifications.ToListAsync();
            Assert.That(notices.Select(n => n.ToUserId), Is.EquivalentTo(new[] { author.Id, commenter.Id }));
            foreach (var notice in notices)
            {
                var data = JObject.Parse(notice.Description[7..]);
                Assert.That((string)data["text"], Is.EqualTo("Reply text"));
                Assert.That((string)data["postId"], Is.EqualTo(post.Id.ToString()));
                Assert.That((string)data["commentId"], Is.EqualTo(reply.Id.ToString()));
                Assert.That(notice.FromUserId, Is.EqualTo(_currentUser.Id));
            }

            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(2));
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, null, "Another")), Is.True);
            Assert.That(await db.Notifications.CountAsync(), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task LikesNotifyOwnersOnlyOnceAndNeverNotifyActor()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Author", "author@example.test");
            var book = await DbDataCreator.CreateBookAsync(db);
            db.Users.Add(author);
            await db.SaveChangesAsync();
            var active = new ActiveBook(book.Id, author.Id);
            var quote = new BookNote("Quote", active.Id) { IsQuote = true };
            var post = new Post { User = author, Content = "Post" };
            var comment = new PostComment { Post = post, User = author, Text = "Comment" };
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(quote);
            db.PostComments.Add(comment);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            for (var i = 0; i < 2; i++)
            {
                Assert.That(await sender.Send(new ChangePostLike(post.Id, _currentUser.Id, true)), Is.True);
                Assert.That(await sender.Send(new ChangePostCommentLike(post.Id, comment.Id, _currentUser.Id, true)), Is.True);
                Assert.That((await sender.Send(new ChangeQuoteLike(quote.Id, _currentUser.Id, true))).IsValid, Is.True);
            }

            var notices = await db.Notifications.ToListAsync();
            Assert.That(notices.Count, Is.EqualTo(3));
            Assert.That(notices.All(n => n.ToUserId == author.Id), Is.True);
            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(3));
            Assert.That(await sender.Send(new ChangePostLike(post.Id, author.Id, true)), Is.True);
            Assert.That(await db.Notifications.CountAsync(), Is.EqualTo(3));
        });
    }
}
