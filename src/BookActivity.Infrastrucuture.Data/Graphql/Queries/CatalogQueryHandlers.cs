using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchBooks(int MinimumRating, int MaximumRating) : IRequest<IQueryable<Book>>;
internal sealed record SearchUsers(string Name, string CompletedBook) : IRequest<IQueryable<AppUser>>;
internal sealed record SearchActiveBooks(Guid UserId, bool WithFullRead, bool? Completed) : IRequest<IQueryable<ActiveBook>>;
internal sealed record SearchWantedBooks(Guid UserId) : IRequest<IQueryable<Book>>;
internal sealed record SearchFollowUsers(Guid UserId, bool Followers) : IRequest<IQueryable<AppUser>>;

internal sealed class CatalogQueryHandlers(BookActivityContext context) : IRequestHandler<SearchBooks, IQueryable<Book>>,
    IRequestHandler<SearchUsers, IQueryable<AppUser>>, IRequestHandler<SearchActiveBooks, IQueryable<ActiveBook>>,
    IRequestHandler<SearchFollowUsers, IQueryable<AppUser>>, IRequestHandler<SearchWantedBooks, IQueryable<Book>>
{
    public Task<IQueryable<Book>> Handle(SearchBooks request, CancellationToken cancellationToken)
    {
        var books = context.Books.AsQueryable();
        if (request.MinimumRating != BookOpinion.GradeMin || request.MaximumRating != BookOpinion.GradeMax)
            books = books.Where(new BookByRatingRange(request.MinimumRating, request.MaximumRating));

        return Task.FromResult(books);
    }

    public Task<IQueryable<AppUser>> Handle(SearchUsers request, CancellationToken cancellationToken)
    {
        var users = context.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            var search = request.Name.Trim().ToLower();
            users = users.Where(u => u.UserName.ToLower().Contains(search));
        }

        if (!string.IsNullOrWhiteSpace(request.CompletedBook))
        {
            var search = request.CompletedBook.Trim().ToLower();
            users = users.Where(u => u.ActiveBooks.Any(b => b.ReadingFraction >= 1 && b.Book.Title.ToLower().Contains(search)));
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
        Task.FromResult(context.Users.Where(u => u.Id == request.UserId).SelectMany(u => u.WantedBooks).OrderBy(b => b.Id).AsQueryable());

    public Task<IQueryable<AppUser>> Handle(SearchFollowUsers request, CancellationToken cancellationToken)
    {
        var users = request.Followers
            ? context.Subscriptions.Where(s => s.SubscribedUserId == request.UserId).Select(s => s.UserWhoSubscribed).OrderBy(u => u.Id)
            : context.Subscriptions.Where(s => s.UserIdWhoSubscribed == request.UserId).Select(s => s.SubscribedUser).OrderBy(u => u.Id);
        return Task.FromResult<IQueryable<AppUser>>(users);
    }
}
