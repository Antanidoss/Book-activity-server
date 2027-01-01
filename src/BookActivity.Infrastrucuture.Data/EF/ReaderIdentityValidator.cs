using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Identity;
using System.Linq;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.EF;

internal sealed class ReaderIdentityValidator(IdentityErrorDescriber errors) : UserValidator<AppUser>(errors)
{
    public override async Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user)
    {
        var result = await base.ValidateAsync(manager, user);
        // Telegram supplies no email. Keep Identity's checks for all supplied addresses and passwords.
        if (result.Succeeded || user.Email != null || user.EmailConfirmed || user.PasswordHash != null || user.IsDemo)
        {
            return result;
        }

        var missingEmail = Describer.InvalidEmail(string.Empty).Code;
        return result.Errors.All(error => error.Code == missingEmail) ? IdentityResult.Success : result;
    }
}
