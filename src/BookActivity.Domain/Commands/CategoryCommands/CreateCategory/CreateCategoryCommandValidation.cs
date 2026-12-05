using FluentValidation;

namespace BookActivity.Domain.Commands.CategoryCommands.CreateCategory;

public sealed class CreateCategoryCommandValidation : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidation()
    {
        RuleFor(command => command.Title).Must(title =>
        {
            var trimmed = title?.Trim();
            return !string.IsNullOrEmpty(trimmed) && trimmed.Length <= 100 && !trimmed.Contains('\0');
        });
    }
}
