using Microsoft.Extensions.DependencyInjection;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using HotChocolate;
using HotChocolate.Types;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Extensions;

[ExtendObjectType(typeof(Book))]
public sealed class BookExtensions
{
    public async Task<bool> GetIsActiveBook([Parent(requires: nameof(Book.Id))] Book book, BookSummaryDataLoader loader,
        [Service] IServiceProvider services, CancellationToken ct) =>
        (await loader.LoadAsync(new BookSummaryKey(book.Id, services.GetService<CurrentUser>()?.Id), ct)).IsActive;

    public async Task<bool> GetIsWanted([Parent(requires: nameof(Book.Id))] Book book, BookSummaryDataLoader loader,
        [Service] IServiceProvider services, CancellationToken ct) =>
        (await loader.LoadAsync(new BookSummaryKey(book.Id, services.GetService<CurrentUser>()?.Id), ct)).IsWanted;

    public Task<string> GetPersonalCoverUrl([Parent(requires: nameof(Book.Id))] Book book,
        PersonalCoverDataLoader loader, [Service] IServiceProvider services, CancellationToken ct) =>
        loader.ForViewerAsync(book.Id, services, ct);

    public string GetCoverUrl([Parent(requires: "Id TimeOfCreation TimeOfUpdate GoogleCoverIsbn")] Book book) =>
        BookCover.Url(book.Id, book.TimeOfCreation, book.TimeOfUpdate, book.GoogleCoverIsbn);

    [BindMember(nameof(Book.ImageData))]
    public Task<string> GetImageDataBase64([Parent(requires: nameof(Book.Id))] Book book,
        BookImageDataLoader loader, CancellationToken ct) =>
        loader.LoadAsync(book.Id, ct);

    public async Task<float> GetAverageRating([Parent(requires: nameof(Book.Id))] Book book,
        BookRatingDataLoader loader, CancellationToken ct) =>
        (await loader.LoadAsync(book.Id, ct)).Average;

    public async Task<bool> GetHasOpinion([Parent(requires: nameof(Book.Id))] Book book, BookSummaryDataLoader loader,
        [Service] IServiceProvider services, Guid? userId, CancellationToken ct) =>
        (await loader.LoadAsync(new BookSummaryKey(book.Id, userId ?? services.GetService<CurrentUser>()?.Id),
            ct)).HasOpinion;

    public async Task<int> GetBookOpinionsCount([Parent(requires: nameof(Book.Id))] Book book,
        BookRatingDataLoader loader, CancellationToken ct) =>
        (await loader.LoadAsync(book.Id, ct)).Count;
}
