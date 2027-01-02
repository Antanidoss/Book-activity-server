using System;
using HotChocolate;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record LibraryPageBook(Guid Id, string Title, string CoverUrl, int? OpenLibraryCoverId,
    bool HasOpinion, bool IsWanted, string CoverPreview, Guid? PublicEditionId)
{
    public Task<string> GetPersonalCoverUrl(PersonalCoverDataLoader loader,
        [Service] IServiceProvider services, CancellationToken ct) => loader.ForViewerAsync(Id, services, ct);

    public async Task<float> GetAverageRating(BookRatingDataLoader loader, CancellationToken ct) =>
        (await loader.LoadAsync(Id, ct)).Average;
}
