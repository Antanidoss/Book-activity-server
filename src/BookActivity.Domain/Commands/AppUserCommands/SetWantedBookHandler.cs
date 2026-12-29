using BookActivity.Domain.Achievements;
using BookActivity.Domain.Commands.Shelves;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal sealed class SetWantedBookHandler(IDbContext db) : IRequestHandler<SetWantedBook, bool>
{
    public async Task<bool> Handle(SetWantedBook request, CancellationToken cancellationToken)
    {
        if (!new SetWantedBookValidation().Validate(request).IsValid)
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"reader-create:{request.UserId}:{request.BookId}", cancellationToken);
        if (!await db.Books.AnyAsync(b => b.Id == request.BookId, cancellationToken))
            return false;

        if (request.Wanted)
        {
            var user = await db.Users.Include(u => u.WantedBooks.Where(b => b.Id == request.BookId))
                .FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);
            if (user == null)
                return false;

            if (!user.WantedBooks.Any(b => b.Id == request.BookId))
            {
                await LibraryPlans.PlanAsync(db, request.UserId, request.BookId, cancellationToken);
                user.WantedBooks.Add(await db.Books.SingleAsync(b => b.Id == request.BookId, cancellationToken));
                await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Wanted, cancellationToken);
            }
        }
        else
        {
            await LibraryPlans.RemoveAsync(db, request.UserId, request.BookId, cancellationToken);
            await LibraryPlans.RemoveUnusedCoversAsync(db, request.UserId, request.BookId, cancellationToken);
        }

        db.InvalidateAfterCommit(CatalogPart.LibraryPage, request.UserId);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
