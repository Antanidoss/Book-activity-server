using BookActivity.Domain.Cache;
using BookActivity.Infrastructure.Data.EF;
using GreenDonut;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed record BookRating(float Average, int Count);

internal sealed record GetBookRatings(IReadOnlyList<Guid> Ids) : IRequest<IReadOnlyDictionary<Guid, BookRating>>;

internal sealed class GetBookRatingsHandler(BookActivityContext db, CatalogCache cache)
    : IRequestHandler<GetBookRatings, IReadOnlyDictionary<Guid, BookRating>>
{
    public async Task<IReadOnlyDictionary<Guid, BookRating>> Handle(GetBookRatings request, CancellationToken ct) =>
        await cache.GetManyAsync<Guid, BookRating>(CatalogPart.Rating, request.Ids, TimeSpan.FromMinutes(10),
            ids => db.Books.Where(b => ids.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    Average = b.BookOpinions.Select(o => (float?)o.Grade).Average() ?? 0,
                    Count = b.BookOpinions.Count
                }).ToDictionaryAsync(b => b.Id, b => new BookRating(b.Average, b.Count), ct), ct);
}

public sealed class BookRatingDataLoader(IBatchScheduler scheduler, IServiceScopeFactory scopes)
    : BatchDataLoader<Guid, BookRating>(scheduler, new DataLoaderOptions())
{
    protected override async Task<IReadOnlyDictionary<Guid, BookRating>> LoadBatchAsync(
        IReadOnlyList<Guid> keys, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new GetBookRatings(keys), ct);
    }
}
