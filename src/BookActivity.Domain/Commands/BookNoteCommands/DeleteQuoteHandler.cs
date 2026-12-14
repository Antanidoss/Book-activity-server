using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookNoteCommands;

internal sealed class DeleteQuoteHandler(IDbContext db) : IRequestHandler<DeleteQuote, ValidationResult>
{
    public async Task<ValidationResult> Handle(DeleteQuote request, CancellationToken cancellationToken)
    {
        var deleted = await db.BookNotes.Where(n => n.Id == request.QuoteId && n.IsQuote &&
                n.ActiveBook.UserId == request.UserId && request.UserId != Guid.Empty)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
        {
            return new(new[] { new ValidationFailure("", "Quote not found.") });
        }

        return new();
    }
}
