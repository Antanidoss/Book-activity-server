using BookActivity.Domain.Cache;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.EF;

// One instance per context. A transaction can contain several SaveChanges calls.
internal sealed class CatalogInvalidation(CatalogCache cache) : DbTransactionInterceptor
{
    private readonly HashSet<(CatalogPart Part, Guid? Id)> _changes = new();
    private Guid? _transactionId;

    public void Schedule(Guid? transactionId, CatalogPart part, Guid userId)
    {
        if (transactionId == null)
        {
            cache.Remove(part, userId);
            return;
        }

        SelectTransaction(transactionId);
        _changes.Add((part, userId));
    }

    private void SelectTransaction(Guid? transactionId)
    {
        if (transactionId == null || transactionId != _transactionId)
        {
            _changes.Clear();
            _transactionId = transactionId;
        }
    }

    public void Capture(BookActivityContext db)
    {
        SelectTransaction(db.Database.CurrentTransaction?.TransactionId);
        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.Entity is Book or BookCategory or BookAuthor or Category or Author or BookAnalysis or BookTag
                or BookOpinion || entry.Entity is AppUser && entry.State == EntityState.Deleted)
            {
                _changes.Add((CatalogPart.BookCount, Guid.Empty));
            }

            if (entry.Entity is AppUser && (entry.State != EntityState.Modified ||
                entry.Property(nameof(AppUser.UserName)).IsModified || entry.Property(nameof(AppUser.FirstName)).IsModified ||
                entry.Property(nameof(AppUser.LastName)).IsModified))
            {
                _changes.Add((CatalogPart.ReaderCount, Guid.Empty));
            }

