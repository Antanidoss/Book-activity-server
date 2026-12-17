using System.Linq;
using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.Shelves;

internal sealed class CreateShelfValidator : AbstractValidator<CreateShelf>
{
    public CreateShelfValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(BookShelf.MaxNameLength)
            .Must(name => name != null && !name.Any(char.IsControl));
    }
}
