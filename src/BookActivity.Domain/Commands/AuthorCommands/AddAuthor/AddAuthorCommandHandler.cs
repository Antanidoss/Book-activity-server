using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AuthorCommands.AddAuthor
{
    internal sealed class AddAuthorCommandHandler : CommandHandler,
        IRequestHandler<AddAuthorCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;

        public AddAuthorCommandHandler(IDbContext efContext)
        {
            _efContext = efContext;
        }

        public async Task<ValidationResult> Handle(AddAuthorCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            if (string.IsNullOrWhiteSpace(request.FirstName) || request.FirstName.Length > 50 || request.FirstName.Contains('\0') ||
                string.IsNullOrWhiteSpace(request.Surname) || request.Surname.Length > 50 || request.Surname.Contains('\0'))
            {
                ValidationResult.Errors.Add(new ValidationFailure(nameof(request.FirstName), "Author first name and surname must be non-empty and at most 50 characters.")
                {
                    ErrorCode = AddAuthorCommand.InvalidNameErrorCode.ToString()
                });
                return ValidationResult;
            }

            Author newAuthor = new(request.FirstName, request.Surname);

            await _efContext.Authors.AddAsync(newAuthor, cancellationToken);

            request.Id = newAuthor.Id;

            return await Commit(_efContext);
        }
    }
}
