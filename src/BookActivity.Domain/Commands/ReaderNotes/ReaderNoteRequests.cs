using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public enum ReaderNoteStatus
{
    Ok, NotFound, Invalid, Conflict, InvalidContent
}

public sealed record ReaderNoteData(Guid Id, string Text, Guid? FileVersion, string Position, DateTime UpdatedAt, Guid Version);
public sealed record ReaderNoteInput(string Text, Guid? FileVersion, string Position, Guid? Version);
public sealed record ReaderNoteResult(ReaderNoteStatus Status, ReaderNoteData Note = null, IReadOnlyList<ReaderNoteData> Notes = null);
public sealed record ListReaderNotes(Guid ActiveBookId, Guid UserId) : IRequest<ReaderNoteResult>;
public sealed record CreateReaderNote(Guid ActiveBookId, Guid UserId, ReaderNoteInput Input) : IRequest<ReaderNoteResult>;
public sealed record UpdateReaderNote(Guid ActiveBookId, Guid UserId, Guid NoteId, ReaderNoteInput Input) : IRequest<ReaderNoteResult>;
public sealed record DeleteReaderNote(Guid ActiveBookId, Guid UserId, Guid NoteId, Guid? Version) : IRequest<ReaderNoteResult>;
