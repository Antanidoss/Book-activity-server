namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record ProfileShelfLayout(ProfileShelf[] Shelves, string[] Order);
