using BookActivity.Domain.Models;
using HotChocolate.Data.Filters;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class PublicUserFilter : FilterInputType<AppUser>
{
    protected override void Configure(IFilterInputTypeDescriptor<AppUser> descriptor)
    {
        descriptor.BindFieldsExplicitly();
        descriptor.Field(u => u.Id);
        descriptor.Field(u => u.UserName);
    }
}
