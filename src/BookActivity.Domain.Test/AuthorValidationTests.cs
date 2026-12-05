using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AuthorCommands.AddAuthor;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class AuthorValidationTests : BaseTest
{
    [TestCase(null, "Surname")]
    [TestCase("   ", "Surname")]
    [TestCase("First", null)]
    [TestCase("First", "   ")]
    [TestCase("longFirst", "Surname")]
    [TestCase("First", "longSurname")]
    [TestCase("nulFirst", "Surname")]
    [TestCase("First", "nulSurname")]
    public async Task RejectsInvalidNamesWithoutWriting(string first, string surname)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var command = new AddAuthorCommand
            {
                FirstName = first == "longFirst" ? new string('a', 51) : first == "nulFirst" ? "a\0b" : first,
                Surname = surname == "longSurname" ? new string('b', 51) : surname == "nulSurname" ? "a\0b" : surname
            };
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
