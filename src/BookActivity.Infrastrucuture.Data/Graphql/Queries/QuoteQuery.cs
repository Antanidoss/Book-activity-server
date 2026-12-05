using System;
using System.Linq;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using HotChocolate;
using HotChocolate.Types;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed class QuoteItem
{
    public Guid Id
    {
        get; set;
    }
    public string Note
    {
        get; set;
    }
    public Guid BookId
    {
        get; set;
    }
    public string BookTitle
    {
        get; set;
    }
    public Guid UserId
    {
        get; set;
    }
    public string UserName
    {
        get; set;
    }
    public int LikesCount
    {
        get; set;
    }
    public bool HasLike
    {
        get; set;
    }
    public Guid? ActiveBookId
    {
        get; set;
    }
    public Guid? QuoteFileVersion
    {
        get; set;
    }
    public string QuoteLocation
    {
        get; set;
    }
}

[ExtendObjectType("Query")]
public sealed class QuoteQuery
{
    public IQueryable<QuoteItem> GetQuoteLocations([Service] BookActivityContext db, [Service] CurrentUser currentUser, Guid activeBookId)
    {
        var userId = currentUser?.Id;
        return db.BookNotes.Where(n => n.IsQuote && n.ActiveBookId == activeBookId && n.ActiveBook.UserId == userId &&
                n.QuoteLocation != null && db.ReaderFiles.Any(f => f.ActiveBookId == activeBookId && f.Version == n.QuoteFileVersion))
            .Select(n => new QuoteItem { Id = n.Id, ActiveBookId = n.ActiveBookId, QuoteFileVersion = n.QuoteFileVersion, QuoteLocation = n.QuoteLocation });
    }

    [UseOffsetPaging(IncludeTotalCount = true)]
    public IQueryable<QuoteItem> GetQuotes([Service] BookActivityContext db, [Service] CurrentUser currentUser, Guid? bookId, Guid? userId)
    {
        var currentUserId = currentUser?.Id;
        var quotes = db.BookNotes.Where(n => n.IsQuote && (!bookId.HasValue || n.ActiveBook.BookId == bookId) && (!userId.HasValue || n.ActiveBook.UserId == userId));
        var ordered = bookId.HasValue
            ? quotes.OrderByDescending(n => n.Likes.Count).ThenBy(n => n.Id)
            : quotes.OrderByDescending(n => n.TimeOfCreation).ThenBy(n => n.Id);
        return ordered.Select(n => new QuoteItem
        {
            Id = n.Id,
            Note = n.Note,
            BookId = n.ActiveBook.BookId,
            BookTitle = n.ActiveBook.Book.Title,
            UserId = n.ActiveBook.UserId,
            UserName = n.ActiveBook.User.UserName,
            LikesCount = n.Likes.Count,
            HasLike = n.Likes.Any(l => l.UserIdWhoLike == currentUserId),
            ActiveBookId = n.ActiveBook.UserId == currentUserId && db.ReaderFiles.Any(f => f.ActiveBookId == n.ActiveBookId && f.Version == n.QuoteFileVersion) ? n.ActiveBookId : null,
            QuoteFileVersion = n.ActiveBook.UserId == currentUserId ? n.QuoteFileVersion : null,
            QuoteLocation = n.ActiveBook.UserId == currentUserId ? n.QuoteLocation : null
        });
    }
}
