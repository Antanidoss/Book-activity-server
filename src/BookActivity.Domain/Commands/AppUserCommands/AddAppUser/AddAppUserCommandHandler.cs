using BookActivity.Domain.Extensions;
using BookActivity.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Identity;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands.AddAppUser
{
    internal sealed class AddAppUserCommandHandler : CommandHandler,
        IRequestHandler<AddAppUserCommand, ValidationResult>
    {
        private readonly UserManager<AppUser> _userManager;

        private readonly IDbContext _db;

        public AddAppUserCommandHandler(UserManager<AppUser> userManager, IDbContext db)
        {
            _userManager = userManager;
            _db = db;
        }

        public async Task<ValidationResult> Handle(AddAppUserCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            var validation = ProfileValidation.Validate(request);
            if (!validation.IsValid)
                return validation;

            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            await _db.AcquireLockAsync($"signup:{_userManager.NormalizeEmail(request.Email)}", cancellationToken);
            await _db.AcquireLockAsync($"nickname:{_userManager.NormalizeName(request.Nickname)}", cancellationToken);
            var createUserResult = await _userManager.CreateAsync(
                new AppUser(request.Nickname, request.AvatarImage, request.Email)
                {
                    FirstName = request.Name?.Trim(),
                    LastName = request.LastName?.Trim()
                }, request.Password);

            if (createUserResult.Succeeded)
                await transaction.CommitAsync(cancellationToken);

            return createUserResult.ToValidationResult();
        }
    }
}
