using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record SetWantedBook(Guid UserId, Guid BookId, bool Wanted) : IRequest<bool>;

internal sealed class SetWantedBookHandler(IDbContext db) : IRequestHandler<SetWantedBook, bool>
{
    public async Task<bool> Handle(SetWantedBook request, CancellationToken cancellationToken)
    {
        if (request.UserId == Guid.Empty || request.BookId == Guid.Empty)
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"wanted-book:{request.UserId}:{request.BookId}", cancellationToken);
        var user = await db.Users.Include(u => u.WantedBooks.Where(b => b.Id == request.BookId)).FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);
        var book = await db.Books.FirstOrDefaultAsync(b => b.Id == request.BookId, cancellationToken);
        if (user == null || book == null)
            return false;

        var existing = user.WantedBooks.FirstOrDefault(b => b.Id == request.BookId);
        if (request.Wanted && existing == null)
            user.WantedBooks.Add(book);
        else if (!request.Wanted && existing != null)
            user.WantedBooks.Remove(existing);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
