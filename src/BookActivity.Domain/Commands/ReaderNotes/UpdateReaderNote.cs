using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record UpdateReaderNote(Guid ActiveBookId, Guid UserId, Guid NoteId,
    ReaderNoteInput Input) : IRequest<ReaderNoteResult>;
