using BookActivity.Domain.Models;
using HotChocolate.Types;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Sorting;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class BookNoteFilter : FilterInputType<BookNote>
{
    protected override void Configure(IFilterInputTypeDescriptor<BookNote> descriptor)
    {
        descriptor.Ignore(n => n.QuoteLocation);
        descriptor.Ignore(n => n.QuoteFileVersion);
    }
}
