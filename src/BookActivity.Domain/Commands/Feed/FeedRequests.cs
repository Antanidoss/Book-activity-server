using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record FeedBook(Guid Id, string Title, string ImageDataBase64);
public sealed record FeedItem(string Type, Guid Id, Guid UserId, string UserName, string Content, DateTime CreatedAt, Guid? BookId, string BookTitle, bool Following, bool Relevant, float? Grade = null)
{
    public string AvatarDataBase64 { get; set; }
    public IReadOnlyList<FeedBook> Books { get; set; } = Array.Empty<FeedBook>();
}
public sealed record ViewInput(string Type, Guid Id);
public sealed record GetGuestFeed(DateTime? Before, Guid? AfterId, string AfterType) : IRequest<IReadOnlyList<FeedItem>>;
public sealed record GetFeed(Guid UserId, bool Seen, ViewInput[] Exclude, Guid? SessionId = null, DateTime? Before = null) : IRequest<IReadOnlyList<FeedItem>>;
public sealed record GetPosts(Guid UserId, DateTime? Before = null, Guid? AfterId = null) : IRequest<IReadOnlyList<FeedItem>>;
public sealed record GetPost(Guid Id) : IRequest<FeedItem>;
public sealed record CreatePost(Guid UserId, string Content, Guid? BookId, Guid[] BookIds = null) : IRequest<bool>;
public sealed record DeletePost(Guid UserId, Guid Id) : IRequest<bool>;
public sealed record MarkFeedViews(Guid UserId, ViewInput[] Items) : IRequest<bool>;
