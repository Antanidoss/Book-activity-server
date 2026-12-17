using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class GetReadingMemoryHandler(IDbContext db, TimeProvider clock)
    : IRequestHandler<GetReadingMemory, ReadingMemory>
{
    public async Task<ReadingMemory> Handle(GetReadingMemory request, CancellationToken ct)
    {
        var today = clock.GetUtcNow().UtcDateTime.Date;
        var day = DateOnly.FromDateTime(today);
        const int minimumAgeDays = 3;
        var cutoff = today.AddDays(1 - minimumAgeDays);
        var notes = db.BookNotes
            .Where(n => n.ActiveBook.UserId == request.UserId && n.TimeOfCreation < cutoff)
            .Select(n => new { n.Id, n.ActiveBook.BookId, Date = n.TimeOfCreation, Text = n.Note, n.IsQuote })
            .Concat(db.ReaderNotes
                .Where(n => n.ActiveBook.UserId == request.UserId && n.UpdatedAt < cutoff)
                .Select(n => new { n.Id, n.ActiveBook.BookId, Date = n.UpdatedAt, n.Text, IsQuote = false }));

        var lastYear = today.AddYears(-1);
        var end = lastYear.AddDays(1);
        var ordered = notes.OrderByDescending(n => n.Date).ThenBy(n => n.Id);
        var note = lastYear.Day == today.Day
            ? await ordered.FirstOrDefaultAsync(n => n.Date >= lastYear && n.Date < end, ct)
            : null;
        var isAnniversary = note != null;
        if (note == null)
        {
            var count = await notes.CountAsync(ct);
            if (count == 0)
            {
                return null;
            }

            note = await ordered.Skip(day.DayNumber % count).FirstOrDefaultAsync(ct);
            if (note == null)
            {
                return null;
            }
        }

        var book = await db.Books.Where(b => b.Id == note.BookId)
            .Select(b => new
            {
                b.Id,
                b.Title,
                b.ImageData,
                b.OpenLibraryCoverId,
                Authors = b.BookAuthors.OrderBy(a => a.Id)
                    .Select(a => (a.Author.FirstName + " " + a.Author.Surname).Trim()).ToArray()
            })
            .SingleOrDefaultAsync(ct);
        if (book == null)
        {
            return null;
        }

        var cover = book.ImageData == null ? null : Convert.ToBase64String(book.ImageData);
        return new ReadingMemory(request.UserId, day, DateOnly.FromDateTime(note.Date), isAnniversary, note.IsQuote,
            note.Text, new FeedBook(book.Id, book.Title, cover, book.OpenLibraryCoverId), book.Authors);
    }
}
