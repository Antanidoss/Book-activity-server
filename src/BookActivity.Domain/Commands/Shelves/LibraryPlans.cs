using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Shelves;

public static class LibraryPlans
{
    // A shelf can add a private plan without publishing it on the user's profile.
    internal static async Task PlanAsync(IDbContext db, Guid userId, Guid bookId, CancellationToken ct)
    {
        if (!await db.ActiveBooks.AnyAsync(b => b.UserId == userId && b.BookId == bookId, ct) &&
            !await db.LibraryPlans.AnyAsync(p => p.UserId == userId && p.BookId == bookId, ct))
        {
            db.LibraryPlans.Add(new LibraryPlan { UserId = userId, BookId = bookId, AddedAt = DateTime.UtcNow });
        }
    }

    // Callers serialize all plan changes with the reader-create lock.
    public static async Task RemoveAsync(IDbContext db, Guid userId, Guid bookId, CancellationToken ct)
    {
        var plan = await db.LibraryPlans.FindAsync(new object[] { userId, bookId }, ct);
        if (plan != null)
            db.LibraryPlans.Remove(plan);

        var user = await db.Users.Include(u => u.WantedBooks.Where(b => b.Id == bookId))
            .SingleAsync(u => u.Id == userId, ct);
        var wanted = user.WantedBooks.FirstOrDefault(b => b.Id == bookId);
        if (wanted != null)
            user.WantedBooks.Remove(wanted);

        if (wanted != null || plan != null)
            await db.SaveChangesAsync(ct);
    }
}
