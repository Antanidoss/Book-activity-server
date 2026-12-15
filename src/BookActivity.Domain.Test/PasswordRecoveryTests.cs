using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public sealed class PasswordRecoveryTests : BaseTest
{
    [Test]
    public async Task ResetRevokesOtherIssuedLinksAndPreservesExistingLockout()
    {
        await WithServicesAsync(async (services, _) =>
        {
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var sender = services.GetRequiredService<ISender>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            Assert.That((await users.AddPasswordAsync(user, "existing password")).Succeeded, Is.True);
            Assert.That((await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(15))).Succeeded,
                Is.True);

            var first = await sender.Send(new IssuePasswordResetLink(user.Email));
            var second = await sender.Send(new IssuePasswordResetLink(user.Email));
            Assert.That(first.HasValue && second.HasValue, Is.True);
            var reset = await sender.Send(new ResetReaderPassword(user.Id, first.Value.Token, "replacement password"));
            Assert.That(reset.IsValid, Is.True);
            Assert.That(await users.IsLockedOutAsync(user), Is.True);
            var reused = await sender.Send(new ResetReaderPassword(user.Id, second.Value.Token, "another password"));
            Assert.That(reused.Errors.Single().ErrorCode, Is.EqualTo(((int)ApiErrorCode.InvalidPasswordResetLink)
                .ToString()));
        });
    }
}
