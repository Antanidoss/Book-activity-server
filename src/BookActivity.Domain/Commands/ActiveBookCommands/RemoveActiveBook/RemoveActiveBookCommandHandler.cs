using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook
{
    internal sealed class RemoveActiveBookCommandHandler : CommandHandler,
        IRequestHandler<RemoveActiveBookCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;

        public RemoveActiveBookCommandHandler(IDbContext efContext)
        {
            _efContext = efContext;
        }

        public async Task<ValidationResult> Handle(RemoveActiveBookCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            var activeBook = await _efContext.ActiveBooks.FirstOrDefaultAsync(
                b => b.Id == request.Id && b.UserId == request.UserId, cancellationToken);
            if (activeBook == null)
            {
                AddError("Active book not found or access denied.");
                return ValidationResult;
            }

            _efContext.ActiveBooks.Remove(activeBook);

            RemoveActiveBookEvent removeActiveBookEvent = new(activeBook.Id, request.UserId);
            _efContext.OutboxMessages.Add(OutboxMessage.Create(removeActiveBookEvent));

            return await Commit(_efContext, cancellationToken);
        }
    }
}
