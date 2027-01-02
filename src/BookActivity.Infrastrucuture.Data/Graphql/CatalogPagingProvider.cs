using BookActivity.Domain.Cache;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using HotChocolate;
using HotChocolate.Internal;
using HotChocolate.Language;
using HotChocolate.Resolvers;
using HotChocolate.Types.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql;

internal sealed class CatalogPagingProvider : QueryableOffsetPagingProvider
{
    protected override OffsetPagingHandler CreateHandler(IExtendedType type, PagingOptions options) =>
        (type.ElementType ?? type).Type == typeof(Book)
            ? new Handler<Book>(options, CatalogPart.BookCount)
            : new Handler<AppUser>(options, CatalogPart.ReaderCount);

    private sealed class Handler<T>(PagingOptions options, CatalogPart part) : QueryableOffsetPagingHandler<T>(options)
    {
        protected override async ValueTask<CollectionSegment> SliceAsync(IResolverContext context, object source,
            OffsetPagingArguments arguments)
        {
            var selection = context.Select();
            if (source is not IQueryable<T> query || !selection.IsSelected("totalCount"))
            {
                return await base.SliceAsync(context, source, arguments);
            }

            var filters = context.Selection.Field.Arguments
                .Where(a => a.Name is not ("skip" or "take" or "order" or "sort"))
                .Select(a => new ArgumentNode(a.Name, context.ArgumentLiteral<IValueNode>(a.Name)));
            var key = string.Join("\n", filters);
            if (key.Length > 2048 ||
                part == CatalogPart.BookCount && !IsCatalogFilter(context.ArgumentLiteral<IValueNode>("where")))
            {
                return await base.SliceAsync(context, source, arguments);
            }

            var viewer = part == CatalogPart.ReaderCount && context.ArgumentValue<bool>("onlyUnfollowed")
                ? context.Services.GetService<CurrentUser>()?.Id : null;
            var cache = context.Service<CatalogCache>();
            var ct = context.RequestAborted;
            var count = await cache.GetForUserAsync(part, Guid.Empty, (viewer, key), TimeSpan.FromSeconds(30),
                () => query.CountAsync(ct), ct);
            if (!selection.IsSelected("items", "pageInfo"))
            {
                return new CollectionSegment<T>([], new CollectionSegmentInfo(false, false), count);
            }

            return await query.ApplyOffsetPaginationAsync(context, DefaultPageSize, count, false, ct);
        }

        // Other navigations can depend on changes outside the catalog.
        private static bool IsCatalogFilter(IValueNode value) => value switch
        {
            ListValueNode list => list.Items.All(IsCatalogFilter),
            ObjectValueNode obj => obj.Fields.All(f => (f.Name.Value is
                "and" or "or" or "id" or "title" or "bookAuthors" or "bookCategories" or "some" or "author" or
                "category" or "publicEditionId" or "eq" or "neq" or "in" or "contains") && IsCatalogFilter(f.Value)),
            _ => true
        };
    }
}
