using BookActivity.Domain.Models;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record ReaderPickBook(Book Book, float? Grade = null, float? MyGrade = null);
