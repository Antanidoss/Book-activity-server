using BookActivity.Domain.Cache;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed class LibraryPageHandler(BookActivityContext db, ISender sender, CatalogCache cache)
    : IRequestHandler<GetLibraryPage, LibraryPage>
{
    private static readonly GetLibraryPageValidator Validator = new();

    public async Task<LibraryPage> Handle(GetLibraryPage request, CancellationToken ct)
    {
        if (!(await Validator.ValidateAsync(request, ct)).IsValid)
        {
            return new(0, []);
        }

        return await cache.GetForUserAsync(CatalogPart.LibraryPage, request.UserId, request, TimeSpan.FromMinutes(1),
            () => LoadAsync(request, ct), ct);
    }

    private async Task<LibraryPage> LoadAsync(GetLibraryPage request, CancellationToken ct)
    {
        var user = request.UserId;
        var books = await sender.Send(new SearchLibraryBooks(user, request.ShelfId, request.WithFullRead,
            request.Completed), ct);
        if (!string.IsNullOrEmpty(request.Title))
        {
            var title = request.Title.ToLower();
            books = books.Where(b => b.Book.Title.ToLower().Contains(title));
        }

        var count = await books.CountAsync(ct);
        if (count <= request.Skip)
        {
            return new(count, []);
        }

        var sorted = request.Sort switch
        {
            LibraryPageSort.CreatedAsc => books.OrderBy(b => b.TimeOfCreation),
            LibraryPageSort.UpdatedDesc => books.OrderByDescending(b => b.TimeOfUpdate),
            _ => books.OrderByDescending(b => b.TimeOfCreation)
        };
        var items = await sorted.ThenBy(b => b.Book.Id).ThenBy(b => b.Id)
            .Skip(request.Skip).Take(request.Take)
            .Select(b => new LibraryPageItem(b.Id, b.ReadingFraction, b.PaperPageCount, b.TimeOfUpdate, b.HasFile,
                new LibraryPageBook(b.Book.Id, b.Book.Title,
                    BookCover.Url(b.Book.Id, b.Book.TimeOfCreation, b.Book.TimeOfUpdate, b.Book.GoogleCoverIsbn),
                    b.Book.OpenLibraryCoverId,
                    b.Book.BookOpinions.Any(o => o.UserId == user),
                    db.LibraryPlans.Any(p => p.UserId == user && p.BookId == b.Book.Id) ||
                    db.Users.Any(u => u.Id == user && u.WantedBooks.Any(w => w.Id == b.Book.Id)),
                    b.Book.CoverPreview, b.Book.PublicEditionId)))
            .ToArrayAsync(ct);
        return new(count, items);
    }
}
