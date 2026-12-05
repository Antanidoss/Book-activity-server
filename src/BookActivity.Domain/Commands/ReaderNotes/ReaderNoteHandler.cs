using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.ReaderNotes;

internal sealed class ReaderNoteHandler(IDbContext db) :
    IRequestHandler<ListReaderNotes, ReaderNoteResult>, IRequestHandler<CreateReaderNote, ReaderNoteResult>,
    IRequestHandler<UpdateReaderNote, ReaderNoteResult>, IRequestHandler<DeleteReaderNote, ReaderNoteResult>
{
    private Task<bool> IsOwner(Guid id, Guid userId, CancellationToken ct) =>
        db.ActiveBooks.AnyAsync(b => b.Id == id && b.UserId == userId, ct);

    public async Task<ReaderNoteResult> Handle(ListReaderNotes request, CancellationToken ct)
    {
        if (!await IsOwner(request.ActiveBookId, request.UserId, ct))
            return new(ReaderNoteStatus.NotFound);

        var notes = await db.ReaderNotes.AsNoTracking().Where(n => n.ActiveBookId == request.ActiveBookId)
            .OrderByDescending(n => n.UpdatedAt)
            .Select(n => new ReaderNoteData(n.Id, n.Text, n.FileVersion, n.Position, n.UpdatedAt, n.Version))
                .ToListAsync(ct);
        return new(ReaderNoteStatus.Ok, Notes: notes);
    }

    public async Task<ReaderNoteResult> Handle(CreateReaderNote request, CancellationToken ct)
    {
        if (!await IsOwner(request.ActiveBookId, request.UserId, ct))
            return new(ReaderNoteStatus.NotFound);
        var validation = new ReaderNoteInputValidation(false).Validate(request.Input ?? new ReaderNoteInput(null, null,
            null, null));
        if (!validation.IsValid)
            return new(validation.Errors[0].ErrorCode == nameof(ReaderNoteStatus.InvalidContent)
                ? ReaderNoteStatus.InvalidContent : ReaderNoteStatus.Invalid);
        if (request.Input.FileVersion.HasValue && !await db.ReaderFiles.AnyAsync(
            f => f.ActiveBookId == request.ActiveBookId && f.Version == request.Input.FileVersion, ct))
            return new(ReaderNoteStatus.Conflict);

        var note = new ReaderNote
        {
            Id = Guid.NewGuid(),
            ActiveBookId = request.ActiveBookId,
            Text = request.Input.Text,
            FileVersion = request.Input.FileVersion,
            Position = request.Input.Position,
            UpdatedAt = DateTime.UtcNow
        };
        db.ReaderNotes.Add(note);
        await db.SaveChangesAsync(ct);
        return new(ReaderNoteStatus.Ok, new(note.Id, note.Text, note.FileVersion, note.Position, note.UpdatedAt,
            note.Version));
    }

    public async Task<ReaderNoteResult> Handle(UpdateReaderNote request, CancellationToken ct)
    {
        var note = await db.ReaderNotes.SingleOrDefaultAsync(
            n => n.Id == request.NoteId
                && n.ActiveBookId == request.ActiveBookId
                && n.ActiveBook.UserId == request.UserId, ct);
        if (note == null)
            return new(ReaderNoteStatus.NotFound);
        var validation = new ReaderNoteInputValidation(true).Validate(request.Input ?? new ReaderNoteInput(null, null,
            null, null));
        if (!validation.IsValid)
            return new(validation.Errors[0].ErrorCode == nameof(ReaderNoteStatus.InvalidContent)
                ? ReaderNoteStatus.InvalidContent : ReaderNoteStatus.Invalid);
        if (request.Input.Version != note.Version)
            return new(ReaderNoteStatus.Conflict);
        if (request.Input.FileVersion != note.FileVersion || request.Input.Position != note.Position)
            return new(ReaderNoteStatus.Invalid);

        note.Text = request.Input.Text;
        note.UpdatedAt = DateTime.UtcNow;
        note.Version = Guid.NewGuid();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(ReaderNoteStatus.Conflict);
        }

        return new(ReaderNoteStatus.Ok);
    }

    public async Task<ReaderNoteResult> Handle(DeleteReaderNote request, CancellationToken ct)
    {
        if (!new DeleteReaderNoteValidation().Validate(request).IsValid)
            return new(ReaderNoteStatus.Invalid);

        var notes = db.ReaderNotes.Where(n => n.Id == request.NoteId &&
            n.ActiveBookId == request.ActiveBookId && n.ActiveBook.UserId == request.UserId);
        var deleted = await notes.Where(n => n.Version == request.Version.Value).ExecuteDeleteAsync(ct);
        if (deleted == 1)
            return new(ReaderNoteStatus.Ok);

        return new(await notes.AnyAsync(ct) ? ReaderNoteStatus.Conflict : ReaderNoteStatus.NotFound);
    }
}
