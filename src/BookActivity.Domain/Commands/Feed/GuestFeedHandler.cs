using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class GuestFeedHandler(IDbContext db) : IRequestHandler<GetGuestFeed, IReadOnlyList<FeedItem>>
{
    public async Task<IReadOnlyList<FeedItem>> Handle(GetGuestFeed request, CancellationToken ct)
    {
        new GetGuestFeedValidation().ValidateAndThrow(request);

        var postTie = string.CompareOrdinal(FeedItemTypes.Post, request.AfterType) > 0;
        var quoteTie = string.CompareOrdinal(FeedItemTypes.Quote, request.AfterType) > 0;
        var reviewTie = string.CompareOrdinal(FeedItemTypes.Review, request.AfterType) > 0;
        var posts = await db.Posts.AsNoTracking()
            .Where(p => !request.Before.HasValue || p.TimeOfCreation < request.Before ||
                (p.TimeOfCreation == request.Before &&
                    (p.Id.CompareTo(request.AfterId.Value) > 0 || (p.Id == request.AfterId && postTie))))
            .OrderByDescending(p => p.TimeOfCreation).ThenBy(p => p.Id).Take(20)
            .Select(p => new FeedItem(FeedItemTypes.Post, p.Id, p.UserId, p.User.UserName, p.Content,
                p.TimeOfCreation, null, null, false, false, null))
            .ToListAsync(ct);

        var reviews = await FeedPresentation.Reviews(db).AsNoTracking()
            .Where(p => !request.Before.HasValue || p.TimeOfCreation < request.Before ||
                (p.TimeOfCreation == request.Before &&
                    (p.Id.CompareTo(request.AfterId.Value) > 0 || (p.Id == request.AfterId && reviewTie))))
            .OrderByDescending(p => p.TimeOfCreation).ThenBy(p => p.Id).Take(20)
            .Select(p => new FeedItem(FeedItemTypes.Review, p.Id, p.UserId, p.User.UserName, p.Description,
                p.TimeOfCreation, p.BookId, p.Book.Title, false, false, p.Grade))
            .ToListAsync(ct);

        var quotes = await db.BookNotes.AsNoTracking()
            .Where(p => p.IsQuote && (!request.Before.HasValue || p.TimeOfCreation < request.Before ||
                (p.TimeOfCreation == request.Before &&
                    (p.Id.CompareTo(request.AfterId.Value) > 0 || (p.Id == request.AfterId && quoteTie)))))
            .OrderByDescending(p => p.TimeOfCreation).ThenBy(p => p.Id).Take(20)
            .Select(p => new FeedItem(FeedItemTypes.Quote, p.Id, p.ActiveBook.UserId, p.ActiveBook.User.UserName,
                p.Note, p.TimeOfCreation, p.ActiveBook.BookId, p.ActiveBook.Book.Title, false, false, null))
            .ToListAsync(ct);

        var items = posts.Concat(reviews).Concat(quotes).OrderByDescending(p => p.CreatedAt)
            .ThenBy(p => p.Id).ThenBy(p => p.Type, StringComparer.Ordinal).Take(20).ToList();

        return await FeedPresentation.PopulateAsync(db, items, null, request.AvatarUrls, ct);
    }
}
