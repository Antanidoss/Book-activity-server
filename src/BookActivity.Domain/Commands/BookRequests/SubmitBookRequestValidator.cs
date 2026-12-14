using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.BookRequests;

internal sealed class SubmitBookRequestValidator : AbstractValidator<SubmitBookRequest>
{
    public SubmitBookRequestValidator()
    {
        RuleFor(r => r).Must(r => !string.IsNullOrWhiteSpace(r.Title) || !string.IsNullOrWhiteSpace(r.Author)
            || !string.IsNullOrWhiteSpace(r.Isbn));
        RuleFor(r => r.Title).MaximumLength(Book.MaxTitleLength).Must(IsValidText);
        RuleFor(r => r.Author).MaximumLength(BookRequest.MaxAuthorLength).Must(IsValidText);
        RuleFor(r => r.Isbn).MaximumLength(17).Must(IsbnValidation.IsValid);
    }

    private static bool IsValidText(string value) => value == null || !value.Contains('\0');
}
