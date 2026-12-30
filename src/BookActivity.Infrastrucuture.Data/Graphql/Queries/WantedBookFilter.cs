using BookActivity.Domain.Models;
using HotChocolate.Data.Filters;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed class WantedBookFilter : FilterInputType<Book>
{
    protected override void Configure(IFilterInputTypeDescriptor<Book> descriptor)
    {
        descriptor.Name("WantedBookFilterInput");
        descriptor.BindFieldsExplicitly();
        descriptor.Field(book => book.Title);
    }
}
