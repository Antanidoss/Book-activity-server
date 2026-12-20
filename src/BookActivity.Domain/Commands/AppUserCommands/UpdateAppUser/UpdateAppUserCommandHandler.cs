using BookActivity.Domain.Extensions;
using BookActivity.Domain.Models;
using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands.UpdateAppUser
{
    internal sealed class UpdateAppUserCommandHandler : CommandHandler,
        IRequestHandler<UpdateAppUserCommand, ValidationResult>
    {
        private readonly UserManager<AppUser> _userManager;

        private readonly IDbContext _db;

        public UpdateAppUserCommandHandler(UserManager<AppUser> userManager, IDbContext db)
        {
            _userManager = userManager;
            _db = db;
        }

        public async Task<ValidationResult> Handle(UpdateAppUserCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            if (!AvatarThumbnail.TryRead(request.AvatarImage, out var avatar))
            {
                return AvatarThumbnail.InvalidImage();
            }

            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            await _db.AcquireLockAsync($"nickname:{_userManager.NormalizeName(request.Nickname)}", cancellationToken);

            var user = await _userManager.Users.FirstAsync(u => u.Id == request.AppUserId);

            user.UserName = request.Nickname;
            user.FirstName = request.Name?.Trim();
            user.LastName = request.LastName?.Trim();
            user.Description = request.Description;
            if (avatar != null)
            {
                user.AvatarImage = avatar;
            }

            var updateUserResult = await _userManager.UpdateAsync(user);

            if (updateUserResult.Succeeded)
                await transaction.CommitAsync(cancellationToken);

            return updateUserResult.ToValidationResult();
        }
    }
}
