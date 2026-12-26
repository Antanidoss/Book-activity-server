using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record FindCatalogTags(string Title, int Take) : IRequest<string[]>;
