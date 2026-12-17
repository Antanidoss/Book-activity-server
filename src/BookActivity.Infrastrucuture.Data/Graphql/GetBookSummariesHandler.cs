using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Infrastructure.Data.EF;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

internal sealed class GetBookSummariesHandler(BookActivityContext db)
    : IRequestHandler<GetBookSummaries, IReadOnlyDictionary<BookSummaryKey, BookSummary>>
{
    public async Task<IReadOnlyDictionary<BookSummaryKey, BookSummary>> Handle(
        GetBookSummaries request, CancellationToken cancellationToken)
    {
        var result = new Dictionary<BookSummaryKey, BookSummary>();
        foreach (var group in request.Keys.GroupBy(k => k.UserId))
        {
            var ids = group.Select(k => k.BookId).ToArray();
            var userId = group.Key;
            var summaries = await db.Books.Where(b => ids.Contains(b.Id)).Select(b => new
            {
                b.Id,
                Summary = new BookSummary(
                    b.BookOpinions.Select(o => (float?)o.Grade).Average() ?? 0,
                    b.BookOpinions.Count,
                    userId != null && b.ActiveBooks.Any(a => a.UserId == userId),
                    userId != null && b.BookOpinions.Any(o => o.UserId == userId),
                    userId != null && (db.Users.Any(u => u.Id == userId && u.WantedBooks.Any(w => w.Id == b.Id)) ||
                        db.LibraryPlans.Any(p => p.UserId == userId && p.BookId == b.Id)))
            }).ToListAsync(cancellationToken);
            foreach (var summary in summaries)
                result[new(summary.Id, userId)] = summary.Summary;
        }

        return result;
    }
}
