using BookActivity.Domain.Models;
using HotChocolate.Types;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Sorting;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class PublicUserSort : SortInputType<AppUser>
{
    protected override void Configure(ISortInputTypeDescriptor<AppUser> descriptor)
    {
        descriptor.BindFieldsExplicitly();
        descriptor.Field(u => u.Id);
        descriptor.Field(u => u.UserName);
    }
}
