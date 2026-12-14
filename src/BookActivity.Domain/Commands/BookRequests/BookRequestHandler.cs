using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace BookActivity.Domain.Commands.BookRequests;

internal sealed class BookRequestHandler(IDbContext db) :
    IRequestHandler<SubmitBookRequest, bool>,
    IRequestHandler<PendingBookRequests, BookRequest[]>,
    IRequestHandler<ResolveBookRequest, ApiErrorCode?>
{
    public async Task<bool> Handle(SubmitBookRequest request, CancellationToken ct)
    {
        static string Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var details = request with
        {
            Title = Clean(request.Title),
            Author = Clean(request.Author),
            Isbn = Clean(request.Isbn)
        };
        if (!(await new SubmitBookRequestValidator().ValidateAsync(details, ct)).IsValid)
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"submit-book-request:{details.UserId}", ct);
        if (await db.BookRequests.AnyAsync(r => r.UserId == details.UserId && r.Title == details.Title &&
            r.Author == details.Author && r.Isbn == details.Isbn, ct))
            return true;

        db.BookRequests.Add(new BookRequest
        {
            UserId = details.UserId,
            Title = details.Title,
            Author = details.Author,
            Isbn = details.Isbn
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public Task<BookRequest[]> Handle(PendingBookRequests request, CancellationToken ct) =>
        db.BookRequests.AsNoTracking().OrderBy(r => r.SubmittedAt).ThenBy(r => r.Id)
            .Skip(request.Skip).Take(PendingBookRequests.PageSize + 1).ToArrayAsync(ct);

    public async Task<ApiErrorCode?> Handle(ResolveBookRequest command, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"book-request:{command.RequestId}", ct);
        var request = await db.BookRequests.SingleOrDefaultAsync(r => r.Id == command.RequestId, ct);
        if (request == null)
            return ApiErrorCode.BookRequestClosed;

        var bookId = command.ExistingBookId;
        string title;
        if (bookId.HasValue)
        {
            title = await db.Books.Where(b => b.Id == bookId.Value).Select(b => b.Title).SingleOrDefaultAsync(ct);
            if (title == null)
                return ApiErrorCode.RequestedBookMissing;
        }
        else
        {
            var draft = command.NewBook;
            if (draft == null || !draft.IsValid())
                return ApiErrorCode.InvalidRequestedBook;

            if (await db.Authors.CountAsync(a => draft.AuthorIds.Contains(a.Id), ct) != draft.AuthorIds.Count() ||
                await db.Categories.CountAsync(c => draft.CategoryIds.Contains(c.Id), ct) != draft.CategoryIds.Count())
                return ApiErrorCode.InvalidRequestedBook;

            var book = draft.CreateBook();
            db.Books.Add(book);
            bookId = book.Id;
            title = book.Title;
        }

        var description = "book-request:" + JsonConvert.SerializeObject(new
        {
            bookId,
            title,
            alreadyAdded = command.ExistingBookId.HasValue
        });
        var notice = new Notification(description, request.UserId);
        db.Notifications.Add(notice);
        db.OutboxMessages.Add(OutboxMessage.Create(new NotificationModel(notice.Id, request.UserId, description)));
        db.BookRequests.Remove(request);
        try
        {
            await db.SaveCommandChangesAsync(ct);
        }
        catch (DbUpdateException) when (command.NewBook != null)
        {
            await transaction.RollbackAsync(ct);
            db.ClearChangeTracker();
            if (await db.Books.AnyAsync(b => b.Title == title, ct))
                return ApiErrorCode.RequestedTitleAlreadyExists;

            throw;
        }

        await transaction.CommitAsync(ct);
        return null;
    }
}
