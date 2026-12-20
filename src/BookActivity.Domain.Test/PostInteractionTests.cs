using BookActivity.Common.Test;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class PostInteractionTests : BaseTest
{
    [Test]
    public async Task CommentsCanBeNestedAndCannotReferenceAnotherPost()
    {
        await WithServicesAsync(async (services, db) =>
        {
            db.Users.Single(u => u.Id == _currentUser.Id).AvatarImage = new byte[] { 1, 2, 3 };
            var post = new Post { UserId = _currentUser.Id, Content = "[]" };
            var other = new Post { UserId = _currentUser.Id, Content = "[]" };
            db.Posts.AddRange(post, other);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, null, " First ")), Is.True);
            var first = (await sender.Send(new GetPostComments(post.Id))).Items.Single();
            Assert.That(first.Text, Is.EqualTo("First"));
            Assert.That(first.AvatarDataBase64, Is.EqualTo(Convert.ToBase64String(new byte[] { 1, 2, 3 })));
            Assert.That(await sender.Send(new AddPostComment(other.Id, _currentUser.Id, first.Id, "Wrong")), Is.False);
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, first.Id, "Reply")), Is.True);
            var reply = (await sender.Send(new GetPostComments(post.Id))).Items.Single(c => c.ParentId == first.Id);
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, reply.Id, "Nested")), Is.True);
            Assert.That((await sender.Send(new GetPost(post.Id))).CommentCount, Is.EqualTo(3));
            Assert.That((await sender.Send(new GetPost(other.Id))).CommentCount, Is.Zero);
            Assert.That((await sender.Send(new GetGuestFeed(null, null, null))).Single(p => p.Id == post.Id).CommentCount, Is.EqualTo(3));
            Assert.That((await sender.Send(new GetPosts(_currentUser.Id))).Single(p => p.Id == post.Id).CommentCount, Is.EqualTo(3));
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, null, "  ")), Is.False);
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, null, new string('x', 2001))), Is.False);
            Assert.That(await sender.Send(new DeletePost(_currentUser.Id, post.Id)), Is.True);
            Assert.That(await db.PostComments.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task PostLikesAreIdempotent()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var post = new Post { UserId = _currentUser.Id, Content = "[]" };
            db.Posts.Add(post);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            Assert.That(await sender.Send(new ChangePostLike(post.Id, _currentUser.Id, true)), Is.True);
            Assert.That(await sender.Send(new ChangePostLike(post.Id, _currentUser.Id, true)), Is.True);
            Assert.That(await sender.Send(new GetPostLike(post.Id, _currentUser.Id)), Is.EqualTo(new PostLikeResult(1, true)));
            Assert.That(await sender.Send(new ChangePostLike(post.Id, _currentUser.Id, false)), Is.True);
            Assert.That(await sender.Send(new ChangePostLike(post.Id, _currentUser.Id, false)), Is.True);
            Assert.That(await sender.Send(new GetPostLike(post.Id, _currentUser.Id)), Is.EqualTo(new PostLikeResult(0, false)));
            Assert.That(await sender.Send(new ChangePostLike(Guid.NewGuid(), _currentUser.Id, true)), Is.False);
        });
    }
    [Test]
    public async Task ExistingQuoteAndReviewLikesAppearInFeed()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var quote = new BookNote("quote", active.Id) { IsQuote = true };
            var review = new BookOpinion(4, "review", _currentUser.Id, book.Id);
            var privateNote = new BookNote("private", active.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(quote);
            db.BookNotes.Add(privateNote);
            db.BookOpinions.Add(review);
            db.BookNoteLikes.Add(new BookNoteLike(quote.Id, _currentUser.Id));
            db.BookNoteLikes.Add(new BookNoteLike(privateNote.Id, _currentUser.Id));
            db.BookOpinionLikes.Add(new BookOpinionLike(book.Id, _currentUser.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            Assert.That(await sender.Send(new GetOtherLike("quote", quote.Id, _currentUser.Id)), Is.EqualTo(new PostLikeResult(1, true)));
            Assert.That(await sender.Send(new GetOtherLike("quote", privateNote.Id, _currentUser.Id)), Is.EqualTo(new PostLikeResult(0, false)));
            Assert.That(await sender.Send(new GetOtherLike("review", review.Id, _currentUser.Id)), Is.EqualTo(new PostLikeResult(1, true)));
            Assert.That(await sender.Send(new GetOtherLike("review", review.Id, Guid.NewGuid())), Is.EqualTo(new PostLikeResult(1, false)));
        });
    }

    [Test]
    public async Task CommentLikesAreIdempotentAndBoundToPost()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var post = new Post { UserId = _currentUser.Id, Content = "[]" };
            var other = new Post { UserId = _currentUser.Id, Content = "[]" };
            db.Posts.AddRange(post, other);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            Assert.That(await sender.Send(new AddPostComment(post.Id, _currentUser.Id, null, "Comment")), Is.True);
            var comment = (await sender.Send(new GetPostComments(post.Id))).Items.Single();
            Assert.That(await sender.Send(new ChangePostCommentLike(other.Id, comment.Id, _currentUser.Id, true)), Is.False);
            Assert.That(await sender.Send(new ChangePostCommentLike(post.Id, comment.Id, _currentUser.Id, true)), Is.True);
            Assert.That(await sender.Send(new ChangePostCommentLike(post.Id, comment.Id, _currentUser.Id, true)), Is.True);
            var own = (await sender.Send(new GetPostComments(post.Id, _currentUser.Id))).Items.Single();
            var guest = (await sender.Send(new GetPostComments(post.Id))).Items.Single();
            Assert.That(own.LikesCount, Is.EqualTo(1));
            Assert.That(own.HasLike, Is.True);
            Assert.That(guest.LikesCount, Is.EqualTo(1));
            Assert.That(guest.HasLike, Is.False);
            Assert.That(await sender.Send(new ChangePostCommentLike(post.Id, comment.Id, _currentUser.Id, false)), Is.True);
            Assert.That(await sender.Send(new ChangePostCommentLike(post.Id, comment.Id, _currentUser.Id, false)), Is.True);
            var unliked = await sender.Send(new GetPostComments(post.Id, _currentUser.Id));
            Assert.That(unliked.Items.Single().LikesCount, Is.Zero);
            Assert.That(await sender.Send(new ChangePostCommentLike(post.Id, comment.Id, _currentUser.Id, true)), Is.True);
            Assert.That(await sender.Send(new DeletePost(_currentUser.Id, post.Id)), Is.True);
            Assert.That(await db.PostCommentLikes.CountAsync(), Is.Zero);
        });
    }

}
