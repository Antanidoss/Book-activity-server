using BookActivity.Domain.Models;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Sorting;
using HotChocolate.Types;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class ActiveBookSort : SortInputType<ActiveBook>
{
    protected override void Configure(ISortInputTypeDescriptor<ActiveBook> descriptor)
    {
        descriptor.Ignore(book => book.BookNotes);
    }
}
