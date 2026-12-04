using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;

namespace BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook
{
    internal sealed class AddActiveBookCommandHandler : CommandHandler,
        IRequestHandler<AddActiveBookCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;

        public AddActiveBookCommandHandler(IDbContext efContext)
        {
            _efContext = efContext;
        }

        public async Task<ValidationResult> Handle(AddActiveBookCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            ActiveBook activeBook = new(request.TotalNumberPages, request.NumberPagesRead, request.BookId, request.UserId);

            if (request.Completed)
                activeBook.ReadingFraction = 1;

            await _efContext.ActiveBooks.AddAsync(activeBook, cancellationToken);

            request.Id = activeBook.Id;

            AddActiveBookEvent addActiveBookEvent = new(
                activeBook.Id,
                activeBook.TotalNumberPages,
                activeBook.NumberPagesRead,
                activeBook.BookId,
                activeBook.UserId);

            activeBook.AddDomainEvent(addActiveBookEvent);
            _efContext.OutboxMessages.Add(OutboxMessage.Create(addActiveBookEvent));

            return await Commit(_efContext, cancellationToken);
        }
    }
}