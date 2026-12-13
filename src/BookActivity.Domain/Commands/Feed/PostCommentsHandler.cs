using BookActivity.Domain.Achievements;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Events.NotificationsEvents;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class PostCommentsHandler(IDbContext db) :
    IRequestHandler<GetPostComments, IReadOnlyList<PostCommentItem>>,
    IRequestHandler<AddPostComment, bool>, IRequestHandler<ChangePostLike, bool>,
    IRequestHandler<GetPostLike, PostLikeResult>, IRequestHandler<GetOtherLike, PostLikeResult>,
    IRequestHandler<ChangePostCommentLike, bool>
{
    public async Task<IReadOnlyList<PostCommentItem>> Handle(GetPostComments request, CancellationToken ct)
    {
        var comments = await db.PostComments.AsNoTracking().Where(c => c.PostId == request.PostId)
            .OrderBy(c => c.TimeOfCreation).ThenBy(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.UserId,
                c.User.UserName,
                c.ParentId,
                c.Text,
                c.TimeOfCreation,
                c.User.AvatarImage,
                LikesCount = db.PostCommentLikes.Count(l => l.CommentId == c.Id),
                HasLike = request.UserId.HasValue && db.PostCommentLikes.Any(l => l.CommentId == c.Id && l.UserId == request.UserId)
            })
            .ToListAsync(ct);

        return comments.Select(c => new PostCommentItem(c.Id, c.UserId, c.UserName, c.ParentId, c.Text,
            c.TimeOfCreation, c.AvatarImage == null ? null : Convert.ToBase64String(c.AvatarImage),
            c.LikesCount, c.HasLike)).ToArray();
    }

    public async Task<bool> Handle(AddPostComment request, CancellationToken ct)
    {
        var text = request.Text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 2000 ||
            !await db.Posts.AnyAsync(p => p.Id == request.PostId, ct) ||
            (request.ParentId.HasValue && !await db.PostComments.AnyAsync(
                c => c.Id == request.ParentId && c.PostId == request.PostId, ct)))
        {
            return false;
        }

        var postOwner = await db.Posts.Where(p => p.Id == request.PostId).Select(p => p.UserId).SingleAsync(ct);
        var recipients = new List<(Guid UserId, string Kind)>();
        if (request.ParentId.HasValue)
        {
            var parentOwner = await db.PostComments.Where(c => c.Id == request.ParentId.Value)
                .Select(c => c.UserId).SingleAsync(ct);
            recipients.Add((parentOwner, "reply"));
        }

        recipients.Add((postOwner, "postComment"));
        var comment = new PostComment { PostId = request.PostId, UserId = request.UserId, ParentId = request.ParentId, Text = text };
        db.PostComments.Add(comment);
        await SocialNotifications.AddAsync(db, request.UserId, recipients, text, request.PostId, comment.Id, ct);
        await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Comments, ct);
        return true;
    }

    public async Task<bool> Handle(ChangePostCommentLike request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"comment-like:{request.CommentId}:{request.UserId}", ct);
        if (!await db.PostComments.AnyAsync(c => c.Id == request.CommentId && c.PostId == request.PostId, ct))
        {
            return false;
        }

        var like = await db.PostCommentLikes.SingleOrDefaultAsync(
            l => l.CommentId == request.CommentId && l.UserId == request.UserId, ct);
        if (request.Add && like == null)
        {
            db.PostCommentLikes.Add(new PostCommentLike { CommentId = request.CommentId, UserId = request.UserId });
            var owner = await db.PostComments.Where(c => c.Id == request.CommentId).Select(c => c.UserId).SingleAsync(ct);
            await SocialNotifications.AddAsync(db, request.UserId, new[] { (owner, "commentLike") }, null, request.PostId, request.CommentId, ct);
            await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.LikedComments, ct);
        }
        else if (!request.Add && like != null)
        {
            db.PostCommentLikes.Remove(like);
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> Handle(ChangePostLike request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"post-like:{request.PostId}:{request.UserId}", ct);
        if (!await db.Posts.AnyAsync(p => p.Id == request.PostId, ct))
        {
            return false;
        }

        var like = await db.PostLikes.SingleOrDefaultAsync(l => l.PostId == request.PostId && l.UserId == request.UserId, ct);
        if (request.Add && like == null)
        {
            db.PostLikes.Add(new PostLike { PostId = request.PostId, UserId = request.UserId });
            var owner = await db.Posts.Where(p => p.Id == request.PostId).Select(p => p.UserId).SingleAsync(ct);
            await SocialNotifications.AddAsync(db, request.UserId, new[] { (owner, "postLike") }, null, request.PostId, null, ct);
            await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.LikedPosts, ct);
        }
        else if (!request.Add && like != null)
        {
            db.PostLikes.Remove(like);
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<PostLikeResult> Handle(GetOtherLike request, CancellationToken ct)
    {
        if (request.Type == "quote")
        {
            var likes = from quote in db.BookNotes.AsNoTracking()
                        join like in db.BookNoteLikes.AsNoTracking() on quote.Id equals like.BookNoteId
                        where quote.Id == request.Id && quote.IsQuote
                        select like;
            return new PostLikeResult(await likes.CountAsync(ct), await likes.AnyAsync(l => l.UserIdWhoLike == request.UserId, ct));
        }

        if (request.Type == "review")
        {
            var likes = from opinion in db.BookOpinions.AsNoTracking()
                        join like in db.BookOpinionLikes.AsNoTracking() on new
                        {
                            opinion.BookId,
                            opinion.UserId
                        } equals new
                        {
                            like.BookId,
                            UserId = like.UserIdOpinion
                        }
                        where opinion.Id == request.Id
                        select like;
            return new PostLikeResult(await likes.CountAsync(ct), await likes.AnyAsync(l => l.UserIdWhoLike == request.UserId, ct));
        }

        return new PostLikeResult(0, false);
    }

    public async Task<PostLikeResult> Handle(GetPostLike request, CancellationToken ct)
    {
        var likes = db.PostLikes.AsNoTracking().Where(l => l.PostId == request.PostId);
        return new PostLikeResult(await likes.CountAsync(ct), await likes.AnyAsync(l => l.UserId == request.UserId, ct));
    }
}
