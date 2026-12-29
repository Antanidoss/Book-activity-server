using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Commands.Shelves;
using System.Linq;
using BookActivity.Domain.Interfaces;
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

            await using var transaction = await _efContext.Database.BeginTransactionAsync(cancellationToken);
            var userId = request.UserId;
            var bookId = activeBook.BookId;
            await _efContext.AcquireLockAsync($"reader-create:{userId}:{bookId}", cancellationToken);
            _efContext.ActiveBooks.Remove(activeBook);

            RemoveActiveBookEvent removeActiveBookEvent = new(activeBook.Id, request.UserId);
            activeBook.AddDomainEvent(removeActiveBookEvent);

            var result = await Commit(_efContext, cancellationToken);
            if (!result.IsValid)
                return result;

            if (await _efContext.BookShelves.AnyAsync(s => s.UserId == userId &&
                s.Items.Any(i => i.BookId == bookId), cancellationToken))
            {
                await LibraryPlans.PlanAsync(_efContext, userId, bookId, cancellationToken);
                await _efContext.SaveChangesAsync(cancellationToken);
            }

            await LibraryPlans.RemoveUnusedCoversAsync(_efContext, userId, bookId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
    }
}
