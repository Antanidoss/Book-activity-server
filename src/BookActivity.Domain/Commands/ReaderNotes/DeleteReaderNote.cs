using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record DeleteReaderNote(Guid ActiveBookId, Guid UserId, Guid NoteId,
    Guid? Version) : IRequest<ReaderNoteResult>;
