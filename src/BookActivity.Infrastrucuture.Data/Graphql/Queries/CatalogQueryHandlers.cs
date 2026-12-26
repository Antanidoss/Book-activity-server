using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Constants;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed class CatalogQueryHandlers(BookActivityContext context) : IRequestHandler<SearchBooks,
    IQueryable<Book>>,
    IRequestHandler<SearchLibraryBooks, IQueryable<LibraryBook>>,
    IRequestHandler<SearchUsers, IQueryable<AppUser>>, IRequestHandler<SearchActiveBooks, IQueryable<ActiveBook>>,
    IRequestHandler<SearchFollowUsers, IQueryable<AppUser>>, IRequestHandler<SearchWantedBooks, IQueryable<Book>>
{
    internal static IQueryable<Book> WithAuthorsForPicks(IQueryable<Book> books) =>
        books.Select(b => new Book(b.Id)
        {
            Title = b.Title,
            Description = b.Description,
            Isbn = b.Isbn,
            IsDescriptionMachineTranslated = b.IsDescriptionMachineTranslated,
            LastEditedByAdminId = b.LastEditedByAdminId,
            TimeOfCreation = b.TimeOfCreation,
            TimeOfUpdate = b.TimeOfUpdate,
            OpenLibraryCoverId = b.OpenLibraryCoverId,
            BookAuthors = b.BookAuthors.Select(a => new BookAuthor(a.Author)
            {
                Id = a.Id,
                BookId = a.BookId,
                AuthorId = a.AuthorId,
                TimeOfCreation = a.TimeOfCreation,
                TimeOfUpdate = a.TimeOfUpdate
            }).ToArray()
        });

    public Task<IQueryable<Book>> Handle(SearchBooks request, CancellationToken cancellationToken)
    {
        var books = context.Books.AsQueryable();
        if (request.Tags is { Length: > 0 })
        {
            var keys = request.Tags.Select(BookTag.Parse).Where(tag => tag != null)
                .Select(tag => tag.Key).Distinct().ToArray();
            var formats = keys.Select(BookTag.FormatKey).Where(format => format != null).ToArray();
            var matching = context.CurrentAnalyses().Where(a =>
                a.TagKeys.Any(key => keys.Contains(key)) || a.Formats.Any(format => formats.Contains(format)));
            books = books.Where(b => matching.Any(a => a.BookId == b.Id));
        }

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
            var tagKeys = context.BookTags.Where(tag => tag.Name.ToLower().Contains(text)).Select(tag => tag.Key);
            var formatKeys = BookTag.Formats.Where(pair => pair.Value.Name.ToLowerInvariant().Contains(text))
                .Select(pair => pair.Key).ToArray();
            var tagged = context.CurrentAnalyses().Where(analysis =>
                analysis.TagKeys.Any(key => tagKeys.Contains(key)) ||
                analysis.Formats.Any(format => formatKeys.Contains(format)));
            books = books.Where(book =>
                book.Title.ToLower().Contains(text) ||
                book.BookAuthors.Any(link =>
                    (link.Author.FirstName + " " + link.Author.Surname).ToLower().Contains(text) ||
                    (link.Author.OriginalName != null && link.Author.OriginalName.ToLower().Contains(text))) ||
                (matchIsbn && book.Isbn != null && book.Isbn.Replace("-", "").Replace(" ", "").ToUpper() == isbn) ||
                tagged.Any(analysis => analysis.BookId == book.Id));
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
        var users = Readers(context, request.SuggestTo);
        foreach (var term in new[] { (Text: request.Name, Books: false), (Text: request.Search, Books: true) })
        {
            if (string.IsNullOrWhiteSpace(term.Text))
            {
                continue;
            }

            var search = term.Text.Trim().ToLower();
            var nicknameSearch = search.StartsWith('@') ? search[1..] : search;
            users = users.Where(u => (nicknameSearch != "" && u.UserName.ToLower().Contains(nicknameSearch))
                || ((u.FirstName ?? "") + " " + (u.LastName ?? "")).ToLower().Contains(search)
                || (term.Books && u.ActiveBooks.Any(b => (b.ReadingFraction >= 1 || b.ReadingNumber > 1)
                    && b.Book.Title.ToLower().Contains(search))));
        }

        if (!string.IsNullOrWhiteSpace(request.CompletedBook))
        {
            var search = request.CompletedBook.Trim().ToLower();
            users = users.Where(u => u.ActiveBooks.Any(b => (b.ReadingFraction >= 1 || b.ReadingNumber > 1)
                && b.Book.Title.ToLower().Contains(search)));
        }

        var since = DateTime.UtcNow.AddDays(-30);
        var ordered = request.Sort switch
        {
            ReaderSort.Popular => users.OrderByDescending(u => u.Subscribers.Count),
            ReaderSort.Trending => users.OrderByDescending(u => u.Subscribers.Count(s => s.TimeOfCreation >= since)),
            ReaderSort.Completed => users.OrderByDescending(u => u.ActiveBooks.Count(b =>
                b.ReadingFraction >= 1 || b.ReadingNumber > 1)),
            ReaderSort.Reviews => users.OrderByDescending(u => u.BookOpinions.Count()),
            ReaderSort.Newest => users.OrderByDescending(u => u.RegisteredAt.HasValue)
                .ThenByDescending(u => u.RegisteredAt),
            _ => null
        };

        return Task.FromResult(ordered == null ? users : ordered.ThenBy(u => u.Id));
    }

    internal static IQueryable<AppUser> Readers(BookActivityContext context, Guid? suggestTo)
    {
        var adminRoleIds = context.Roles.Where(r => r.NormalizedName == RoleNamesConstants.Admin.ToUpperInvariant())
            .Select(r => r.Id);

        var users = context.Users.Where(u => !context.UserRoles.Any(r =>
            r.UserId == u.Id && adminRoleIds.Contains(r.RoleId)));

        return suggestTo is Guid viewer
            ? users.Where(u => u.Id != viewer && !u.Subscribers.Any(s => s.UserIdWhoSubscribed == viewer))
            : users;
    }

    public Task<IQueryable<LibraryBook>> Handle(SearchLibraryBooks request, CancellationToken cancellationToken)
    {
        var active = context.ActiveBooks.Where(a => a.UserId == request.UserId);
        var planned = context.LibraryPlans.Where(p => p.UserId == request.UserId);
        var shelves = context.BookShelves.Where(s => s.UserId == request.UserId);
        if (request.ShelfId.HasValue)
            shelves = shelves.Where(s => s.Id == request.ShelfId);

        var ids = shelves.SelectMany(s => s.Items).Select(i => i.BookId);
        if (!request.ShelfId.HasValue)
            ids = ids.Union(active.Select(a => a.BookId)).Union(planned.Select(p => p.BookId));

        var books = from book in context.Books.Where(b => ids.Contains(b.Id))
                    from reading in active.Where(a => a.BookId == book.Id).DefaultIfEmpty()
                    from plan in planned.Where(p => p.BookId == book.Id).DefaultIfEmpty()
                    select new LibraryBook
                    {
                        Id = (Guid?)reading.Id,
                        HasFile = context.ReaderFiles.Any(f => f.ActiveBookId == reading.Id),
                        Book = book,
                        ReadingFraction = (double?)reading.ReadingFraction ?? 0,
                        PaperPageCount = reading.PaperPageCount,
                        TimeOfCreation = (DateTime?)reading.TimeOfCreation ?? (DateTime?)plan.AddedAt ?? book.TimeOfCreation,
                        TimeOfUpdate = (DateTime?)reading.TimeOfUpdate ?? (DateTime?)plan.AddedAt ?? book.TimeOfUpdate
                    };
        if (!request.WithFullRead || request.Completed == false)
            books = books.Where(b => b.Id != null && b.ReadingFraction < 1);
        if (request.Completed == true)
            books = books.Where(b => b.Id != null && b.ReadingFraction >= 1);

        return Task.FromResult(books);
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
        Task.FromResult(context.Books.Where(b =>
            context.Users.Any(u => u.Id == request.UserId && u.WantedBooks.Any(w => w.Id == b.Id)) ||
            (request.IncludePrivate && context.LibraryPlans.Any(p => p.UserId == request.UserId && p.BookId == b.Id)))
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
