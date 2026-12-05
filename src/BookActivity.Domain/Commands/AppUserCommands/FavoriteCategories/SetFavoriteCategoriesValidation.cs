using System.Linq;
using FluentValidation;

namespace BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;

public sealed class SetFavoriteCategoriesValidation : AbstractValidator<SetFavoriteCategories>
{
    public SetFavoriteCategoriesValidation()
    {
        RuleFor(command => command.CategoryIds)
            .Must(ids => ids != null && ids.Length <= 3 && ids.Distinct().Count() == ids.Length);
    }
}
