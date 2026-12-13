using AutoMapper;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands.UpdateAppUser;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class ProfileEditingTests : BaseTest
{
    [Test]
    public async Task UpdatingAvatarAndThenTextPreservesAvatar()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var bytes = new byte[] { 1, 2, 3 };
            var dto = new UpdateUserDto
            {
                UserId = _currentUser.Id,
                Nickname = "reader",
                Name = "Reader",
                LastName = "Smith",
                Description = "Bio",
                AvatarImage = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "avatarImage", "avatar.png")
                {
                    Headers = new HeaderDictionary(),
                    ContentType = "image/png"
                }
            };
            var mapper = services.GetRequiredService<IMapper>();
            var handler = services.GetRequiredService<IRequestHandler<UpdateAppUserCommand, ValidationResult>>();
            Assert.That(dto.Validate(), Is.Empty);
            Assert.That((await handler.Handle(mapper.Map<UpdateAppUserCommand>(dto), default)).IsValid, Is.True);
            dto.AvatarImage = null;
            dto.Description = "";
            Assert.That((await handler.Handle(mapper.Map<UpdateAppUserCommand>(dto), default)).IsValid, Is.True);
            var user = db.Users.Single(u => u.Id == _currentUser.Id);
            Assert.That(user.AvatarImage, Is.EqualTo(bytes));
            Assert.That(user.Description, Is.Empty);
            Assert.That(user.UserName, Is.EqualTo("reader"));
            Assert.That(user.FirstName, Is.EqualTo("Reader"));
            Assert.That(user.LastName, Is.EqualTo("Smith"));
        });
    }

    [Test]
    public void RejectsNonImagesAndOversizedFiles()
    {
        var file = new FormFile(new MemoryStream(new byte[1]), 0, 1, "avatarImage", "file") { Headers = new HeaderDictionary(), ContentType = "text/plain" };
        Assert.That(new UpdateUserDto { AvatarImage = file }.Validate(), Is.Not.Empty);
        file = new FormFile(Stream.Null, 0, 5 * 1024 * 1024 + 1, "avatarImage", "file") { Headers = new HeaderDictionary(), ContentType = "image/png" };
        Assert.That(new UpdateUserDto { AvatarImage = file }.Validate(), Is.Not.Empty);
    }
}
