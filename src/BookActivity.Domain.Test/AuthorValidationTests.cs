using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AuthorCommands.AddAuthor;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class AuthorValidationTests : BaseTest
{
    [Test]
    public async Task RejectsInvalidNameWithoutWriting()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var command = new AddAuthorCommand { FirstName = "   ", Surname = "Surname" };
            var before = await db.Authors.CountAsync();
            var handler = services.GetRequiredService<IRequestHandler<AddAuthorCommand, ValidationResult>>();
            var result = await handler.Handle(command, default);
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors.Select(error => error.ErrorCode), Does.Contain("4004"));
            Assert.That(await db.Authors.CountAsync(), Is.EqualTo(before));
        });
    }

    [Test]
    public async Task AcceptsFiftyCharacterNames()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var command = new AddAuthorCommand { FirstName = new string('a', 50), Surname = new string('b', 50) };
            var handler = services.GetRequiredService<IRequestHandler<AddAuthorCommand, ValidationResult>>();
            var result = await handler.Handle(command, default);
            Assert.That(result.IsValid, Is.True);
            Assert.That(await db.Authors.AnyAsync(author => author.Id == command.Id), Is.True);
        });
    }
}
