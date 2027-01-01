using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using BookActivity.Domain.Commands.AppUserCommands.AddAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UpdateAppUser;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using HotChocolate;
using HotChocolate.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class NicknameTests : BaseTest
{
    private readonly TestAccountMail _mail = new();

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IAccountMail>(_mail);

    [Test]
    public async Task RegistrationAndUpdateEnforceNicknameButAllowRepeatedAndEmptyNames()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var mediator = services.GetRequiredService<ISender>();
            async Task<FluentValidation.Results.ValidationResult> Register(string nick, string email, string name)
            {
                await mediator.Send(new RequestEmailCode(email));
                return await mediator.Send(new AddAppUserCommand
                {
                    Nickname = nick,
                    Email = email,
                    Name = name,
                    Password = "LongPassword123!",
                    VerificationCode = _mail.Codes[email]
                });
            }

            Assert.That((await Register("reader_one", "one@example.com", "Alex")).IsValid, Is.True);
            Assert.That((await Register("reader_two", "two@example.com", "Alex")).IsValid, Is.True);
            Assert.That((await Register("READER_ONE", "three@example.com", null)).Errors.Single().ErrorCode, Is.EqualTo("1005"));
            Assert.That((await Register("", "four@example.com", null)).Errors.Single().ErrorCode, Is.EqualTo("1006"));
            var second = await db.Users.SingleAsync(u => u.Email == "two@example.com");
            var conflict = await mediator.Send(new UpdateAppUserCommand { AppUserId = second.Id, Nickname = "READER_ONE" });
            Assert.That(conflict.Errors.Single().ErrorCode, Is.EqualTo("1005"));
            var changed = await mediator.Send(new UpdateAppUserCommand { AppUserId = second.Id, Nickname = "new_nick", LastName = "Smith" });
            Assert.That(changed.IsValid, Is.True);
            db.ClearChangeTracker();
            var saved = await db.Users.SingleAsync(u => u.Id == second.Id);
            Assert.That(saved.FirstName, Is.Null.Or.Empty);
            Assert.That(saved.LastName, Is.EqualTo("Smith"));

            async Task<FluentValidation.Results.ValidationResult> RegisterConcurrently(string email)
            {
                using var scope = services.CreateScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                await sender.Send(new RequestEmailCode(email));
                return await sender.Send(new AddAppUserCommand
                {
                    VerificationCode = _mail.Codes[email],
                    Nickname = "race_nickname",
                    Email = email,
                    Password = "LongPassword123!"
                });
            }

            var concurrent = await Task.WhenAll(RegisterConcurrently("race1@example.com"), RegisterConcurrently("race2@example.com"));
            Assert.That(concurrent.Count(result => result.IsValid), Is.EqualTo(1));
            Assert.That(concurrent.Single(result => !result.IsValid).Errors.Single().ErrorCode, Is.EqualTo("1005"));

            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var search in new[] { "NEW_NICK", "@new_nick", "smith" })
            {
                var response = await executor.ExecuteAsync($"{{ users(name: \"{search}\") {{ totalCount items {{ userName firstName lastName }} }} }}");
                using var json = JsonDocument.Parse(response.ToJson());
                Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
                Assert.That(json.RootElement.GetProperty("data").GetProperty("users").GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            }
        });
    }

    [Test]
    [Category("FreshDatabase")]
    public async Task MigrationPreservesOldNamesAndGeneratesUniqueNicknames()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var second = new AppUser("AnotherName", "another@example.com");
            Assert.That((await users.CreateAsync(second)).Succeeded, Is.True);
            await db.Database.MigrateAsync("20261212190306_TrackManualOpenLibraryImport");
            await db.Database.ExecuteSqlRawAsync("UPDATE users SET \"UserName\" = 'OldName', \"NormalizedUserName\" = 'OLDNAME' WHERE \"Id\" = {0}", _currentUser.Id);
            await db.Database.MigrateAsync();
            db.ChangeTracker.Clear();
            var user = await db.Users.SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.FirstName, Is.EqualTo("OldName"));
            Assert.That(user.UserName, Is.EqualTo($"user_{user.Id:N}"));
            Assert.That(user.NormalizedUserName, Is.EqualTo(user.UserName.ToUpperInvariant()));
            var other = await db.Users.SingleAsync(u => u.Id == second.Id);
            Assert.That(other.FirstName, Is.EqualTo("AnotherName"));
            Assert.That(other.UserName, Is.EqualTo($"user_{other.Id:N}"));
            Assert.That(other.UserName, Is.Not.EqualTo(user.UserName));
        });
    }
}
