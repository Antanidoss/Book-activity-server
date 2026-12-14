using BookActivity.Domain.Achievements;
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

            var inputValidation = new AddBookNoteCommandValidation().Validate(request);
            if (!inputValidation.IsValid)
                return inputValidation;

            if (request.QuoteFileVersion.HasValue && !await _efContext.ReaderFiles.AnyAsync(
                f => f.ActiveBookId == request.ActiveBookId
                    && f.Version == request.QuoteFileVersion, cancellationToken))
            {
                ValidationResult.Errors.Add(new ValidationFailure(nameof(request.QuoteFileVersion), "Invalid quote location or file version.")
                {
                    ErrorCode = AddBookNoteCommand.InvalidLocationErrorCode.ToString()
                });
                return ValidationResult;
            }

            BookNote newBookNote = new(request.Note, request.ActiveBookId)
            {
                IsQuote = request.IsQuote,
                QuoteFileVersion = request.QuoteFileVersion,
                QuoteLocation = request.QuoteLocation
            };

            await _efContext.BookNotes.AddAsync(newBookNote);

            if (request.IsQuote)
                return await Commit(_efContext, () => AchievementAwards.SaveActivityAsync(
                    _efContext, _currentUser.Id, AchievementCatalog.Quotes, cancellationToken));

            return await Commit(_efContext, cancellationToken);
        }
    }
}
