using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using BookActivity.Shared.Models;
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

        private readonly EmailCodes _codes;

        public AddAppUserCommandHandler(UserManager<AppUser> userManager, IDbContext db, EmailCodes codes)
        {
            _userManager = userManager;
            _db = db;
            _codes = codes;
        }

        public async Task<ValidationResult> Handle(AddAppUserCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
            {
                return request.ValidationResult;
            }

            var validation = ProfileValidation.Validate(request);
            if (!validation.IsValid)
            {
                return validation;
            }

            request.Email = request.Email?.Trim();
            if (!RequestEmailCodeValidator.ValidAddress(request.Email))
            {
                return EmailCodes.Reject(ApiErrorCode.InvalidRecoveryEmail);
            }

            var address = _userManager.NormalizeEmail(request.Email);
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            await _db.AcquireLockAsync($"signup:{address}", cancellationToken);
            await _db.AcquireLockAsync($"nickname:{_userManager.NormalizeName(request.Nickname)}", cancellationToken);
            if (await _userManager.FindByEmailAsync(request.Email) != null)
            {
                return EmailCodes.Reject(ApiErrorCode.DuplicateAccount);
            }

            if (!await _codes.ConsumeAsync(EmailCodes.Registration(address), address,
                request.VerificationCode, cancellationToken))
            {
                await transaction.CommitAsync(cancellationToken);
                return EmailCodes.Reject(ApiErrorCode.InvalidEmailCode);
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length > 1024)
            {
                return EmailCodes.Reject(ApiErrorCode.InvalidNewPassword);
            }

            var createUserResult = await _userManager.CreateAsync(
                new AppUser(request.Nickname, request.AvatarImage, request.Email)
                {
                    EmailConfirmed = true,
                    FirstName = request.Name?.Trim(),
                    LastName = request.LastName?.Trim()
                }, request.Password);

            if (createUserResult.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return createUserResult.ToValidationResult();
        }
    }
}
