using BookActivity.Domain.Commands.ActiveBookCommands;
using BookActivity.Domain.Interfaces;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Models;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/position")]
public sealed class ReaderPositionController(BookActivityContext db, CurrentUser user, IMediatorHandler mediator) : ControllerBase
{
    public sealed record PositionUpdate(Guid FileVersion, Guid PositionVersion, string Position, double Fraction, int? Page = null);

    [HttpGet]
    public async Task<IActionResult> Get(Guid activeBookId, CancellationToken ct)
    {
        var state = await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == user.Id)
            .Select(f => new { f.Version, f.FileName, f.Position, f.PositionVersion, f.ActiveBook.ProgressRestorePending }).SingleOrDefaultAsync(ct);
        return state == null ? NotFound() : Ok(state);
    }

    [HttpPut]
    public async Task<IActionResult> Put(Guid activeBookId, PositionUpdate update, CancellationToken ct)
    {
        if (update == null || string.IsNullOrWhiteSpace(update.Position) || update.Position.Length > 2048 ||
            !double.IsFinite(update.Fraction) || update.Fraction < 0 || update.Fraction > 1 || update.Page is <= 0) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var file = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == user.Id)
            .Select(f => new { f.Version, f.PositionVersion, f.ActiveBook.TotalNumberPages, f.ActiveBook.NumberPagesRead, f.ActiveBook.ReadingFraction, f.ActiveBook.ProgressRestorePending, f.ActiveBook.BookId })
            .SingleOrDefaultAsync(ct);
        if (file == null) return NotFound();
        if (file.Version != update.FileVersion || file.PositionVersion != update.PositionVersion) return Conflict();
        var pages = file.TotalNumberPages.HasValue
            ? update.Page.HasValue ? Math.Min(update.Page.Value, file.TotalNumberPages.Value) : (int)Math.Floor(file.TotalNumberPages.Value * update.Fraction)
            : 0;
        var positionVersion = Guid.NewGuid();
        try
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == user.Id &&
                f.Version == update.FileVersion && f.PositionVersion == update.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Position, update.Position)
                    .SetProperty(f => f.PositionVersion, positionVersion), ct);
            if (updated != 1) return Conflict();
            if (file.ProgressRestorePending || update.Fraction > file.ReadingFraction)
            {
                var progressUpdated = await db.ActiveBooks.Where(b => b.Id == activeBookId && b.UserId == user.Id && b.ReadingFraction == file.ReadingFraction && b.ProgressRestorePending == file.ProgressRestorePending)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.ReadingFraction, update.Fraction).SetProperty(b => b.ProgressRestorePending, false), ct);
                if (progressUpdated != 1) return Conflict();
                if (!file.ProgressRestorePending)
                    db.OutboxMessages.Add(OutboxMessage.Create(new UpdateActiveBookEvent(activeBookId, update.Fraction - file.ReadingFraction, user.Id, file.BookId)));
            }
            if (!file.ProgressRestorePending && pages > file.NumberPagesRead)
            {
                var result = await mediator.SendCommandAsync(new UpdateActiveBookCommand { Id = activeBookId, NumberPagesRead = pages, UserId = user.Id }, ct);
                if (!result.IsValid) return Conflict();
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Ok(new { PositionVersion = positionVersion });
        }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
    }
}
