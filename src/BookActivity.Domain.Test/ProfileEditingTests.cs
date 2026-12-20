using AutoMapper;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands.UpdateAppUser;
using BookActivity.Shared.Models;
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
            var bytes = await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "PostImages", "grayscale.jpg"));
            var dto = new UpdateUserDto
            {
                UserId = _currentUser.Id,
                Nickname = "reader",
                Name = "Reader",
                LastName = "Smith",
                Description = "Bio",
                AvatarImage = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "avatarImage", "avatar.jpg")
                {
                    Headers = new HeaderDictionary(),
                    ContentType = "image/jpeg"
                }
            };
            var mapper = services.GetRequiredService<IMapper>();
            var sender = services.GetRequiredService<ISender>();
            Assert.That(dto.Validate(), Is.Empty);
            Assert.That((await sender.Send(mapper.Map<UpdateAppUserCommand>(dto), default)).IsValid, Is.True);
            var avatar = db.Users.Single(u => u.Id == _currentUser.Id).AvatarImage;
            var png = StbImageNext.Decoders.PngDecoder.Decode(new MemoryStream(avatar));
            Assert.That((png.Width, png.Height), Is.EqualTo((256, 256)));

            dto.AvatarImage = new FormFile(new MemoryStream(avatar), 0, avatar.Length, "avatarImage", "avatar.png")
            {
                Headers = new HeaderDictionary(),
                ContentType = "image/png"
            };
            Assert.That((await sender.Send(mapper.Map<UpdateAppUserCommand>(dto))).IsValid, Is.True);
            dto.AvatarImage = null;
            dto.Description = "";
            Assert.That((await sender.Send(mapper.Map<UpdateAppUserCommand>(dto), default)).IsValid, Is.True);
            var user = db.Users.Single(u => u.Id == _currentUser.Id);
            Assert.That(user.AvatarImage, Is.EqualTo(avatar));
            Assert.That(user.Description, Is.Empty);
            Assert.That(user.UserName, Is.EqualTo("reader"));
            Assert.That(user.FirstName, Is.EqualTo("Reader"));
            Assert.That(user.LastName, Is.EqualTo("Smith"));
        });
    }

    [Test]
    public async Task RejectsNonImagesAndOversizedFilesWithoutChangingProfile()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var original = db.Users.Single(u => u.Id == _currentUser.Id);
            var originalName = original.UserName;
            var large = await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "PostImages", "6000x4200.png"));
            await Reject(Stream.Null, 0, "image/png");
            await Reject(Stream.Null, 5 * 1024 * 1024 + 1, "image/png");
            await Reject(Stream.Null, 100, "text/plain");
            await Reject(new MemoryStream(new byte[50]), 50, "image/png");
            await Reject(new MemoryStream(large), large.Length, "image/png");
            Assert.That(original.UserName, Is.EqualTo(originalName));

            async Task Reject(Stream stream, long length, string type)
            {
                var result = await sender.Send(new UpdateAppUserCommand
                {
                    AppUserId = _currentUser.Id,
                    Nickname = "changed",
                    AvatarImage = new FormFile(stream, 0, length, "avatarImage", "avatar.png")
                    {
                        Headers = new HeaderDictionary(),
                        ContentType = type
                    }
                });
                Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo(((int)ApiErrorCode.InvalidAvatar).ToString()));
            }
        });
    }
}
