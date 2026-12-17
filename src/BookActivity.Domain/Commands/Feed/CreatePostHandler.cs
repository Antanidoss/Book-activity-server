using BookActivity.Domain.Achievements;
using System;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class CreatePostHandler(IDbContext db) : IRequestHandler<CreatePost, PostError>
{
    public async Task<PostError> Handle(CreatePost request, CancellationToken ct)
    {
        if (request.ExpectedUserId.HasValue && request.ExpectedUserId != request.UserId)
        {
            return PostError.AccountChanged;
        }

        var (post, error) = await PrepareAsync(db, request, null, null, ct);
        if (error != PostError.None)
            return error;

        db.Posts.Add(post);
        await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Posts, ct);

        return PostError.None;
    }

    internal static async Task<(Post Post, PostError Error)> PrepareAsync(
        IDbContext db, CreatePost request, Post original, int[] imageOrder, CancellationToken ct)
    {
        var validation = await new CreatePostValidation(imageOrder?.Length).ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return (null, validation.Errors[0].PropertyName switch
            {
                nameof(request.Title) => PostError.Title,
                nameof(request.Preview) => PostError.Preview,
                nameof(request.Images) => request.Images.Length > CreatePost.MaxImages ? PostError.ImageCount : PostError.ImageSize,
                nameof(request.Cover) => PostError.ImageSize,
                _ => PostError.InvalidContent
            });
        }

        if (request.BookIds?.Length > 20)
            return (null, PostError.Books);

        var ids = (request.BookIds ?? Array.Empty<Guid>()).Distinct().ToArray();
        if (ids.Length > 20 || ids.Contains(Guid.Empty) || await db.Books.CountAsync(b => ids.Contains(b.Id), ct) != ids.Length)
            return (null, PostError.Books);

        var post = new Post
        {
            UserId = request.UserId,
            Title = request.Title.Trim(),
            Preview = string.IsNullOrWhiteSpace(request.Preview) ? null : request.Preview.Trim(),
            Content = request.Content
        };

        if (request.Cover != null)
        {
            var (cover, error) = await PostImageReader.ReadAsync(request.Cover, optimize: true, ct);
            if (error != PostError.None)
                return (null, error);

            post.CoverData = cover.Data;
            post.CoverContentType = cover.ContentType;
        }

        var uploads = request.Images ?? [];
        var positions = imageOrder ?? Enumerable.Repeat(-1, uploads.Length).ToArray();
        if (positions.Length > CreatePost.MaxImages || positions.Count(p => p == -1) != uploads.Length)
            return (null, PostError.ImageCount);

        var existing = original?.Images.ToDictionary(image => image.Position);
        var nextUpload = 0;
        for (var i = 0; i < positions.Length; i++)
        {
            if (positions[i] != -1)
            {
                if (existing == null || !existing.Remove(positions[i], out var retained))
                    return (null, PostError.InvalidContent);

                post.Images.Add(new PostImage { Position = i, Data = retained.Data, ContentType = retained.ContentType });
                continue;
            }

            var (image, error) = await PostImageReader.ReadAsync(uploads[nextUpload++], optimize: true, ct);
            if (error != PostError.None)
                return (null, error);

            image.Position = i;
            post.Images.Add(image);
        }

        foreach (var id in ids)
            post.Books.Add(new PostBook { PostId = post.Id, BookId = id });

        return (post, PostError.None);
    }
}
