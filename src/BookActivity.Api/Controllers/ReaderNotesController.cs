using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/notes")]
public sealed class ReaderNotesController(BookActivityContext db, CurrentUser user) : ControllerBase
{
    public sealed record NoteInput(string Text, Guid? FileVersion, string Position, Guid? Version = null);
    private Task<bool> IsOwner(Guid id, CancellationToken ct) => db.ActiveBooks.AnyAsync(b => b.Id == id && b.UserId == user.Id, ct);
    private static bool Valid(NoteInput input) => input != null && !string.IsNullOrWhiteSpace(input.Text) && input.Text.Length <= 30000 &&
        (input.Position == null || input.Position.Length <= 2048) && (input.Position == null) == (input.FileVersion == null);

    [HttpGet]
    public async Task<IActionResult> List(Guid activeBookId, CancellationToken ct)
    {
        if (!await IsOwner(activeBookId, ct)) return NotFound();
        return Ok(await db.ReaderNotes.AsNoTracking().Where(n => n.ActiveBookId == activeBookId)
            .OrderByDescending(n => n.UpdatedAt).Select(n => new { n.Id, n.Text, n.FileVersion, n.Position, n.UpdatedAt, n.Version }).ToListAsync(ct));
    }

    [HttpPost]
    public async Task<IActionResult> Create(Guid activeBookId, NoteInput input, CancellationToken ct)
    {
        if (!await IsOwner(activeBookId, ct)) return NotFound();
        if (!Valid(input)) return BadRequest();
        if (input.FileVersion.HasValue && !await db.ReaderFiles.AnyAsync(f => f.ActiveBookId == activeBookId && f.Version == input.FileVersion, ct)) return Conflict();
        var note = new ReaderNote { Id = Guid.NewGuid(), ActiveBookId = activeBookId, Text = input.Text, FileVersion = input.FileVersion, Position = input.Position, UpdatedAt = DateTime.UtcNow };
        db.ReaderNotes.Add(note);
        await db.SaveChangesAsync(ct);
        return Ok(new { note.Id, note.Text, note.FileVersion, note.Position, note.UpdatedAt, note.Version });
    }

    [HttpPut("{noteId:guid}")]
    public async Task<IActionResult> Update(Guid activeBookId, Guid noteId, NoteInput input, CancellationToken ct)
    {
        var note = await db.ReaderNotes.SingleOrDefaultAsync(n => n.Id == noteId && n.ActiveBookId == activeBookId && n.ActiveBook.UserId == user.Id, ct);
        if (note == null) return NotFound();
        if (!Valid(input)) return BadRequest();
        if (!input.Version.HasValue || input.Version.Value == Guid.Empty) return BadRequest();
        if (input.Version.Value != note.Version) return Conflict();
        if (input.FileVersion != note.FileVersion || input.Position != note.Position) return BadRequest();
        note.Text = input.Text;
        note.UpdatedAt = DateTime.UtcNow;
        note.Version = Guid.NewGuid();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return NoContent();
    }

    [HttpDelete("{noteId:guid}")]
    public async Task<IActionResult> Delete(Guid activeBookId, Guid noteId, [FromQuery] Guid? version, CancellationToken ct)
    {
        if (!version.HasValue || version.Value == Guid.Empty) return BadRequest();
        var notes = db.ReaderNotes.Where(n => n.Id == noteId && n.ActiveBookId == activeBookId && n.ActiveBook.UserId == user.Id);
        var deleted = await notes.Where(n => n.Version == version.Value).ExecuteDeleteAsync(ct);
        if (deleted == 1) return NoContent();
        return await notes.AnyAsync(ct) ? Conflict() : NotFound();
    }
}
