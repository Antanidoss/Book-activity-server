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
        var validation = await new CreatePostValidation().ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return validation.Errors[0].PropertyName switch
            {
                nameof(request.Title) => PostError.Title,
                nameof(request.Preview) => PostError.Preview,
                nameof(request.Images) => request.Images.Length > CreatePost.MaxImages ? PostError.ImageCount : PostError.ImageSize,
                nameof(request.Cover) => PostError.ImageSize,
                _ => PostError.InvalidContent
            };
        }

        if (request.BookIds?.Length > 20)
            return PostError.Books;

        var ids = (request.BookIds ?? Array.Empty<Guid>()).Distinct().ToArray();
        if (ids.Length > 20 || ids.Contains(Guid.Empty) || await db.Books.CountAsync(b => ids.Contains(b.Id), ct) != ids.Length)
            return PostError.Books;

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
                return error;

            post.CoverData = cover.Data;
            post.CoverContentType = cover.ContentType;
        }

        for (var i = 0; i < (request.Images?.Length ?? 0); i++)
        {
            var (image, error) = await PostImageReader.ReadAsync(request.Images[i], optimize: true, ct);
            if (error != PostError.None)
                return error;

            image.Position = i;
            post.Images.Add(image);
        }

        foreach (var id in ids)
            post.Books.Add(new PostBook { PostId = post.Id, BookId = id });
        db.Posts.Add(post);
        await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Posts, ct);

        return PostError.None;
    }
}
