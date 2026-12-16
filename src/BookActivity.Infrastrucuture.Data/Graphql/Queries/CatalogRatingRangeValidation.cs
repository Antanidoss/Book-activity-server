using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed class CatalogRatingRangeValidation : AbstractValidator<CatalogRatingRangeInput>
{
    public CatalogRatingRangeValidation()
    {
        RuleFor(range => range.From).InclusiveBetween(BookOpinion.GradeMin, BookOpinion.GradeMax);
        RuleFor(range => range.To)
            .InclusiveBetween(BookOpinion.GradeMin, BookOpinion.GradeMax)
            .GreaterThanOrEqualTo(range => range.From);
    }
}
