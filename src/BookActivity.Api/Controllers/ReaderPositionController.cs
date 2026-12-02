using BookActivity.Domain.Commands.ActiveBookCommands;
using BookActivity.Domain.Interfaces;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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
            .Select(f => new { f.Version, f.FileName, f.Position, f.PositionVersion }).SingleOrDefaultAsync(ct);
        return state == null ? NotFound() : Ok(state);
    }

    [HttpPut]
    public async Task<IActionResult> Put(Guid activeBookId, PositionUpdate update, CancellationToken ct)
    {
        if (update == null || string.IsNullOrWhiteSpace(update.Position) || update.Position.Length > 2048 ||
            !double.IsFinite(update.Fraction) || update.Fraction < 0 || update.Fraction > 1 || update.Page is <= 0) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var file = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == user.Id)
            .Select(f => new { f.Version, f.PositionVersion, f.ActiveBook.TotalNumberPages, f.ActiveBook.NumberPagesRead })
            .SingleOrDefaultAsync(ct);
        if (file == null) return NotFound();
        if (file.Version != update.FileVersion || file.PositionVersion != update.PositionVersion) return Conflict();
        var pages = update.Page.HasValue ? Math.Min(update.Page.Value, file.TotalNumberPages) : (int)Math.Floor(file.TotalNumberPages * update.Fraction);
        var positionVersion = Guid.NewGuid();
        try
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == user.Id &&
                f.Version == update.FileVersion && f.PositionVersion == update.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Position, update.Position)
                    .SetProperty(f => f.PositionVersion, positionVersion), ct);
            if (updated != 1) return Conflict();
            if (pages > file.NumberPagesRead)
            {
                var result = await mediator.SendCommandAsync(new UpdateActiveBookCommand { Id = activeBookId, NumberPagesRead = pages, UserId = user.Id }, ct);
                if (!result.IsValid) return Conflict();
            }
            await transaction.CommitAsync(ct);
            return Ok(new { PositionVersion = positionVersion });
        }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
    }
}
