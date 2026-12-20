using BookActivity.Shared.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal sealed class ProfileValidation : AbstractValidator<AppUserCommand>
{
    public ProfileValidation()
    {
        RuleFor(x => x.Nickname).Cascade(CascadeMode.Stop)
            .NotNull().WithErrorCode(((int)ApiErrorCode.InvalidNickname).ToString())
            .Matches(@"\A[A-Za-z0-9_]{3,40}\z").WithErrorCode(((int)ApiErrorCode.InvalidNickname).ToString());
        RuleFor(x => x.Name).MaximumLength(100);
        RuleFor(x => x.LastName).MaximumLength(100);
        RuleFor(x => x.AvatarImage)
            .Must(file => file == null || file.Length is > 0 and <= AppUserCommand.MaxAvatarBytes)
            .WithErrorCode(((int)ApiErrorCode.InvalidAvatar).ToString());
    }
}
