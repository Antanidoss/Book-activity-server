using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Shelves;

internal sealed class ShelfHandler(IDbContext db, CatalogCache cache) :
    IRequestHandler<GetShelfLayout, ShelfLayout>,
    IRequestHandler<RenameShelf, ShelfStatus>,
    IRequestHandler<SaveShelfOrder, ShelfStatus>,
    IRequestHandler<ListShelves, ShelfSummary[]>,
    IRequestHandler<ListShelfBooks, FeedBook[]>,
    IRequestHandler<CreateShelf, ShelfStatus>,
    IRequestHandler<SetShelfBook, ShelfStatus>,
    IRequestHandler<DeleteShelf, ShelfStatus>
{
    private const int ShelfLimit = 10;
    private const int PageSize = 40;
    private static readonly TimeSpan ShelfLifetime = TimeSpan.FromMinutes(5);

    private IQueryable<BookShelf> Owned(Guid userId) => db.BookShelves.Where(s => s.UserId == userId);

    private async Task<BookShelf> LockShelf(Guid userId, Guid shelfId, CancellationToken ct)
    {
        await db.AcquireLockAsync($"shelf:{userId}:{shelfId}", ct);
        return await Owned(userId).SingleOrDefaultAsync(s => s.Id == shelfId, ct);
    }

    public Task<ShelfSummary[]> Handle(ListShelves request, CancellationToken ct) =>
        cache.GetForUserAsync(CatalogPart.Shelves, request.UserId, request, ShelfLifetime,
            () => Owned(request.UserId).OrderBy(s => s.CreatedAt).ThenBy(s => s.Id)
                .Select(s => new ShelfSummary(s.Id, s.Name, s.Items.Count,
                    request.BookId.HasValue && s.Items.Any(i => i.BookId == request.BookId), s.IsPublic))
                .ToArrayAsync(ct), ct);

    public Task<ShelfLayout> Handle(GetShelfLayout request, CancellationToken ct) =>
        cache.GetForUserAsync(CatalogPart.Shelves, request.UserId, request, ShelfLifetime,
            () => LoadLayout(request, ct), ct);

    private async Task<ShelfLayout> LoadLayout(GetShelfLayout request, CancellationToken ct)
    {
        var shelves = await Handle(new ListShelves(request.UserId, null), ct);
        var saved = await db.Users.Where(u => u.Id == request.UserId).Select(u => u.ShelfOrder).SingleAsync(ct);
        var order = ShelfLayout.ResolveOrder(saved, shelves.Select(s => s.Id));
        return new ShelfLayout(shelves, order, ShelfLayout.ResolveAllIndex(saved, order));
    }

    public async Task<ShelfStatus> Handle(SaveShelfOrder request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"shelves:{request.UserId}", ct);
        var ids = await Owned(request.UserId).Select(s => s.Id).ToArrayAsync(ct);
        var keys = ShelfLayout.ResolveOrder(null, ids).ToHashSet();
        var includesAll = request.Order?.Contains(ShelfLayout.All) == true;
        if (includesAll)
        {
            keys.Add(ShelfLayout.All);
        }

        if (request.Order?.Length != keys.Count || !keys.SetEquals(request.Order))
        {
            return ShelfStatus.InvalidOrder;
        }

        var user = await db.Users.SingleAsync(u => u.Id == request.UserId, ct);
        var order = request.Order.ToList();
        if (!includesAll)
        {
            order.Insert(ShelfLayout.ResolveAllIndex(user.ShelfOrder, keys), ShelfLayout.All);
        }

        user.ShelfOrder = order.ToArray();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ShelfStatus.Ok;
    }

    public async Task<ShelfStatus> Handle(RenameShelf request, CancellationToken ct)
    {
        var input = new CreateShelf(request.UserId, request.Name?.Trim(), null);
        if (!(await new CreateShelfValidator().ValidateAsync(input, ct)).IsValid)
            return ShelfStatus.InvalidName;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var shelf = await LockShelf(request.UserId, request.ShelfId, ct);
        if (shelf == null)
            return ShelfStatus.MissingShelf;

        shelf.Name = input.Name;
        if (request.IsPublic.HasValue)
            shelf.IsPublic = request.IsPublic.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ShelfStatus.Ok;
    }

    public Task<FeedBook[]> Handle(ListShelfBooks request, CancellationToken ct) =>
        cache.GetForUserAsync(CatalogPart.Shelves, request.UserId, request, ShelfLifetime,
            () => LoadBooks(request, ct), ct);

    private async Task<FeedBook[]> LoadBooks(ListShelfBooks request, CancellationToken ct)
    {
        var shelf = Owned(request.UserId).Where(s => s.Id == request.ShelfId);
        if (!await shelf.AnyAsync(ct))
            return null;

        return await shelf.SelectMany(s => s.Items).Select(i => i.Book)
            .OrderBy(b => b.Title).ThenBy(b => b.Id).Skip(request.Skip).Take(PageSize)
            .Select(b => new FeedBook(b.Id, b.Title,
                BookCover.Url(b.Id, b.TimeOfCreation, b.TimeOfUpdate, b.GoogleCoverIsbn), b.OpenLibraryCoverId))
            .ToArrayAsync(ct);
    }

    public async Task<ShelfStatus> Handle(CreateShelf request, CancellationToken ct)
    {
        var trimmed = request with
        {
            Name = request.Name?.Trim()
        };
        if (!(await new CreateShelfValidator().ValidateAsync(trimmed, ct)).IsValid)
            return ShelfStatus.InvalidName;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"shelves:{request.UserId}", ct);
        if (await Owned(request.UserId).CountAsync(ct) >= ShelfLimit)
            return ShelfStatus.LimitReached;

        var shelf = new BookShelf
        {
            Id = request.Id,
            UserId = request.UserId,
            Name = trimmed.Name,
            IsPublic = request.IsPublic,
            CreatedAt = DateTime.UtcNow
        };
        if (request.BookId is Guid bookId)
        {
            if (!await db.Books.AnyAsync(b => b.Id == bookId, ct))
                return ShelfStatus.MissingBook;

            await db.AcquireLockAsync($"reader-create:{request.UserId}:{bookId}", ct);
            await LibraryPlans.PlanAsync(db, request.UserId, bookId, ct);
            shelf.Items.Add(new BookShelfItem { BookId = bookId });
        }

        db.BookShelves.Add(shelf);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ShelfStatus.Ok;
    }

    public async Task<ShelfStatus> Handle(SetShelfBook request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (request.Add)
            await db.AcquireLockAsync($"reader-create:{request.UserId}:{request.BookId}", ct);

        if (await LockShelf(request.UserId, request.ShelfId, ct) == null)
            return ShelfStatus.MissingShelf;

        var item = await db.BookShelfItems.SingleOrDefaultAsync(
            i => i.ShelfId == request.ShelfId && i.BookId == request.BookId, ct);
        if (request.Add && item == null)
        {
            if (!await db.Books.AnyAsync(b => b.Id == request.BookId, ct))
                return ShelfStatus.MissingBook;

            await LibraryPlans.PlanAsync(db, request.UserId, request.BookId, ct);
            db.BookShelfItems.Add(new BookShelfItem { ShelfId = request.ShelfId, BookId = request.BookId });
        }
        else if (!request.Add && item != null)
        {
            db.BookShelfItems.Remove(item);
        }

        await db.SaveChangesAsync(ct);
        if (!request.Add)
        {
            await LibraryPlans.RemoveUnusedCoversAsync(db, request.UserId, request.BookId, ct);
        }

        db.InvalidateAfterCommit(CatalogPart.Shelves, request.UserId);
        db.InvalidateAfterCommit(CatalogPart.LibraryPage, request.UserId);
        await transaction.CommitAsync(ct);
        return ShelfStatus.Ok;
    }

    public async Task<ShelfStatus> Handle(DeleteShelf request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"shelves:{request.UserId}", ct);
        var shelf = await LockShelf(request.UserId, request.ShelfId, ct);
        if (shelf == null)
            return ShelfStatus.MissingShelf;

        db.BookShelves.Remove(shelf);
        await db.SaveChangesAsync(ct);
        await LibraryPlans.RemoveUnusedCoversAsync(db, request.UserId, null, ct);
        await transaction.CommitAsync(ct);
        return ShelfStatus.Ok;
    }
}
