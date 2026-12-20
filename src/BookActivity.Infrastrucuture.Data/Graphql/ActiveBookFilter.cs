using BookActivity.Domain.Models;
using HotChocolate.Data.Filters;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class ActiveBookFilter : FilterInputType<ActiveBook>
{
    protected override void Configure(IFilterInputTypeDescriptor<ActiveBook> descriptor)
    {
        descriptor.Ignore(book => book.BookNotes);
    }
}
