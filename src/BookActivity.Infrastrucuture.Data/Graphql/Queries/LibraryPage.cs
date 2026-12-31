using BookActivity.Domain.Cache;
using System.Linq;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record LibraryPage(int TotalCount, LibraryPageItem[] Items) : ICachedImages
{
    int ICachedImages.ImageBytes => Items.Sum(item => item.Book.CoverPreview?.Length ?? 0) * sizeof(char);
}
