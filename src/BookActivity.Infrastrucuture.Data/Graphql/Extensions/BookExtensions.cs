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

    [BindMember(nameof(Book.ImageData))]
    public string GetImageDataBase64([Parent] Book book) =>
        book.ImageData == null ? null : Convert.ToBase64String(book.ImageData);

    public async Task<float> GetAverageRating([Parent(requires: nameof(Book.Id))] Book book,
        BookSummaryDataLoader loader,
        [Service] IServiceProvider services, CancellationToken ct) =>
        (await loader.LoadAsync(new BookSummaryKey(book.Id, services.GetService<CurrentUser>()?.Id), ct)).Rating;

    public async Task<bool> GetHasOpinion([Parent(requires: nameof(Book.Id))] Book book, BookSummaryDataLoader loader,
        [Service] IServiceProvider services, Guid? userId, CancellationToken ct) =>
        (await loader.LoadAsync(new BookSummaryKey(book.Id, userId ?? services.GetService<CurrentUser>()?.Id),
            ct)).HasOpinion;

    public async Task<int> GetBookOpinionsCount([Parent(requires: nameof(Book.Id))] Book book,
        BookSummaryDataLoader loader,
        [Service] IServiceProvider services, CancellationToken ct) =>
        (await loader.LoadAsync(new BookSummaryKey(book.Id, services.GetService<CurrentUser>()?.Id), ct)).Opinions;
}
