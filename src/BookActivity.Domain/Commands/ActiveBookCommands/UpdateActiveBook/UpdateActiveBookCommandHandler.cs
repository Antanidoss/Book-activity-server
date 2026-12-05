using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.ActiveBookSpecs;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.ActiveBookCommands.UpdateActiveBook
{
    internal sealed class UpdateActiveBookCommandHandler : CommandHandler,
        IRequestHandler<UpdateActiveBookCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;

        public UpdateActiveBookCommandHandler(IDbContext efContext)
        {
            _efContext = efContext;
        }

        public async Task<ValidationResult> Handle(UpdateActiveBookCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            ActiveBookByIdSpec specification = new(request.Id);
            var activeBook = await _efContext.ActiveBooks.FirstOrDefaultAsync(specification, cancellationToken);

            if (activeBook is null)
            {
                AddError(ValidationErrorConstants.GetEnitityNotFoundMessage(nameof(ActiveBook)));

                return ValidationResult;
            }

            if (activeBook.UserId != request.UserId || request.NumberPagesRead < activeBook.NumberPagesRead ||
                !activeBook.TotalNumberPages.HasValue || request.NumberPagesRead > activeBook.TotalNumberPages.Value)
            {
                AddError("Invalid reading progress or access denied.");
                return ValidationResult;
            }

            if (request.NumberPagesRead == activeBook.NumberPagesRead)
                return ValidationResult;

            var prevNumberPagesRead = activeBook.NumberPagesRead;
            activeBook.NumberPagesRead = request.NumberPagesRead;

            UpdateActiveBookEvent updateActiveBookEvent = new(
                activeBook.Id, activeBook.NumberPagesRead, prevNumberPagesRead, request.UserId, activeBook.BookId);
            _efContext.ReadingEvents.Add(new ReadingEvent(updateActiveBookEvent));
            activeBook.AddDomainEvent(updateActiveBookEvent);

            return await Commit(_efContext, cancellationToken);
        }
    }
}
