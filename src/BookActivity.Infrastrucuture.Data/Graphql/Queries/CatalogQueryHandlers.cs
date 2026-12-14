using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Constants;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed class CatalogQueryHandlers(BookActivityContext context) : IRequestHandler<SearchBooks,
    IQueryable<Book>>,
    IRequestHandler<SearchUsers, IQueryable<AppUser>>, IRequestHandler<SearchActiveBooks, IQueryable<ActiveBook>>,
    IRequestHandler<SearchFollowUsers, IQueryable<AppUser>>, IRequestHandler<SearchWantedBooks, IQueryable<Book>>
{
    public Task<IQueryable<Book>> Handle(SearchBooks request, CancellationToken cancellationToken)
    {
        var books = context.Books.AsQueryable();
        if (request.MinimumRating != BookOpinion.GradeMin || request.MaximumRating != BookOpinion.GradeMax)
        {
            books = books.Where(new BookByRatingRange(request.MinimumRating, request.MaximumRating));
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            var text = term.ToLower();
            var isbn = IsbnValidation.Normalize(term);
            var matchIsbn = isbn.Length > 0 && IsbnValidation.IsValid(isbn);
            books = books.Where(book =>
                book.Title.ToLower().Contains(text) ||
                book.BookAuthors.Any(link =>
                    link.Author.FirstName.ToLower().Contains(text) || link.Author.Surname.ToLower().Contains(text)) ||
                (matchIsbn && book.Isbn != null && book.Isbn.Replace("-", "").Replace(" ", "").ToUpper() == isbn));
        }

        books = request.Sort switch
        {
            CatalogBookSort.Newest => books.OrderByDescending(b => b.TimeOfCreation).ThenBy(b => b.Id),
            CatalogBookSort.Oldest => books.OrderBy(b => b.TimeOfCreation).ThenBy(b => b.Id),
            CatalogBookSort.Popular => books.OrderByDescending(b => b.ActiveBooks.Select(a => a.UserId).Distinct().Count())
                .ThenByDescending(b => b.TimeOfCreation).ThenBy(b => b.Id),
            _ => books
        };

        return Task.FromResult(books);
    }

    public Task<IQueryable<AppUser>> Handle(SearchUsers request, CancellationToken cancellationToken)
    {
        var adminRoleIds = context.Roles.Where(r => r.NormalizedName == RoleNamesConstants.Admin.ToUpperInvariant())
            .Select(r => r.Id);
        var users = context.Users.Where(u => !context.UserRoles.Any(r => r.UserId == u.Id && adminRoleIds.Contains(r.RoleId)));
        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            var search = request.Name.Trim().ToLower();
            var nicknameSearch = search.StartsWith('@') ? search[1..] : search;
            users = users.Where(u => (nicknameSearch != "" && u.UserName.ToLower().Contains(nicknameSearch))
                || (u.FirstName != null && u.FirstName.ToLower().Contains(search))
                || (u.LastName != null && u.LastName.ToLower().Contains(search)));
        }

        if (!string.IsNullOrWhiteSpace(request.CompletedBook))
        {
            var search = request.CompletedBook.Trim().ToLower();
            users = users.Where(u => u.ActiveBooks.Any(b => b.ReadingFraction >= 1
                && b.Book.Title.ToLower().Contains(search)));
        }

        return Task.FromResult(users);
    }

    public Task<IQueryable<ActiveBook>> Handle(SearchActiveBooks request, CancellationToken cancellationToken)
    {
        var query = context.ActiveBooks.Where(a => a.UserId == request.UserId);
        if (!request.WithFullRead)
            query = query.Where(a => a.ReadingFraction < 1);

        if (request.Completed.HasValue)
            query = request.Completed.Value
                ? query.Where(a => a.ReadingFraction >= 1)
                : query.Where(a => a.ReadingFraction < 1);

        return Task.FromResult(query);
    }

    public Task<IQueryable<Book>> Handle(SearchWantedBooks request, CancellationToken cancellationToken) =>
        Task.FromResult(context.Users.Where(u => u.Id == request.UserId).SelectMany(u => u.WantedBooks)
            .OrderBy(b => b.Id).AsQueryable());

    public Task<IQueryable<AppUser>> Handle(SearchFollowUsers request, CancellationToken cancellationToken)
    {
        var users = request.Followers
            ? context.Subscriptions.Where(s => s.SubscribedUserId == request.UserId).Select(s => s.UserWhoSubscribed)
                .OrderBy(u => u.Id)
            : context.Subscriptions.Where(s => s.UserIdWhoSubscribed == request.UserId).Select(s => s.SubscribedUser)
                .OrderBy(u => u.Id);
        return Task.FromResult<IQueryable<AppUser>>(users);
    }
}
