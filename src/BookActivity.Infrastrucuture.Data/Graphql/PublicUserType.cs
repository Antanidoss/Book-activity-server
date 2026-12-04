using BookActivity.Domain.Models;
using HotChocolate.Types;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Sorting;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class PublicUserType : ObjectType<AppUser>
{
    protected override void Configure(IObjectTypeDescriptor<AppUser> descriptor)
    {
        descriptor.BindFieldsExplicitly();
        descriptor.Field(u => u.Id);
        descriptor.Field(u => u.UserName);
        descriptor.Field(u => u.Description);
        descriptor.Field(u => u.FavoriteCategories);
        descriptor.Field(u => u.ActiveBooks);
    }
}

public sealed class PublicUserFilter : FilterInputType<AppUser>
{
    protected override void Configure(IFilterInputTypeDescriptor<AppUser> descriptor)
    {
        descriptor.BindFieldsExplicitly();
        descriptor.Field(u => u.Id);
        descriptor.Field(u => u.UserName);
    }
}

public sealed class PublicUserSort : SortInputType<AppUser>
{
    protected override void Configure(ISortInputTypeDescriptor<AppUser> descriptor)
    {
        descriptor.BindFieldsExplicitly();
        descriptor.Field(u => u.Id);
        descriptor.Field(u => u.UserName);
    }
}
