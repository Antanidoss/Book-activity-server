using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Constants;
using MediatR;
using Microsoft.EntityFrameworkCore;
using static Microsoft.EntityFrameworkCore.EF;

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
            PublicEditionId = b.PublicEditionId,
            Description = b.Description,
            Isbn = b.Isbn,
            IsDescriptionMachineTranslated = b.IsDescriptionMachineTranslated,
            LastEditedByAdminId = b.LastEditedByAdminId,
            TimeOfCreation = b.TimeOfCreation,
            TimeOfUpdate = b.TimeOfUpdate,
            GoogleCoverIsbn = b.GoogleCoverIsbn,
            CoverPreview = b.CoverPreview,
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

    public async Task<IQueryable<Book>> Handle(SearchBooks request, CancellationToken cancellationToken)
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

        // A small ID array can be reused by the page, count and both aggregates.
        const int limit = 256;
        Guid[] candidates = null;
        var filterRating = request.MinimumRating != BookOpinion.GradeMin || request.MaximumRating != BookOpinion.GradeMax;
        var aggregate = filterRating || request.Sort == CatalogBookSort.Popular;
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            var pattern = ContainsPattern(term);
            var keyPattern = BookActivityContext.CatalogKey(pattern);
            var titles = context.Books.Where(b => Functions.Like(Property<string>(b, "TitleKey"), keyPattern, @"\"))
                .Select(b => b.Id);
            var matches = context.Set<BookAuthor>().Where(a =>
                    Functions.Like(Property<string>(a.Author, "NameKey"), keyPattern, @"\") ||
                    Functions.Like(Property<string>(a.Author, "OriginalNameKey"), keyPattern, @"\"))
                .Select(a => a.BookId);
            var isbn = IsbnValidation.Normalize(term);
            if (isbn.Length > 0 && IsbnValidation.IsValid(isbn))
            {
                matches = matches.Concat(context.Books.Where(b => b.Isbn != null &&
                    b.Isbn.Replace("-", "").Replace(" ", "").ToUpper() == isbn).Select(b => b.Id));
            }

            var tagKeys = await context.BookTags.Where(tag => Functions.ILike(tag.Name, pattern, @"\"))
                .Select(tag => tag.Key).ToArrayAsync(cancellationToken);
            var formatKeys = BookTag.Formats.Where(pair => pair.Value.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Key).ToArray();
            if (tagKeys.Length > 0 || formatKeys.Length > 0)
            {
                matches = matches.Concat(context.CurrentAnalyses().Where(a =>
                    a.TagKeys.Any(key => tagKeys.Contains(key)) || a.Formats.Any(format => formatKeys.Contains(format)))
                    .Select(a => a.BookId));
            }

            var allMatches = titles.Concat(matches);
            bool broad;
            if (aggregate)
            {
                candidates = await allMatches.Take(limit + 1).ToArrayAsync(cancellationToken);
                broad = candidates.Length > limit;
            }
            else
            {
                // A trigram index cannot narrow a one- or two-character substring.
                // Medium author lists still benefit from looking up books by ID.
                const int authorLimit = 8192;
                broad = term.Length < 3 || await titles.Skip(limit).Concat(matches.Skip(authorLimit))
                    .AnyAsync(cancellationToken);
            }

            if (broad)
            {
                // A frequent title can match most of the catalog. Keep it as a direct predicate.
                books = books.Where(b => Functions.Like(Property<string>(b, "TitleKey"), keyPattern, @"\") ||
                    matches.Contains(b.Id));
            }
            else if (!aggregate)
            {
                books = books.Where(b => allMatches.Contains(b.Id));
            }
        }
        else if (aggregate && request.Tags is { Length: > 0 })
        {
            candidates = await books.Select(b => b.Id).Take(limit + 1).ToArrayAsync(cancellationToken);
        }

        var opinions = context.BookOpinions.AsQueryable();
        var readings = context.ActiveBooks.AsQueryable();
        if (candidates is { Length: <= limit })
        {
            books = books.Where(b => candidates.Contains(b.Id));
            opinions = opinions.Where(o => candidates.Contains(o.BookId));
            readings = readings.Where(a => candidates.Contains(a.BookId));
        }

        if (filterRating)
        {
            var rated = opinions.GroupBy(o => o.BookId)
                .Where(g => g.Average(o => o.Grade) >= request.MinimumRating &&
                    g.Average(o => o.Grade) <= request.MaximumRating)
                .Select(g => g.Key);
            books = books.Where(b => rated.Contains(b.Id));
        }

        if (request.Sort == CatalogBookSort.Popular)
        {
            var popularity = readings.GroupBy(a => a.BookId)
                .Select(g => new { BookId = g.Key, Readers = g.Select(a => a.UserId).Distinct().Count() });
            return books.LeftJoin(popularity, b => b.Id, p => p.BookId,
                    (book, p) => new { Book = book, Readers = (int?)p.Readers ?? 0 })
                .OrderByDescending(b => b.Readers).ThenByDescending(b => b.Book.TimeOfCreation)
                .ThenBy(b => b.Book.Id).Select(b => b.Book);
        }

        return request.Sort switch
        {
            CatalogBookSort.Newest => books.OrderByDescending(b => b.TimeOfCreation).ThenBy(b => b.Id),
            CatalogBookSort.Oldest => books.OrderBy(b => b.TimeOfCreation).ThenBy(b => b.Id),
            _ => books
        };
    }

    private static string ContainsPattern(string term) =>
        "%" + term.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

    public Task<IQueryable<AppUser>> Handle(SearchUsers request, CancellationToken cancellationToken)
    {
        var users = Readers(context, request.SuggestTo);
        var finished = context.ActiveBooks.Where(a => a.ReadingFraction >= 1 || a.ReadingNumber > 1);

        IQueryable<Guid> ReadersOf(string title)
        {
            var pattern = ContainsPattern(BookActivityContext.CatalogKey(title.Trim()));
            return finished.Where(a => Functions.Like(Property<string>(a.Book, "TitleKey"), pattern, @"\"))
                .Select(a => a.UserId);
        }

        foreach (var term in new[] { (Text: request.Name, Books: false), (Text: request.Search, Books: true) })
        {
            if (string.IsNullOrWhiteSpace(term.Text))
            {
                continue;
            }

            var search = term.Text.Trim().ToLower();
            var nicknameSearch = search.StartsWith('@') ? search[1..] : search;
            var byBook = ReadersOf(term.Text);
            users = users.Where(u => (nicknameSearch != "" && u.UserName.ToLower().Contains(nicknameSearch))
                || ((u.FirstName ?? "") + " " + (u.LastName ?? "")).ToLower().Contains(search)
                || (term.Books && byBook.Contains(u.Id)));
        }

        if (!string.IsNullOrWhiteSpace(request.CompletedBook))
        {
            var byBook = ReadersOf(request.CompletedBook);
            users = users.Where(u => byBook.Contains(u.Id));
        }

        if (request.Sort == ReaderSort.Completed)
        {
            var counts = finished.GroupBy(a => a.UserId).Select(g => new { UserId = g.Key, Count = g.Count() });
            return Task.FromResult(users.LeftJoin(counts, u => u.Id, c => c.UserId,
                    (user, c) => new { User = user, Count = (int?)c.Count ?? 0 })
                .OrderByDescending(x => x.Count).ThenBy(x => x.User.Id).Select(x => x.User));
        }

        var since = DateTime.UtcNow.AddDays(-30);
        var ordered = request.Sort switch
        {
            ReaderSort.Popular => users.OrderByDescending(u => u.Subscribers.Count),
            ReaderSort.Trending => users.OrderByDescending(u => u.Subscribers.Count(s => s.TimeOfCreation >= since)),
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