            switch (entry.Entity)
            {
                case Subscription:
                case IdentityUserRole<Guid>:
                case AppRole:
                    _changes.Add((CatalogPart.ReaderCount, Guid.Empty));
                    break;
                case ActiveBook active:
                    if (entry.State != EntityState.Modified || entry.Property(nameof(ActiveBook.BookId)).IsModified ||
                        entry.Property(nameof(ActiveBook.UserId)).IsModified)
                    {
                        _changes.Add((CatalogPart.LibraryPicks, Guid.Empty));
                        _changes.Add((CatalogPart.ReaderCount, Guid.Empty));
                    }
                    else if (entry.Property(nameof(ActiveBook.ReadingNumber)).IsModified ||
                        (active.ReadingFraction >= 1) != (entry.OriginalValues.GetValue<double>(nameof(ActiveBook.ReadingFraction)) >= 1))
                    {
                        _changes.Add((CatalogPart.ReaderCount, Guid.Empty));
                    }

                    if (entry.State == EntityState.Deleted)
                    {
                        _changes.Add((CatalogPart.DiarySessions, active.UserId));
                    }

                    _changes.Add((CatalogPart.LibraryPage, active.UserId));
                    _changes.Add((CatalogPart.Diary, active.UserId));
                    _changes.Add((CatalogPart.ReadingStatistics, active.UserId));
                    break;
                case LibraryPlan plan:
                    _changes.Add((CatalogPart.LibraryPage, plan.UserId));
                    break;
                case BookShelf shelf:
                    _changes.Add((CatalogPart.Shelves, shelf.UserId));
                    _changes.Add((CatalogPart.LibraryPage, shelf.UserId));
                    break;
                case ReadingGoal goal:
                    _changes.Add((CatalogPart.Diary, goal.UserId));
                    _changes.Add((CatalogPart.ReadingStatistics, goal.UserId));
                    break;
                case GoalCompletion completion:
                    _changes.Add((CatalogPart.Diary, completion.UserId));
                    break;
                case ReadingEvent progress:
                    _changes.Add((CatalogPart.Diary, progress.UserId));
                    _changes.Add((CatalogPart.ReadingStatistics, progress.UserId));
                    break;
                case ReadingSession session when session.FinishedAt.HasValue ||
                    entry.Property(nameof(ReadingSession.FinishedAt)).OriginalValue != null:
                    _changes.Add((CatalogPart.DiarySessions, session.UserId));
                    _changes.Add((CatalogPart.Diary, session.UserId));
                    var originalUser = (Guid)entry.Property(nameof(ReadingSession.UserId)).OriginalValue;
                    if (originalUser != session.UserId)
                    {
                        _changes.Add((CatalogPart.DiarySessions, originalUser));
                        _changes.Add((CatalogPart.Diary, originalUser));
                    }

                    break;
                case Category:
                case Author:
                    _changes.Add((entry.Entity is Category ? CatalogPart.Categories : CatalogPart.Authors, null));
                    if (entry.State != EntityState.Added)
                    {
                        _changes.Add((CatalogPart.Details, null));
                        _changes.Add((CatalogPart.Tags, null));
                    }

                    break;
                case Book book:
                    if (entry.State != EntityState.Modified || entry.Property(nameof(Book.TimeOfCreation)).IsModified)
                    {
                        _changes.Add((CatalogPart.LibraryPicks, Guid.Empty));
                    }

                    InvalidateBook(book.Id);
                    _changes.Add((CatalogPart.Thumbnail, book.Id));
                    if (entry.State != EntityState.Added)
                    {
                        _changes.Add((CatalogPart.LibraryPage, null));
                        _changes.Add((CatalogPart.Shelves, null));
                    }

                    if (entry.State == EntityState.Deleted || entry.Property(nameof(Book.Title)).IsModified)
                    {
                        _changes.Add((CatalogPart.ReaderCount, Guid.Empty));
                        _changes.Add((CatalogPart.ReadingStatistics, null));
                    }

                    if (entry.State == EntityState.Deleted)
                    {
                        _changes.Add((CatalogPart.DiarySessions, null));
                        _changes.Add((CatalogPart.Diary, null));
                        _changes.Add((CatalogPart.Rating, book.Id));
                    }

                    break;
                case BookCategory:
                case BookAuthor:
                    var bookId = entry.Property(nameof(BookAuthor.BookId));
                    InvalidateBook((Guid)bookId.CurrentValue);
                    if (bookId.IsModified)
                    {
                        InvalidateBook((Guid)bookId.OriginalValue);
                    }

                    break;
                case BookAnalysis analysis:
                    _changes.Add((CatalogPart.Tags, analysis.BookId));
                    break;
                case BookTag when entry.State != EntityState.Added:
                    _changes.Add((CatalogPart.Tags, null));
                    break;
                case BookOpinion opinion:
                    _changes.Add((CatalogPart.LibraryPicks, Guid.Empty));
                    _changes.Add((CatalogPart.Rating, opinion.BookId));
                    _changes.Add((CatalogPart.LibraryPage, opinion.UserId));
                    break;
                case AppUser user when entry.State == EntityState.Deleted:
                    _changes.Add((CatalogPart.LibraryPicks, Guid.Empty));
                    _changes.Add((CatalogPart.Rating, null));
                    _changes.Add((CatalogPart.DiarySessions, user.Id));
                    _changes.Add((CatalogPart.Diary, user.Id));
                    _changes.Add((CatalogPart.ReadingStatistics, user.Id));
                    _changes.Add((CatalogPart.LibraryPage, user.Id));
                    _changes.Add((CatalogPart.Shelves, user.Id));
                    break;
                case AppUser user when entry.Property(nameof(AppUser.ShelfOrder)).IsModified:
                    _changes.Add((CatalogPart.Shelves, user.Id));
                    break;
            }
        }
    }

    private void InvalidateBook(Guid bookId)
    {
        _changes.Add((CatalogPart.Details, bookId));
        _changes.Add((CatalogPart.Tags, bookId));
    }

    public void Flush(Guid? transactionId)
    {
        if (transactionId != _transactionId)
        {
            return;
        }

        foreach (var (part, id) in _changes)
        {
            if (part == CatalogPart.Tags)
            {
                cache.Remove(CatalogPart.TagSuggestions, Guid.Empty);
            }

            if (id.HasValue)
            {
                cache.Remove(part, id.Value);
            }
            else
            {
                cache.Clear(part);
            }
        }

        _changes.Clear();
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        Flush(eventData.TransactionId);

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Flush(eventData.TransactionId);
        return Task.CompletedTask;
    }
}
