using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using BookActivity.Shared.Models;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookNoteCommands.AddBookNote
{
    internal sealed class AddBookNoteCommandHandler : CommandHandler,
         IRequestHandler<AddBookNoteCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;
        private readonly CurrentUser _currentUser;

        public AddBookNoteCommandHandler(IDbContext efContext, CurrentUser currentUser = null)
        {
            _efContext = efContext;
            _currentUser = currentUser;
        }

        public async Task<ValidationResult> Handle(AddBookNoteCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            if (_currentUser == null || !await _efContext.ActiveBooks.AnyAsync(
                b => b.Id == request.ActiveBookId && b.UserId == _currentUser.Id, cancellationToken))
            {
                AddError("Active book not found or access denied.");
                return ValidationResult;
            }

            if (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 3000 || request.Note.Contains('\0'))
            {
                ValidationResult.Errors.Add(new ValidationFailure(nameof(request.Note), "Note text must contain 1 to 3000 characters.")
                {
                    ErrorCode = AddBookNoteCommand.InvalidTextErrorCode.ToString()
                });
                return ValidationResult;
            }

            if (request.QuoteLocation?.Contains('\0') == true)
            {
                ValidationResult.Errors.Add(new ValidationFailure(nameof(request.QuoteLocation), "Invalid note position.")
                {
                    ErrorCode = AddBookNoteCommand.InvalidLocationErrorCode.ToString()
                });
                return ValidationResult;
            }

            if ((request.QuoteFileVersion.HasValue || request.QuoteLocation != null) &&
                (!request.IsQuote || !request.QuoteFileVersion.HasValue || string.IsNullOrWhiteSpace(request.QuoteLocation) ||
                 request.QuoteLocation.Length > 2048 || !await _efContext.ReaderFiles.AnyAsync(
                     f => f.ActiveBookId == request.ActiveBookId && f.Version == request.QuoteFileVersion, cancellationToken)))
            {
                AddError("Invalid quote location or file version.");
                return ValidationResult;
            }

            BookNote newBookNote = new(request.Note, request.ActiveBookId)
            {
                IsQuote = request.IsQuote,
                QuoteFileVersion = request.QuoteFileVersion,
                QuoteLocation = request.QuoteLocation
            };

            await _efContext.BookNotes.AddAsync(newBookNote);

            return await Commit(_efContext);
        }
    }
}
