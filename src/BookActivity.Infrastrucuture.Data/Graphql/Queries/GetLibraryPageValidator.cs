using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed class GetLibraryPageValidator : AbstractValidator<GetLibraryPage>
{
    public GetLibraryPageValidator()
    {
        RuleFor(r => r.Skip).GreaterThanOrEqualTo(0);
        RuleFor(r => r.Take).InclusiveBetween(1, 100);
        RuleFor(r => r.Title).MaximumLength(Book.MaxTitleLength).Must(title => title?.Contains('\0') != true);
    }
}
