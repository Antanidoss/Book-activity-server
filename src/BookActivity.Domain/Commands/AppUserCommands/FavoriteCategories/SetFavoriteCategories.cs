using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;

public sealed record SetFavoriteCategories(Guid UserId, Guid[] CategoryIds) : IRequest<bool>;

internal sealed class SetFavoriteCategoriesHandler(IDbContext db) : IRequestHandler<SetFavoriteCategories, bool>
{
    public async Task<bool> Handle(SetFavoriteCategories request, CancellationToken cancellationToken)
    {
        if (request.CategoryIds == null || request.CategoryIds.Length > 3 || request.CategoryIds.Distinct().Count() != request.CategoryIds.Length)
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"favorite-categories:{request.UserId}", cancellationToken);
        var user = await db.Users.Include(u => u.FavoriteCategories).FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);
        var categories = await db.Categories.Where(c => request.CategoryIds.Contains(c.Id)).ToListAsync(cancellationToken);
        if (user == null || categories.Count != request.CategoryIds.Length)
            return false;

        user.FavoriteCategories.Clear();
        foreach (var category in categories)
            user.FavoriteCategories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
