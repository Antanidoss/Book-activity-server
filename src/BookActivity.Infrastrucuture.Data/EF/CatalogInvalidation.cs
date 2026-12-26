using BookActivity.Domain.Cache;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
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

    public void Capture(BookActivityContext db)
    {
        var transactionId = db.Database.CurrentTransaction?.TransactionId;
        if (transactionId == null || transactionId != _transactionId)
        {
            _changes.Clear();
            _transactionId = transactionId;
        }

        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            switch (entry.Entity)
            {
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
                    InvalidateBook(book.Id);
                    if (entry.State == EntityState.Deleted)
                    {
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
                    _changes.Add((CatalogPart.Rating, opinion.BookId));
                    break;
                case AppUser when entry.State == EntityState.Deleted:
                    _changes.Add((CatalogPart.Rating, null));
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
